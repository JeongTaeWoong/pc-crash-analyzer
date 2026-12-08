using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace CrashAnalyzer.UI.Services;

// 반복 시연 — 실제(상용) 프로그램 (2026-12-06, 정태웅: "상용프로그램으로 가능해야함 · 크롬 및 기타 프로그램도 고려 ·
// 원복 기능을 이용해서 문제발생→탐지→조치→해결이 반복되는 시연 · 시연 중간에 멈춰서 확인").
//
// 이 PC 에 설치된 브라우저(Chrome · Edge · Whale · Brave)를 그대로 쓴다. 우리가 만든 것은 페이지 하나뿐이다:
//   * 페이지: 열고 몇 초 뒤 작업자(Web Worker) 여럿이 끝나지 않는 계산을 한다 — "숨은 스크립트가 도는 탭". 네트워크를 쓰지 않는다.
//   * 프로필: 시연 전용 폴더(%LOCALAPPDATA%\PcCrashAnalyzer\demo\profile-<브라우저>)를 --user-data-dir 로 준다.
//     발표자가 쓰던 프로필 · 탭 · 로그인은 건드리지 않는다(같은 브라우저가 이미 켜져 있어도 다른 프로세스 덩어리로 뜬다).
//   * 처음 쓰는 프로필이면 한 번 켰다 끈다(WarmUpIfNew). 12/6 이 PC 에서 본 것: Edge 는 새 프로필의 첫 실행 때만 안내 창(모달)을 띄우고
//     그동안에는 창이 닫기 요청을 받지 않는다(CloseMainWindow = false → 실행기는 강제 종료를 묻는다). 두 번째 실행부터는 0.3초에 닫힌다.
//     Chrome 은 첫 실행에도 바로 닫힌다. Whale 은 실행 파일이 진짜 프로그램(Application\<판>\whale.exe)을 켜고 끝나는 발사대라
//     켠 PID 가 곧 사라진다 — 그래서 우리가 켠 브라우저는 PID 가 아니라 창 제목(시연 페이지의 제목)으로 찾는다(FindOurRoot).
//   * 조치와 원복은 앱이 아니라 실행기(ce-exec)가 한다: 진단이 짚은 프로그램을 끝내고(정상 종료 먼저), 원복 지점의 경로 · 인자로 다시 켠다.
//     다시 켜면 같은 인자라 같은 페이지가 열리고 문제가 다시 생긴다 — 그래서 반복된다.
public sealed record BrowserInfo(string Id, string Name, string ProcessName, string ExePath, string Version, bool Running);

public static class RealPrograms
{
    private static readonly (string Id, string Name, string Process, string[] Paths)[] Known =
    {
        ("chrome", "Chrome", "chrome", new[] { @"%ProgramFiles%\Google\Chrome\Application\chrome.exe", @"%ProgramFiles(x86)%\Google\Chrome\Application\chrome.exe", @"%LOCALAPPDATA%\Google\Chrome\Application\chrome.exe" }),
        ("msedge", "Edge", "msedge", new[] { @"%ProgramFiles(x86)%\Microsoft\Edge\Application\msedge.exe", @"%ProgramFiles%\Microsoft\Edge\Application\msedge.exe" }),
        ("whale", "Whale", "whale", new[] { @"%ProgramFiles%\Naver\Naver Whale\Application\whale.exe", @"%ProgramFiles(x86)%\Naver\Naver Whale\Application\whale.exe", @"%LOCALAPPDATA%\Naver\Naver Whale\Application\whale.exe" }),
        ("brave", "Brave", "brave", new[] { @"%ProgramFiles%\BraveSoftware\Brave-Browser\Application\brave.exe", @"%LOCALAPPDATA%\BraveSoftware\Brave-Browser\Application\brave.exe" }),
    };

    /// <summary>
    /// 이 PC 에 설치된 브라우저. Running = 지금 그 브라우저의 창이 떠 있는가(발표자가 쓰는 중일 수 있다).
    /// 창 없는 배경 프로세스만 있는 것은 세지 않는다 — Edge 는 창을 다 닫아도 빨리 켜지려고 배경 프로세스(--no-startup-window)를 남긴다.
    /// </summary>
    public static List<BrowserInfo> Browsers()
    {
        var list = new List<BrowserInfo>();
        foreach (var k in Known)
        {
            string? exe = k.Paths.Select(Environment.ExpandEnvironmentVariables).FirstOrDefault(File.Exists);
            if (exe is null) continue;
            string version = "";
            try { version = FileVersionInfo.GetVersionInfo(exe).ProductVersion ?? ""; } catch { }
            list.Add(new BrowserInfo(k.Id, k.Name, k.Process, exe, version, IsRunning(k.Process)));
        }
        return list;
    }

    public static BrowserInfo? Find(string id) => Browsers().FirstOrDefault(b => string.Equals(b.Id, id, StringComparison.OrdinalIgnoreCase) || string.Equals(b.Name, id, StringComparison.OrdinalIgnoreCase));

    public static bool IsRunning(string processName)
    {
        try
        {
            var ps = Process.GetProcessesByName(processName);
            bool any = false;
            foreach (var p in ps)
            {
                try { if (p.MainWindowHandle != IntPtr.Zero) any = true; } catch (InvalidOperationException) { }
                p.Dispose();
            }
            return any;
        }
        catch { return false; }
    }

    public static string DemoDir
    {
        get
        {
            string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PcCrashAnalyzer", "demo");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    public static string ProfileDir(BrowserInfo b) => Path.Combine(DemoDir, "profile-" + b.Id);

    /// <summary>시연 페이지의 제목. 브라우저 창의 제목이 이것으로 시작한다 — 우리가 켠 창을 찾는 표지다.</summary>
    public const string PageTitle = "오늘의 뉴스";
    /// <summary>우리 창을 제목으로 찾을 때의 머리말. 실제 공개 페이지를 열 때(2026-12-09)는 빈 글 — 그때는 시각(since)과 프로필로만 가른다.</summary>
    public static string TitlePrefix = PageTitle;

    /// <summary>(가) 실제 공개 웹 페이지: Google 의 WebGL 표본 "Aquarium"(webglsamples.org) — 3D 그래픽으로 GPU · CPU 를 쓴다.</summary>
    public const string RealHeavyPage = "https://webglsamples.org/aquarium/aquarium.html?numFish=30000&settings={globals:{fishSetting:0}}";
    /// <summary>(나) 브라우저 자체의 고장 경로를 부르기 전에 열어 두는 평범한 공개 페이지.</summary>
    public const string RealPlainPage = "https://www.wikipedia.org/";

    /// <summary>
    /// 우리가 켠 브라우저의 뿌리 프로세스: 그 이름의 프로세스 가운데 since 뒤에 시작했고 창 제목이 시연 페이지의 제목으로 시작하는 것.
    /// waitSec 동안 찾는다(0 이면 한 번만). 못 찾으면 0.
    /// </summary>
    public static int FindOurRoot(BrowserInfo b, DateTime since, int waitSec)
    {
        for (int i = 0; ; i++)
        {
            foreach (var p in Process.GetProcessesByName(b.ProcessName))
            {
                using (p)
                {
                    try
                    {
                        if (p.MainWindowHandle != IntPtr.Zero && p.StartTime >= since && p.MainWindowTitle.StartsWith(TitlePrefix, StringComparison.Ordinal)) return p.Id;
                    }
                    catch (InvalidOperationException) { }                      // 그사이 끝났다
                    catch (System.ComponentModel.Win32Exception) { }           // 읽을 수 없는 프로세스(다른 사용자의 것)
                }
            }
            if (i >= waitSec * 4) return 0;
            Thread.Sleep(250);
        }
    }

    /// <summary>그 프로세스의 맨 위 창이 다른 창(안내 · 확인 창)에 막혀 입력을 받지 않는가 — 그러면 닫기 요청도 받지 않는다.</summary>
    public static bool IsBlockedByDialog(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            IntPtr h = p.MainWindowHandle;
            return h != IntPtr.Zero && !IsWindowEnabled(h);
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr hWnd);

    private static string ReadyMarker(BrowserInfo b) => Path.Combine(ProfileDir(b), "pca-demo-ready.txt");

    /// <summary>
    /// 처음 쓰는 전용 프로필이면 계산을 하지 않는 페이지로 한 번 켰다 끈다 — 첫 실행 때만 뜨는 안내 창이 본 시연의 정상 종료를 막지 않게.
    /// 한 일을 한 줄로 돌려준다(이미 준비돼 있으면 null). 우리가 방금 켠 것만 끈다(전용 프로필이라 잃을 작업이 없다).
    /// </summary>
    public static string? WarmUpIfNew(BrowserInfo b)
    {
        if (File.Exists(ReadyMarker(b))) return null;
        string page = WritePage();
        DateTime since = DateTime.Now.AddSeconds(-2);
        int launched = Launch(b, page, workers: 0, startSec: 1, place: null);
        int root = FindOurRoot(b, since, 25);
        if (root == 0) { CloseOurs(b, launched); return "전용 프로필로 켠 창을 찾지 못했어요"; }
        Thread.Sleep(3000);                                  // 첫 실행 안내가 뜰 시간
        bool blocked = IsBlockedByDialog(root);
        CloseOurs(b, root);
        Thread.Sleep(1500);                                  // 프로필 잠금이 풀릴 시간
        try { File.WriteAllText(ReadyMarker(b), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {b.Name} {b.Version}{Environment.NewLine}", new UTF8Encoding(false)); } catch (IOException) { }
        return blocked ? "처음 쓰는 프로필이라 첫 실행 안내 창이 떴어요(그동안은 창이 닫기 요청을 받지 않아요) — 한 번 켰다 꺼서 준비했어요"
                       : "전용 프로필을 처음 만들었어요(한 번 켰다 껐어요)";
    }

    /// <summary>
    /// 작업자 수: 코어를 다 쓰면 발표 PC 가 얼 수 있다(12/3 실측: Edge 는 작업자의 우선순위가 높아 2~4코어 게스트에서 다른 프로그램이 거의 돌지 못했다).
    /// 코어를 조금 남기되, 엔진과 실행기가 "PC 전체가 바쁘다"고 보는 선(50%)은 넉넉히 넘게 한다.
    /// </summary>
    public static int Workers()
    {
        int cores = Math.Max(1, Environment.ProcessorCount);
        return cores <= 2 ? cores : cores <= 4 ? cores - 1 : cores - 2;
    }

    /// <summary>시연용 페이지를 쓴다(이미 같으면 그대로). 이름은 평범하게 — 명령줄에 그대로 기록된다.</summary>
    public static string WritePage()
    {
        string dir = Path.Combine(DemoDir, "pages");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "news.html");
        if (!File.Exists(path) || File.ReadAllText(path, Encoding.UTF8) != Page) File.WriteAllText(path, Page, new UTF8Encoding(false));
        return path;
    }

    /// <summary>
    /// 브라우저를 시연 전용 프로필로 켜고 그 페이지를 연다. 돌려주는 것은 켠 프로세스의 PID — 브라우저의 뿌리가 아닐 수 있다
    /// (Whale 의 실행 파일은 진짜 프로그램을 켜고 끝난다). 뿌리는 FindOurRoot 로 찾는다.
    /// </summary>
    public static int Launch(BrowserInfo b, string pagePath, int workers, int startSec, (int X, int Y, int W, int H)? place)
    {
        var psi = new ProcessStartInfo(b.ExePath) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(b.ExePath) ?? "" };
        psi.ArgumentList.Add("--user-data-dir=" + ProfileDir(b));
        psi.ArgumentList.Add("--no-first-run");
        psi.ArgumentList.Add("--no-default-browser-check");
        psi.ArgumentList.Add("--new-window");
        if (place is { } r)
        {
            psi.ArgumentList.Add($"--window-position={r.X},{r.Y}");
            psi.ArgumentList.Add($"--window-size={r.W},{r.H}");
        }
        psi.ArgumentList.Add(pagePath.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? pagePath : new Uri(pagePath).AbsoluteUri + $"?workers={workers}&start={startSec}");
        using var p = Process.Start(psi) ?? throw new InvalidOperationException(b.Name + " 을(를) 켜지 못했어요");
        return p.Id;
    }

    /// <summary>
    /// 우리가 켠 브라우저(그 PID, 이름이 같을 때만)를 닫는다 — 시연이 끝났을 때. 창에 닫기를 요청하고, 5초 안에 끝나지 않으면 그 프로세스 덩어리를 끝낸다
    /// (시연 전용 프로필이라 잃을 작업이 없다). 발표자가 쓰던 브라우저는 PID 가 달라 건드리지 않는다.
    /// </summary>
    public static bool CloseOurs(BrowserInfo b, int pid)
    {
        if (pid <= 0) return false;
        try
        {
            using var p = Process.GetProcessById(pid);
            if (!string.Equals(p.ProcessName, b.ProcessName, StringComparison.OrdinalIgnoreCase)) return false;
            if (p.MainWindowHandle != IntPtr.Zero && p.CloseMainWindow() && p.WaitForExit(5000)) return true;
            p.Kill(entireProcessTree: true);
            p.WaitForExit(5000);
            return true;
        }
        catch (ArgumentException) { return false; }          // 이미 없다
        catch (InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    // 실험실의 페이지(lab/vm/web-pages/cpu.html)와 같은 원리. 보는 사람이 무슨 페이지인지 알 수 있게 한 줄을 적었다.
    private const string Page = """
<!doctype html>
<meta charset="utf-8">
<title>오늘의 뉴스</title>
<body style="font-family:'Malgun Gothic',sans-serif;margin:40px;line-height:1.7">
<h2>오늘의 뉴스</h2>
<p>기사를 읽는 동안 이 페이지의 스크립트가 뒤에서 계속 계산합니다.</p>
<p id="s" style="color:#888">곧 시작합니다…</p>
<p style="color:#bbb;font-size:12px">PC Crash Analyzer 시연용 페이지 — 네트워크를 쓰지 않습니다. 이 탭을 닫으면 멈춥니다.</p>
<script>
const q = new URLSearchParams(location.search);
const start = +(q.get('start') || 4), workers = q.has('workers') ? +q.get('workers') : Math.max(1, (navigator.hardwareConcurrency || 2) - 1);
const src = 'onmessage=()=>{let x=0;for(;;){for(let i=0;i<5e7;i++)x=(x+Math.sqrt(i))%1e9;postMessage(x)}}';
setTimeout(() => {
  const url = URL.createObjectURL(new Blob([src], { type: 'text/javascript' }));
  for (let i = 0; i < workers; i++) { const w = new Worker(url); w.onmessage = () => {}; w.postMessage(1); }
  document.getElementById('s').textContent = workers > 0 ? '스크립트 ' + workers + '개가 계산 중입니다.' : '준비용 페이지입니다(계산하지 않습니다).';
}, start * 1000);
</script>
""";
}
