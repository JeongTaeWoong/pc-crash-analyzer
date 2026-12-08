using System.Diagnostics;
using System.IO;
using System.Text;

namespace CrashAnalyzer.UI.Services;

// 실제 프로그램의 알려진 버그로 하는 스테이션 (2026-12-09, 정태웅: "권장순서대로 모두 진행" — Blender · Notepad++ · Python).
// 실험실에서 재현한 버그(lab/vm/scenarios.json 의 real-* · fixed-*)를 그대로 쓴다: 버그가 있는 공식 판과 고친 공식 판, 같은 작업.
// 묶음의 demo-apps\<id>\ 에 둔다(tools\package-demo.ps1 -DemoApps):
//   buggy\  고친 판이 나오기 전의 공식 판      fixed\  고친 공식 판      work\  매번 새로 복사해 쓰는 작업 파일(장면 · 문서)
//   driver.ps1  사람이 하는 조작(메뉴 · 키)을 대신하는 스크립트 — 그 프로그램의 창에만 보낸다(없으면 명령줄로 실행)
//   installed.txt  시연용 '설치된 버전' 표시 — 실행기의 시연용 업데이트가 이것만 바꾼다(PC 에 깔린 프로그램은 건드리지 않는다)
public sealed record DemoApp(
    string Id, string Name, string Exe, string BuggyVer, string FixedVer,
    string Bug,                 // 화면에 보일 버그 한 줄(원인은 ③+ 에서 AI 가 웹으로 찾는다 — 첫 칸에는 버그 번호를 적지 않는다)
    string Note,                // 사용자가 적는 한 줄(시연이 대신 적음 — 사용자가 아는 것만). eval/web_fix.py 의 W2 문장과 같다
    string[] Args,              // {work} = 작업 폴더
    bool Driver,                // driver.ps1 로 조작한다
    string? CrashLog,           // 그 프로그램이 스스로 남기는 크래시 로그(%TEMP% 아래 파일 이름) — 있으면 ① 칸에 앞줄을 보인다
    string? OkFile,             // 고친 판으로 다시 했을 때 생겨야 하는 결과물({work} 기준)
    int TimeoutSec);

public static class DemoApps
{
    public static readonly DemoApp[] All =
    {
        new("blender", "Blender", "blender.exe", "5.1.0", "5.1.1",
            "배경 장면(Background Scene)을 연결한 장면을 Cycles 로 렌더링",
            "블렌더에서 배경 장면(Background Scene)을 연결해 둔 실내 장면 파일을 Cycles 로 렌더링하다가 꺼졌어요",
            new[] { "-b", "{work}\\interior-shot.blend", "-E", "CYCLES", "-o", "{work}\\frame_", "-f", "1" },
            false, "interior-shot.crash.txt", "frame_0001.png", 240),
        new("npp", "Notepad++", "notepad++.exe", "8.6.7", "8.6.8",
            "열 편집기(Column Editor)로 번호를 넣을 때 증가 값을 크게",
            "노트패드++ 의 열 편집기(Column Editor)로 번호를 넣는데, 증가 값을 크게 줬더니 꺼졌어요",
            Array.Empty<string>(), true, null, null, 150),
        new("python", "Python", "python.exe", "3.13.5", "3.13.6",
            "스크립트에서 로케일(언어 설정)을 긴 이름으로 바꾸기",
            "파이썬 스크립트에서 로케일(언어 설정)을 바꾸는 줄을 실행하자마자 꺼졌어요",
            new[] { "-c", "import locale; locale.setlocale(locale.LC_CTYPE, 'ks_IN.UTF-8@devanagari')" },
            false, null, null, 60),
    };

    public static DemoApp? Find(string id) => All.FirstOrDefault(a => a.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>update:blender.exe 의 대상 실행 파일로 찾는다.</summary>
    public static DemoApp? ForExe(string exe) => All.FirstOrDefault(a => a.Exe.Equals(Path.GetFileName(exe.Trim()), StringComparison.OrdinalIgnoreCase));

    /// <summary>demo-apps 폴더: 환경 변수 CE_DEMO_APPS → 앱 옆(묶음) → 저장소 옆.</summary>
    public static string? Root()
    {
        string? env = Environment.GetEnvironmentVariable("CE_DEMO_APPS");
        string app = AppContext.BaseDirectory;
        foreach (string d in new[] { env ?? "", Path.Combine(app, "..", "demo-apps"), Path.Combine(app, "..", "..", "..", "..", "..", "..", "..", "demo-apps") })
            if (d.Length > 0 && Directory.Exists(d)) return Path.GetFullPath(d);
        return null;
    }

    /// <summary>그 프로그램의 폴더(버그 판 · 고친 판이 다 있을 때만).</summary>
    public static string? AppRoot(DemoApp a)
    {
        if (Root() is not { } r) return null;
        string d = Path.Combine(r, a.Id);
        return File.Exists(Path.Combine(d, "buggy", a.Exe)) && File.Exists(Path.Combine(d, "fixed", a.Exe)) ? d : null;
    }

    /// <summary>이 폴더가 demo-apps 의 프로그램 폴더면 그 프로그램.</summary>
    public static DemoApp? OfRoot(string dir) =>
        Find(Path.GetFileName(dir.TrimEnd('\\', '/'))) is { } a && Directory.Exists(Path.Combine(dir, "buggy")) && Directory.Exists(Path.Combine(dir, "fixed")) ? a : null;

    public static string Installed(DemoApp a, string appRoot)
    {
        try
        {
            string f = Path.Combine(appRoot, "installed.txt");
            if (File.Exists(f) && File.ReadAllText(f).Trim() == a.FixedVer) return a.FixedVer;
        }
        catch (IOException) { }
        return a.BuggyVer;
    }

    public static void SetInstalled(DemoApp a, string appRoot, string version) =>
        File.WriteAllText(Path.Combine(appRoot, "installed.txt"), version == a.FixedVer ? a.FixedVer : a.BuggyVer);

    public sealed record RunResult(int ExitCode, string Command, double Seconds, string? CrashLogHead, bool OkFile, bool TimedOut, string Output);

    /// <summary>
    /// 지금 '설치된' 판으로 같은 작업을 한다. 작업 파일은 매번 새로 복사한다(앱이 만든 임시 폴더만 지운다).
    /// 버그 판이면 꺼지고(종료 코드), 고친 판이면 끝까지 한다. 시간 안에 끝나지 않으면 우리가 띄운 그 프로세스만 닫고 TimedOut.
    /// </summary>
    public static async Task<RunResult> RunAsync(DemoApp a, string appRoot, CancellationToken ct = default)
    {
        string ver = Installed(a, appRoot);
        string exe = Path.Combine(appRoot, ver == a.FixedVer ? "fixed" : "buggy", a.Exe);
        string work = Path.Combine(Path.GetTempPath(), "pc_crash_analyzer", "demo-apps", a.Id);
        if (Directory.Exists(work)) Directory.Delete(work, true);
        Directory.CreateDirectory(work);
        string src = Path.Combine(appRoot, "work");
        if (Directory.Exists(src))
            foreach (string f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(work, Path.GetFileName(f)), true);
        string? crashLog = a.CrashLog is null ? null : Path.Combine(Path.GetTempPath(), a.CrashLog);
        if (crashLog != null && File.Exists(crashLog)) { try { File.Delete(crashLog); } catch (IOException) { } }

        ProcessStartInfo psi;
        string shown;
        if (a.Driver)
        {
            string driver = Path.Combine(appRoot, "driver.ps1");
            psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                                                           StandardOutputEncoding = Encoding.UTF8 };
            foreach (string s in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", driver, "-Npp", exe, "-Work", work }) psi.ArgumentList.Add(s);
            shown = $"{a.Exe} {ver} — 사람이 하는 조작(메뉴 · 키 입력)을 시연이 대신: 열 편집기 → 번호 넣기 · 증가 9999999 · 16진 → 확인";
        }
        else
        {
            psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = false, WorkingDirectory = work };
            foreach (string s in a.Args) psi.ArgumentList.Add(s.Replace("{work}", work));
            shown = $"{a.Exe} {ver} " + string.Join(" ", a.Args.Select(s => s.Replace("{work}\\", "").Contains(' ') ? "\"" + s.Replace("{work}\\", "") + "\"" : s.Replace("{work}\\", "")));
        }
        var sw = Stopwatch.StartNew();
        using var p = Process.Start(psi) ?? throw new InvalidOperationException(a.Name + " 을(를) 시작하지 못했어요.");
        Task<string> outTask = psi.RedirectStandardOutput ? p.StandardOutput.ReadToEndAsync() : Task.FromResult("");
        if (psi.RedirectStandardError) _ = p.StandardError.ReadToEndAsync();
        Task exited = p.WaitForExitAsync(ct);
        bool timedOut = await Task.WhenAny(exited, Task.Delay(a.TimeoutSec * 1000, ct)).ConfigureAwait(false) != exited;
        if (timedOut) { try { p.Kill(true); } catch (Exception) { } }
        int code = timedOut ? 0 : p.ExitCode;
        string output = outTask.Wait(3000) ? outTask.Result : "";
        string? head = null;
        if (crashLog != null)
        {
            await Task.Delay(500, ct).ConfigureAwait(false);
            if (File.Exists(crashLog))
                try { head = string.Join(" · ", File.ReadLines(crashLog).Where(l => l.StartsWith("ExceptionCode", StringComparison.Ordinal) || l.StartsWith("Exception Module", StringComparison.Ordinal) || l.StartsWith("# Blender", StringComparison.Ordinal)).Take(3).Select(l => l.Trim())); }
                catch (IOException) { }
        }
        bool ok = a.OkFile != null && File.Exists(Path.Combine(work, a.OkFile));
        return new RunResult(code, shown, sw.Elapsed.TotalSeconds, head, ok, timedOut, output.Trim());
    }

    /// <summary>Windows 의 '꺼짐' 종료 코드인가(0xC0000000 대 · Blender 의 자체 처리기가 남기는 11).</summary>
    public static bool IsCrashCode(int code) => ((uint)code & 0xF0000000) == 0xC0000000 || code == 11;
}
