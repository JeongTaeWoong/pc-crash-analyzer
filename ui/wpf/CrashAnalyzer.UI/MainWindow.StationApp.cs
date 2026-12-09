// 스테이션 — 실제 프로그램의 알려진 버그(Blender · Notepad++ · Python) (2026-12-09, 정태웅: "권장순서대로 모두 진행").
// Godot 스테이션과 같은 여섯 단계를, 프로그램을 바꿔 끼울 수 있게 따로 짰다(Services/DemoApps.cs):
//   ① 버그가 있는 공식 판으로 같은 작업 → 꺼짐(종료 코드 · 그 프로그램의 자체 크래시 로그)
//   ② 수집기가 Windows 오류 기록을 받아 스스로 표시 — 15초 안에 없으면(Blender 처럼 스스로 처리하는 크래시) '꺼졌어요' 표시를 대신 보냄
//   ③ 엔진 · ③+ AI 진단과 웹에서 고친 판 찾기 → ④ 엔진의 점검 '업데이트 후 재현'을 앱 안 실행기가(원복 지점 먼저) — 시연용 '설치된 버전' 표시만 바꾼다
//   ⑤ 고친 판으로 같은 작업을 다시 → 꺼지지 않으면 '증상이 사라졌어요' → 해결책 적용 기록 → ⑥ 실행기의 되돌리기로 버그 판에 → 다음 바퀴
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using CrashAnalyzer.UI.Services;
using CrashAnalyzer.UI.Services.Executor;
using CrashAnalyzer.UI.Models;

namespace CrashAnalyzer.UI;

public partial class MainWindow
{
    private ExecEntry? _appUpdateEntry;   // 이번 바퀴의 업데이트(앱 안 실행기의 기록) — ⑥ 에서 이것을 되돌린다
    private const int StationMaxSkippedChecks = 20;   // ④ 에서 업데이트 점검이 올 때까지 넘길 수 있는 엔진 점검 수(Godot 스테이션과 같은 20)

    private async void StartAppLoop(DemoApp app)
    {
        try { await AppLoopAsync(app); }
        catch (Exception ex) { SetStatus("반복 시연을 진행하지 못했어요: " + ex.Message); LoopNote("ERROR " + ex); }
    }

    private async Task AppLoopAsync(DemoApp app)
    {
        if (_demoRunning || _loopActive || _autoPlay || _godotRepeat) return;
        if (_repoRoot is null || _collector is null || _engine is null || _session is null) { LoopFinishedCli("FAIL 엔진 · 수집기가 준비되지 않음", 1); return; }
        if (DemoApps.AppRoot(app) is not { } root) { LoopFinishedCli($"FAIL demo-apps\\{app.Id} 폴더(버그 판 · 고친 판)가 없음", 1); return; }
        if (!SuppressDialogs && MessageBox.Show(this,
                $"반복 시연 — {app.Name} {app.BuggyVer} (실제 프로그램의 알려진 버그)\n\n" +
                $"① {app.Name} {app.BuggyVer} 공식 판으로 '{app.Bug}'을(를) 합니다 — 꺼집니다.\n" +
                "② 수집기가 기록합니다(Windows 오류 기록이 없으면 단축키와 같은 '꺼졌어요' 표시를 보냅니다). ③ 엔진과 AI 가 진단하고 웹에서 고친 판을 찾습니다.\n" +
                $"④ 점검 '프로그램 업데이트 후 재현'을 실행합니다 — 시연용 조치라 PC 의 프로그램은 건드리지 않고 demo-apps\\{app.Id} 폴더의 '설치된 버전' 표시만 {app.FixedVer} 로 바꿉니다.\n" +
                $"⑤ {app.FixedVer} 로 같은 작업을 다시 해서 꺼지지 않는지 확인하고, ⑥ 그 조치를 되돌립니다({app.BuggyVer}). 그러면 다시 꺼지므로 다음 바퀴로 갑니다.\n\n" +
                "조치 수준 Lv2(설정 변경 · 원클릭 동의 — 되돌릴 수 있음)로 진행할까요?" + StationConsentNote(),
                $"반복 시연 — {app.Name}", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes) return;

        _loopActive = true;
        _demoRunning = true;
        btnDemoFault.IsEnabled = false;
        _loopRound = 0;
        string end = "반복 시연을 멈췄어요.";
        int code = 1;
        string modeBefore = _mode;                 // 끝날 때 처음대로 — StationRestoreMode
        bool? dryRunBefore = chkDryRun.IsChecked;
        StationBegin(app.Id, $"꺼짐 · {app.Name} {app.BuggyVer}");
        try
        {
            if (DemoApps.Installed(app, root) != app.BuggyVer) DemoApps.SetInstalled(app, root, app.BuggyVer);
            if (!_collector.IsRunning)
            {
                OnCollectorStart(this, new RoutedEventArgs());
                if (!_collector.IsRunning) { end = "수집기를 켜지 못해 반복 시연을 시작하지 못했어요."; return; }
                SetStatus("수집기 준비 중… (5초)");
                await Task.Delay(5000);
            }
            PrepareGodotDemoMode();          // '자동으로 해 주세요' + 시험 실행 끔 — 시연용 업데이트만 실제로 한다(이름은 Godot 때의 것)
            _godotDemo = false;
            BeginLoopBand();
            OnNavMain(this, new RoutedEventArgs());
            _autoPlay = true;
            btnAutoPlay.Content = "■ 자동 진행 멈추기";
            LoopNote($"app={app.Id} root={root} buggy={app.BuggyVer} fixed={app.FixedVer}");
            _loopRound = 1;
            (end, code) = await LoopRounds("수집기(Windows 오류 기록) 또는 '꺼졌어요' 표시", "바퀴마다 꺼짐 → 감지 → 진단 → 업데이트 → 확인 → 되돌리기.",
                () => AppRound(app, root),
                async () =>
                {
                    // 막힌 바퀴 뒤: 조치가 남아 있으면 되돌리고 버그 판에서 다시
                    AppLoopCleanup(app, root);
                    await Task.Delay(1500);
                    return null;
                });
        }
        catch (Exception ex)
        {
            end = "반복 시연을 진행하지 못했어요: " + ex.Message;
            LoopNote("ERROR " + ex);
        }
        finally
        {
            string cleaned = AppLoopCleanup(app, root);
            StationRestoreMode(modeBefore, dryRunBefore);   // _loopActive 를 풀기 전에 — 아래 주석
            _loopActive = false;
            _demoRunning = false;
            btnDemoFault.IsEnabled = true;
            chkAutoDiagnose.IsChecked = true;
            StopAutoPlay(end + cleaned);
            LoopShot("end");
            StationEnd();
            LoopFinishedCli((code == 0 ? "OK " : "STOP ") + end, code);
            StationForgetLog();
        }
    }

    /// <summary>
    /// 2026-12-09 밤: 시연이 켠 '자동으로 해 주세요' · 시험 실행 끔을 처음대로 되돌린다. 전에는 그대로 남아서, 스테이션이 끝나 _loopActive 가
    /// 풀리는 순간 화면에 남은 Lv1 점검(예: 막힌 바퀴의 '의심 프로그램 종료' — 학교 PC 에서는 보안 프로그램일 수 있다)을 FillExec 이 사람 없이
    /// 실제로 실행할 수 있었다. 사용자가 고른 것은 이 시연의 조치(시연용 업데이트)이지 그 뒤에 남은 점검이 아니다.
    /// 방식만 되돌리고 다시 검진하지는 않는다(OnModeClick 과 달리) — '직접 할게요'이면 FillExec 이 실행 단추를 감춘다.
    /// </summary>
    private void StationRestoreMode(string mode, bool? dryRun)
    {
        _mode = mode;
        rbModeGuide.IsChecked = mode == "guide";
        rbModeAuto.IsChecked = mode == "auto";
        chkDryRun.IsChecked = dryRun;
        UpdateStatusBar();
        FillExec();
        LoopNote($"mode restored to {mode} dry_run={dryRun}");
    }

    /// <summary>조치(업데이트)가 남아 있으면 실행기의 되돌리기로, 기록이 없으면 표시를 직접 버그 판으로. 띠에 덧붙일 말.</summary>
    private string AppLoopCleanup(DemoApp app, string root)
    {
        try
        {
            if (DemoApps.Installed(app, root) == app.BuggyVer) return "";
            if (_appUpdateEntry is { } entry) { try { _executor.Rollback(entry, "반복 시연이 끝나 처음 상태로 되돌려요"); } catch (Exception) { } }
            if (DemoApps.Installed(app, root) != app.BuggyVer) DemoApps.SetInstalled(app, root, app.BuggyVer);
            _appUpdateEntry = null;
            OnExecChanged();
            LoopNote($"{app.Id} marker restored to {app.BuggyVer}");
            return $" {app.Name} 의 '설치된 버전' 표시는 처음 상태({app.BuggyVer})로 돌려 두었어요.";
        }
        catch (Exception) { return ""; }
    }

    /// <summary>한 바퀴. 끝까지 갔으면 (true, null), 막혔으면 (false, 까닭), 사용자가 멈췄으면 (false, null).</summary>
    private async Task<(bool Ok, string? Message)> AppRound(DemoApp app, string root)
    {
        // ① 문제 발생
        string ver = DemoApps.Installed(app, root);
        LoopStage(1, $"① 문제 발생 — {app.Name} {ver} 로 {app.Bug}", $"실제 프로그램의 공식 판이에요. 이 판에는 알려진 버그가 있어요 — 어떤 버그인지는 ③+ 에서 AI 가 웹에서 찾아요.");
        T(1, "하는 일", $"{app.Name} {ver}(공식 배포판) — {app.Bug}", "dim");
        RoundSet();
        string? before = _sourcePath;
        chkAutoDiagnose.IsChecked = true;
        _demoExpectUntil = DateTime.Now.AddSeconds(app.TimeoutSec + 150);
        _godotLaunchedAt = DateTime.Now;   // 이번 바퀴의 꺼짐을 수집기가 기록하기 시작했는지 보는 기준(MainWindow.StationAi 의 CollectorSawThisCrash)
        DemoApps.RunResult r;
        try { r = await Task.Run(() => DemoApps.RunAsync(app, root)); }
        catch (Exception ex) { return (false, $"{app.Name} 을(를) 실행하지 못했어요: {ex.Message}"); }
        T(1, "실행", r.Command, "raw");
        LoopNote($"round {_loopRound} stage 1 run {app.Id} {ver} exit=0x{r.ExitCode:X8} sec={r.Seconds:0.0} timeout={r.TimedOut} crashlog=\"{r.CrashLogHead}\"");
        if (!DemoApps.IsCrashCode(r.ExitCode))
            return (false, $"{app.Name} {ver} 이(가) 꺼지지 않았어요(종료 코드 0x{r.ExitCode:X8}{(r.TimedOut ? " · 시간 안에 끝나지 않음" : "")}) — 이 PC 에서는 버그가 재현되지 않았어요.");
        T(1, "Windows", $"프로세스가 사라짐 — {r.Seconds:0.0}초 만에 종료 코드 0x{r.ExitCode:X8}" + ((uint)r.ExitCode == 0xC0000005 ? "(접근 위반)" : (uint)r.ExitCode == 0xC000041D ? "(사용자 콜백 안의 예외)" : (uint)r.ExitCode == 0xC0000409 ? "(스택 버퍼 검사 실패)" : r.ExitCode == 11 ? "(Blender 의 자체 처리기가 잡은 크래시)" : ""), "bad");
        if (r.CrashLogHead is { Length: > 0 } head) T(1, app.Name, "자체 크래시 로그: " + head, "raw");
        AddAutoLog($"{app.Name} {ver} 꺼짐 (0x{r.ExitCode:X8})");

        // ② 탐지
        _loopStage = 2;
        TraceNow(2);
        bool marked = false;
        for (int i = 0; i < GodotMarkAfterSec * 2 && !CollectorSawThisCrash(); i++)
        {
            if (!_autoPlay) return (false, null);
            await Task.Delay(500);
        }
        if (!CollectorSawThisCrash())
        {
            if (!_collector!.Mark("app_crash " + app.Exe)) return (false, "수집기가 꺼져 있어 표시를 보내지 못했어요.");
            marked = true;
            T(2, "사용자", $"'꺼졌어요' 표시(단축키 Ctrl+Shift+F12 와 같음 — 시연이 대신 보냄): {app.Name} 은(는) 크래시를 스스로 처리해 Windows 오류 기록이 남지 않아요", "head");
            if (_roundNow is { } rr) rr.Detected = "'꺼졌어요' 표시(Windows 오류 기록이 없어 시연이 대신 보냄)";
            LoopNote($"round {_loopRound} no crash event from Windows within {GodotMarkAfterSec}s -> mark app_crash {app.Exe}");
        }
        else if (_roundNow is { } rr2) rr2.Detected = "수집기가 스스로 감지(Windows 오류 기록)";
        ShowAutoBanner(marked ? "② 탐지 — '꺼졌어요' 표시로 블랙박스가 기록을 저장해요" : "② 탐지 — 수집기가 Windows 의 오류 기록을 받아 스스로 표시했어요",
                       "표시한 때 앞 5분은 이미 메모리(링버퍼)에 있고, 뒤 30초를 더 모은 뒤 디스크에 씁니다.");
        int rec = await LoopWaitRecord(before, timeoutSec: 120, symptom: "app_crash");
        if (rec < 0) return (false, null);
        if (rec == 0) return (false, "기록이 저장되고 검진되기를 기다리다 멈췄어요.");
        chkAutoDiagnose.IsChecked = false;
        BringToFront();

        // ③ 진단
        var cands = CandidatesNow();
        string top = cands.Count > 0 ? CandidateName(Str(cands[0]?["id"])) : "(후보 없음)";
        double topPct = cands.Count > 0 ? Num(cands[0]?["probability"]) * 100 : 0;
        LoopStage(3, $"③ 진단 — 1순위: {ShortName(top)} {topPct:0}%", "엔진(규칙 기반)이 기록만 보고 낸 순위예요. 아래 칸에 후보마다의 근거와 점수가 있어요.");
        TraceDiagnosis();
        RoundSet(top: $"{ShortName(top)} {topPct:0}%");
        LoopNote($"round {_loopRound} stage 3 diagnosed top={top} {topPct:0.0}%");
        if (!await AutoWait(AutoStepMs + 1000)) return (false, null);
        if (!await StationAiAsync(app.Note, $"{app.Name} {app.FixedVer}")) return (false, null);

        // ④ 조치: 엔진의 점검 순서대로 — 시연용 업데이트가 오면 앱 안 실행기로, 그 앞의 다른 점검은 '할 수 없어요'로 넘긴다
        // 2026-12-09 밤(정태웅 — 컴퓨터실 4번: "V3, 알약 등등 보안프로그램이 있어서 … 1순위 파이썬이지만 후순위로 보안프로그램 종료 후 세션 종료"):
        // 엔진은 1순위부터가 아니라 '걸리는 시간 대비 원인을 가릴 가능성' 순으로 점검을 낸다(백신 잠시 멈춤 120초 · 업데이트 420초).
        // 보안 프로그램 · 오늘 설치된 프로그램이 많은 PC 에서는 업데이트 점검이 다섯째 · 여섯째로 밀리는데, 여기서 넷만 넘기고 바퀴를 '막힘'으로 끝내서
        // 바퀴마다 같은 자리에서 막혔다(학교 PC 와 같은 사본으로 재현 — V3 · 알약 · Defender · 오늘 바뀐 프로그램 셋이면 업데이트는 6번째).
        // Godot 스테이션(MainWindow.xaml.cs)처럼 20개까지 넘기고, 넘긴 점검과 까닭을 추적 화면 ④ 칸에 남긴다.
        string automation = "", label = "";
        for (int guard = 0; ; guard++)
        {
            if (!_autoPlay) return (false, null);
            if (Str(_view?["status"]) != "checking" || _view?["next_check"] is not JsonNode nc)
                return (false, "엔진이 다음 점검을 내지 않았어요.");
            label = Str(nc["label"]);
            automation = Str(nc["action"]?["automation"]);
            if (DemoFaults.IsDemoUpdate(automation) && DemoApps.ForExe(automation.Split(':')[1]) == app) break;
            if (guard >= StationMaxSkippedChecks) return (false, $"엔진의 점검을 {guard}개 넘겨도 업데이트 점검이 오지 않았어요(지금 '{label}').");
            string subject = automation.Split(':') is { Length: > 1 } ap ? ap[1] : "";
            int costMin = (int)Math.Round(Num(nc["cost_seconds"]) / 60);
            string why = ActionExecutor.WhyNotSupported(automation) is { } w && !automation.StartsWith("stop_process:", StringComparison.Ordinal)
                ? w : "이 시연은 PC 의 보안 프로그램 · 드라이버 · 다른 프로그램을 건드리지 않아요";
            ShowAutoBanner("④ 점검: " + label + (subject.Length > 0 ? " (" + subject + ")" : "") + " → 건너뜀",
                           $"엔진은 1순위부터가 아니라 '걸리는 시간 대비 원인을 가릴 가능성'이 큰 점검부터 내요(이 점검 약 {Math.Max(1, costMin)}분). " +
                           why + " — '할 수 없어요'로 알리고 다음 점검으로 가요.");
            T(4, "엔진", $"점검 {guard + 1}: {label}" + (subject.Length > 0 ? $" ({subject})" : "") + $" → 건너뜀 — {why}", "dim");
            LoopNote($"round {_loopRound} stage 4 skip #{guard + 1} {Str(nc["check_id"])} automation={automation}");
            if (!await AutoWait(AutoStepMs)) return (false, null);
            await AutoPress(btnSkipped);
            if (!_autoPlay) return (false, null);
            await Report("skipped");
            AddAutoLog("점검 " + label + " → 건너뜀");
        }
        LoopStage(4, $"④ 조치 — {label}: {app.Name} {app.BuggyVer} → {app.FixedVer}", "실행기가 원복 지점(바꾸기 전 버전)을 먼저 적고 '설치된 버전' 표시를 바꿔요. PC 에 깔린 프로그램은 건드리지 않아요.");
        T(4, "엔진", $"점검 '{label}' 의 조치: {automation}", "raw");
        if (!await AutoWait(AutoStepMs)) return (false, null);
        await AutoPress(btnExecRun);
        if (!_autoPlay) return (false, null);
        var execTarget = CurrentExecTarget();
        string? execSession = _session?.SessionPath;
        await RunCurrentActionAsync();
        _appUpdateEntry = execTarget is { } et && execSession is not null ? _executor.Latest(execSession, et.Context) : null;
        string now = DemoApps.Installed(app, root);
        if (now != app.FixedVer) return (false, $"실행기가 업데이트를 하지 않았어요(지금 {now}) — [조치 기록]을 확인해 주세요.");
        T(4, "실행기", $"원복 지점 먼저 기록: 바꾸기 전 버전 = {app.BuggyVer}", "raw");
        T(4, "실행기", $"실행: 설치된 버전 {app.BuggyVer} → {app.FixedVer}", "raw");
        T(4, "알림", $"시연용 조치예요 — demo-apps\\{app.Id} 의 '설치된 버전' 표시만 바꿉니다(고친 공식 판은 그 폴더에 미리 받아 두었어요)", "dim");
        RoundSet(action: $"업데이트 {app.BuggyVer} → {app.FixedVer} (시연용 표시)");
        AddAutoLog($"조치: {app.Name} {app.BuggyVer} → {app.FixedVer}");
        LoopShot($"r{_loopRound}-4-조치");

        // ⑤ 해결 확인: 같은 작업을 다시
        LoopStage(5, $"⑤ 해결 확인 — 같은 작업 다시: {app.Name} {app.FixedVer}", "같은 파일 · 같은 조작을 고친 판으로 다시 해요. 꺼지지 않으면 엔진에 '증상이 사라졌어요'로 알려요.");
        DemoApps.RunResult r2;
        try { r2 = await Task.Run(() => DemoApps.RunAsync(app, root)); }
        catch (Exception ex) { return (false, $"{app.Name} {app.FixedVer} 을(를) 실행하지 못했어요: {ex.Message}"); }
        bool fixedOk = !DemoApps.IsCrashCode(r2.ExitCode);
        T(5, "실행", r2.Command, "raw");
        string how = r2.TimedOut ? $"{r2.Seconds:0}초 동안 꺼지지 않음" : $"{r2.Seconds:0.0}초 뒤 종료 코드 0x{r2.ExitCode:X8}";
        T(5, "Windows", fixedOk ? $"꺼지지 않음 — {how}" + (r2.OkFile ? $" · 결과물 {app.OkFile} 이 생김" : "") : $"또 꺼짐 — {how}", fixedOk ? "good" : "bad");
        if (app.Id == "python" && r2.Output.Length > 0) T(5, "Python", r2.Output.Split('\n').Last().Trim(), "raw");
        RoundSet(verified: $"같은 작업 다시 → {(fixedOk ? "꺼지지 않음" : "또 꺼짐")}" + (r2.OkFile ? $" · {app.OkFile}" : ""));
        LoopNote($"round {_loopRound} stage 5 rerun exit=0x{r2.ExitCode:X8} sec={r2.Seconds:0.0} okfile={r2.OkFile} installed={DemoApps.Installed(app, root)}");
        BringToFront();
        if (!await AutoWait(AutoStepMs)) return (false, null);
        await AutoPress(fixedOk ? btnSolved : btnNotSolved);
        if (!_autoPlay) return (false, null);
        await Report(fixedOk ? "solved" : "not_solved");
        if (!fixedOk) return (false, $"{app.FixedVer} 에서도 꺼졌어요 — 업데이트는 해결책이 아니에요(실행기가 되돌려요).");
        AddAutoLog($"확인: {app.FixedVer} 에서 꺼지지 않음 → '증상이 사라졌어요'");
        if (Str(_view?["status"]) == "confirmed")
        {
            string remedyId = lvRemedies.SelectedItem is RemedyRow rr3 ? rr3.RemedyId : "";
            string appliedAt = txtAppliedAt.Text.Trim();
            await AutoPress(btnApply);
            if (!_autoPlay) return (false, null);
            await RunSession(s => s.ApplyFix(remedyId, appliedAt));
            AddAutoLog("해결책 적용 기록" + (remedyId.Length > 0 ? " (" + remedyId + ")" : ""));
        }
        LoopShot($"r{_loopRound}-5-해결");
        if (_loopMaxRounds > 0 && _loopRound >= _loopMaxRounds) return (true, null);   // 마지막 바퀴는 finally 에서 되돌린다

        // ⑥ 원복
        LoopStage(6, $"⑥ 원복 — 방금 한 조치(업데이트)를 되돌립니다: {app.Name} {app.FixedVer} → {app.BuggyVer}",
                  "제품의 [지금 되돌리기]와 같은 일이에요. 실행 전에 적어 둔 '바꾸기 전 버전'으로 돌려요. 그러면 같은 작업에서 다시 꺼져요 → 다음 바퀴.");
        if (!await AutoWait(AutoStepMs)) return (false, null);
        var entry = _appUpdateEntry;
        if (entry != null) await Task.Run(() => _executor.Rollback(entry, "반복 시연: 다음 바퀴를 위해 처음 상태로 되돌려요"));
        if (DemoApps.Installed(app, root) != app.BuggyVer) DemoApps.SetInstalled(app, root, app.BuggyVer);
        _appUpdateEntry = null;
        OnExecChanged();
        T(6, "실행기", $"원복 지점대로: 설치된 버전 → {DemoApps.Installed(app, root)}", "raw");
        AddAutoLog($"원복: {app.Name} {app.BuggyVer} 으로 되돌림");
        LoopShot($"r{_loopRound}-6-원복");
        if (!await AutoWait(AutoStepMs)) return (false, null);
        // 다음 바퀴를 위해 새 세션(새 기록)으로 — 자동 진행을 다시 켠다
        chkAutoDiagnose.IsChecked = true;
        return (true, null);
    }
}
