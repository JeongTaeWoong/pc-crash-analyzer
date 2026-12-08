// (나) 브라우저 자체의 고장 경로 (2026-12-09, 정태웅: "가+나 둘다 진행"):
// 시연이 켠 브라우저 창의 주소창에 Chrome 에 들어 있는 시험 주소 chrome://crash 를 친다 → 그 탭의 렌더러가 실제로 꺼진다("앗, 이런!").
// 명령줄로 주면 브라우저가 무시해서(실험실 12/3) 주소창에 쳐야 한다 — 키는 시연이 켠 그 창이 맨 앞일 때만 보낸다(아니면 이 바퀴는 막힘).
// 탭 크래시는 Windows 오류 기록에 남지 않는다 — 수집기는 브라우저의 크래시 보고서(Crashpad)를 보고 스스로 표시한다. 15초 안에 없으면 '꺼졌어요' 표시를 대신 보낸다.
// 조치: 엔진의 첫 점검은 대개 '프로그램 업데이트 후 재현'이다 — 이 PC 의 실제 브라우저를 업데이트하지는 않는다(안내만). ⑤ 는 같은 페이지를 다시 열어 정상인지 본다.
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using CrashAnalyzer.UI.Services;

namespace CrashAnalyzer.UI;

public partial class MainWindow
{
    /// <summary>시연이 켠 브라우저 창(뿌리 pid)을 앞으로 가져와 주소창에 글을 치고 Enter. 그 창이 맨 앞이 아니면 아무것도 치지 않고 까닭을 돌려준다.</summary>
    private static async Task<string?> TypeIntoOurBrowser(int rootPid, string text)
    {
        string script = Path.Combine(Path.GetTempPath(), "pc_crash_analyzer", "type-into-browser.ps1");
        Directory.CreateDirectory(Path.GetDirectoryName(script)!);
        File.WriteAllText(script, """
            param([int]$Pid0, [string]$Text)
            Add-Type -AssemblyName System.Windows.Forms, Microsoft.VisualBasic
            Add-Type -Name F -Namespace W -MemberDefinition '[DllImport("user32.dll")] public static extern System.IntPtr GetForegroundWindow(); [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(System.IntPtr h, out uint p);'
            try { [Microsoft.VisualBasic.Interaction]::AppActivate($Pid0) } catch { Write-Output "activate failed"; exit 3 }
            Start-Sleep -Milliseconds 700
            $fg = [uint32]0; [void][W.F]::GetWindowThreadProcessId([W.F]::GetForegroundWindow(), [ref]$fg)
            if ($fg -ne $Pid0) { Write-Output "foreground is $fg, not $Pid0"; exit 4 }
            [System.Windows.Forms.SendKeys]::SendWait('^l')
            Start-Sleep -Milliseconds 400
            [System.Windows.Forms.SendKeys]::SendWait($Text)
            Start-Sleep -Milliseconds 300
            [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
            exit 0
            """, new UTF8Encoding(true));
        var psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (string a in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, "-Pid0", rootPid.ToString(), "-Text", text }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi);
        if (p is null) return "키 입력 도구를 시작하지 못했어요";
        string o = await p.StandardOutput.ReadToEndAsync();
        await p.WaitForExitAsync();
        return p.ExitCode == 0 ? null : "시연이 켠 브라우저 창을 맨 앞으로 가져오지 못해 주소를 치지 않았어요(" + o.Trim() + ")";
    }

    /// <summary>(나) 한 바퀴.</summary>
    private async Task<(bool Ok, string? Message)> BrowserCrashRound(BrowserInfo b, string page)
    {
        // ① 문제 발생
        LoopStage(1, $"① 문제 발생 — {b.Name} 의 주소창에 브라우저에 들어 있는 시험 주소 chrome://crash 를 칩니다",
                  "브라우저가 스스로 가진 고장 경로예요 — 그 탭의 렌더러 프로세스가 실제로 꺼지고 '앗, 이런!' 화면이 나와요. 우리가 만든 페이지가 아니에요.");
        T(1, "페이지", page + " (평범한 공개 페이지) 를 열어 둔 탭", "raw");
        if (!await AutoWait(AutoStepMs)) return (false, null);
        int ours = await Task.Run(() => RealPrograms.FindOurRoot(b, _loopSince, 5));
        if (ours > 0) _loopBrowserPid = ours;
        if (_loopBrowserPid <= 0 || !IsAlive(_loopBrowserPid)) return (false, $"시연이 켠 {b.Name} 창을 찾지 못했어요.");
        string? before = _sourcePath;
        chkAutoDiagnose.IsChecked = true;
        _demoExpectUntil = DateTime.Now.AddSeconds(180);
        _godotLaunchedAt = DateTime.Now;
        if (await TypeIntoOurBrowser(_loopBrowserPid, "chrome://crash") is { } why) return (false, why);
        T(1, "실행", $"{b.Name} 주소창: chrome://crash (사람이 하는 입력을 시연이 대신 — 시연이 켠 창에만)", "raw");
        T(1, b.Name, "그 탭의 렌더러 프로세스가 꺼짐 — 화면에는 '앗, 이런!'. Windows 오류 창은 없음", "bad");
        AddAutoLog($"{b.Name} 탭 꺼짐(chrome://crash)");
        LoopNote($"round {_loopRound} stage 1 typed chrome://crash into pid {_loopBrowserPid}");

        // ② 탐지
        _loopStage = 2;
        TraceNow(2);
        for (int i = 0; i < GodotMarkAfterSec * 2 && !CollectorSawThisCrash(); i++)
        {
            if (!_autoPlay) return (false, null);
            await Task.Delay(500);
        }
        bool marked = false;
        if (!CollectorSawThisCrash())
        {
            if (!_collector!.Mark("app_crash " + b.ProcessName + ".exe")) return (false, "수집기가 꺼져 있어 표시를 보내지 못했어요.");
            marked = true;
            T(2, "사용자", "'꺼졌어요' 표시(단축키와 같음 — 시연이 대신 보냄): 15초 안에 수집기가 보고서를 보지 못했어요(시연 전용 프로필의 보고서 폴더는 수집기가 미리 아는 곳이 아니에요)", "head");
            if (_roundNow is { } rr) rr.Detected = "'꺼졌어요' 표시(시연이 대신 보냄)";
        }
        else if (_roundNow is { } rr2) rr2.Detected = "수집기가 스스로 감지(브라우저 크래시 보고서)";
        ShowAutoBanner(marked ? "② 탐지 — '꺼졌어요' 표시로 블랙박스가 기록을 저장해요" : "② 탐지 — 수집기가 브라우저의 크래시 보고서를 보고 스스로 표시했어요",
                       "탭이 꺼져도 Windows 오류 기록은 남지 않아요 — 브라우저가 스스로 처리하기 때문이에요. 표시한 때 앞 5분과 뒤 30초를 저장해요.");
        int rec = await LoopWaitRecord(before, timeoutSec: 120, symptom: "app_crash");
        if (rec < 0) return (false, null);
        if (rec == 0) return (false, "기록이 저장되고 검진되기를 기다리다 멈췄어요.");
        chkAutoDiagnose.IsChecked = false;
        BringToFront();

        // ③ 진단 + AI
        var cands = CandidatesNow();
        string top = cands.Count > 0 ? CandidateName(Str(cands[0]?["id"])) : "(후보 없음)";
        double topPct = cands.Count > 0 ? Num(cands[0]?["probability"]) * 100 : 0;
        LoopStage(3, $"③ 진단 — 1순위: {ShortName(top)} {topPct:0}%", "엔진(규칙 기반)이 기록만 보고 낸 순위예요.");
        TraceDiagnosis();
        RoundSet(top: $"{ShortName(top)} {topPct:0}%");
        if (!await AutoWait(AutoStepMs + 1000)) return (false, null);
        if (!await StationAiAsync(null, null)) return (false, null);

        // ④ 조치: 안내만
        string label = Str(_view?["next_check"]?["label"]), target = Str(_view?["next_check"]?["target"]), automation = Str(_view?["next_check"]?["action"]?["automation"]);
        LoopStage(4, $"④ 조치 — 엔진의 첫 점검: {label}" + (target.Length > 0 ? " → " + target : ""),
                  "이 시연은 이 PC 의 실제 브라우저를 업데이트하거나 설정을 바꾸지 않아요 — 엔진의 안내를 보이고, 사용자가 하는 '탭 다시 열기'로 확인해요.");
        T(4, "엔진", $"첫 점검 '{label}' — 조치 {(automation.Length > 0 ? automation : "(사람이 직접)")}", "raw");
        T(4, "안내", "실제 PC 의 브라우저 업데이트 · 설정 변경은 이 시연에서 하지 않아요(수준 0 — 안내만)", "dim");
        RoundSet(action: "안내만(브라우저 업데이트는 하지 않음) · 탭 다시 열기");
        if (!await AutoWait(AutoStepMs + 1000)) return (false, null);

        // ⑤ 해결 확인: 같은 페이지를 다시 연다
        LoopStage(5, "⑤ 확인 — 같은 탭에 페이지를 다시 엽니다", "탭의 렌더러만 꺼졌으므로 페이지를 다시 열면 새 렌더러로 정상이에요(브라우저 전체는 꺼지지 않았어요).");
        if (await TypeIntoOurBrowser(_loopBrowserPid, page) is { } why2) return (false, why2);
        await Task.Delay(4000);
        bool alive = IsAlive(_loopBrowserPid);
        T(5, b.Name, alive ? "브라우저는 그대로 — 페이지를 다시 열었어요(탭 하나만 꺼졌던 것)" : "브라우저가 꺼져 있어요", alive ? "good" : "bad");
        RoundSet(verified: alive ? "페이지 다시 열림 · 브라우저는 그대로" : "브라우저가 꺼짐");
        BringToFront();
        if (!alive) return (false, "브라우저 전체가 꺼졌어요.");
        AddAutoLog("확인: 페이지 다시 열림");
        LoopShot($"r{_loopRound}-5-확인");
        _loopStage = 6;
        TraceNow(6);
        T(6, "원복", "바꾼 것이 없어 되돌릴 것도 없어요", "dim");
        if (!await AutoWait(AutoStepMs)) return (false, null);
        chkAutoDiagnose.IsChecked = true;
        return (true, null);
    }
}
