using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using CrashAnalyzer.UI.Services;

namespace CrashAnalyzer.UI;

// 반복 시연 — 멈춤(다른 프로그램을 기다리다 '응답 없음') (2026-12-06 밤)
//
// 꺼짐(Godot) · 느려짐(브라우저)에 이은 세 번째 케이스. 실제 프로그램으로는 '원할 때마다 멈추는' 것을 만들 수 없어 시험 프로그램 둘로 한다
// (띠와 시작 확인 창에 그렇게 적는다):
//   FaultLab.exe 가 PrintQueueHelper.exe 의 창에 메시지를 보내고 대답을 기다린다 → 상대가 대답하지 않아 FaultLab 의 창이 '응답 없음'이 된다.
// 한 바퀴 = ① 멈춤 → ② 사용자의 '멈췄어요' 표시 → ③ 엔진의 진단(수집기가 읽은 대기 사슬: 누구를 기다리는가) → ④ 실행기(ce-exec)가 Lv1 로
// 기다리게 한 상대만 끝낸다(원복 지점 먼저 · 멈춘 프로그램은 건드리지 않는다) → ⑤ 멈췄던 창이 다시 응답하는지 실행기가 확인 → ⑥ 원복 지점대로
// 상대를 다시 켠다. 멈췄던 프로그램을 닫았다 다시 열어 같은 일을 시키면 다시 멈춘다 → 다음 바퀴.
// 화면은 판단하지 않는다: 원인 · 다음 점검은 엔진이, 끝내도 되는지 · 다시 응답하는지는 실행기가 정한다. 실행기에는 '이 시연이 켠 상대만'이라는
// 한계(--only-roots)를 건다. 이 시연이 끝낼 수 있는 것은 설치 폴더의 그 시험 프로그램 둘뿐이다(경로로 확인한다).
public partial class MainWindow
{
    private const string HangVictimName = "FaultLab";
    private const string HangPartnerName = "PrintQueueHelper";
    private Process? _hangVictim;          // 우리가 켠 '멈추는' 프로그램
    private string _hangVictimExe = "", _hangPartnerExe = "";
    private (int X, int Y) _hangPlace;     // 멈추는 창을 놓을 자리(진단 화면에 가리지 않게)

    private async void StartHangLoop()
    {
        try { await HangLoopAsync(); }
        catch (Exception ex) { SetStatus("반복 시연을 진행하지 못했어요: " + ex.Message); LoopNote("ERROR " + ex); }
    }

    private async Task HangLoopAsync()
    {
        if (_demoRunning || _loopActive || _autoPlay || _godotRepeat) return;
        if (_repoRoot is null || _collector is null || _engine is null || _session is null) { SetStatus("엔진 · 수집기가 준비되지 않아 반복 시연을 시작할 수 없어요"); LoopFinishedCli("FAIL 엔진 · 수집기 없음", 1); return; }
        if (LoopTools(out string why) is not { } tools) { SetStatus("반복 시연을 시작할 수 없어요: " + why); LoopFinishedCli("FAIL " + why, 1); return; }
        string? victimExe = DemoFaults.ExePath(_repoRoot);
        string partnerExe = victimExe is null ? "" : Path.Combine(Path.GetDirectoryName(victimExe)!, HangPartnerName + ".exe");
        if (victimExe is null || !File.Exists(partnerExe))
        {
            SetStatus("시험 프로그램(FaultLab · PrintQueueHelper)이 없어 멈춤 반복 시연을 시작할 수 없어요");
            LoopFinishedCli("FAIL 시험 프로그램 없음", 1);
            return;
        }
        _hangVictimExe = Path.GetFullPath(victimExe);
        _hangPartnerExe = Path.GetFullPath(partnerExe);

        if (!SuppressDialogs)
        {
            var ask = MessageBox.Show(this,
                "반복 시연 — 멈춤(응답 없음) · 시험 프로그램\n\n" +
                "① 시험 프로그램 FaultLab 이 다른 시험 프로그램 PrintQueueHelper 의 대답을 기다리다 창이 '응답 없음'이 됩니다.\n" +
                "② 단축키(Ctrl+Shift+F12)와 같은 '멈췄어요' 표시를 보내 블랙박스 기록을 남깁니다.\n" +
                "③ 엔진이 진단하고(수집기가 읽은 '누구를 기다리는가'), ④ 실행기가 Lv1(일시 조치)로 기다리게 한 상대만 끝냅니다 — 원복 지점을 먼저 적고, 멈춘 프로그램은 건드리지 않습니다.\n" +
                "⑤ 멈췄던 창이 다시 응답하는지 확인하고, ⑥ 원복 지점대로 상대를 다시 켭니다. 같은 일을 다시 시키면 또 멈추므로 다음 바퀴로 갑니다.\n\n" +
                "실제 프로그램은 원할 때마다 멈추게 할 수 없어 이 케이스만 시험 프로그램으로 합니다. 진단 · 조치 · 확인 · 원복은 제품의 것 그대로예요.\n\n" +
                "조치 수준 Lv1(일시 조치: 프로그램 끝내기 · 되돌리면 다시 켜짐)로 진행할까요?\n" +
                "띠의 [⏸ 일시정지](F8) · [⏭ 한 단계](F9) · [■ 멈추기]로 언제든 멈출 수 있어요. 멈추면 시연이 켠 시험 프로그램을 닫습니다." + StationConsentNote(),
                "반복 시연 — 조치 수준 고르기", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes);
            if (ask != MessageBoxResult.Yes) return;
        }

        _loopActive = true;
        _demoRunning = true;
        btnDemoFault.IsEnabled = false;
        _loopRound = 0;
        _loopBrowserPid = 0;
        string end = "반복 시연을 멈췄어요.";
        int code = 1;
        StationBegin("hang", "멈춤 · 시험 프로그램");
        try
        {
            if (!_collector.IsRunning)
            {
                OnCollectorStart(this, new RoutedEventArgs());
                if (!_collector.IsRunning) { end = "수집기를 켜지 못해 반복 시연을 시작하지 못했어요."; return; }
                SetStatus("수집기 준비 중… (5초)");
                await Task.Delay(5000);
            }
            _godotDemo = false;
            ArrangeForHang();
            BeginLoopBand();
            OnNavMain(this, new RoutedEventArgs());
            _autoPlay = true;
            btnAutoPlay.Content = "■ 자동 진행 멈추기";
            LoopNote($"hang loop victim={_hangVictimExe} partner={_hangPartnerExe}");
            // 앞선 시연이 남긴 같은 시험 프로그램이 있으면 닫고 시작한다 — 이름으로 상대를 찾는 프로그램이라 섞이면 안 된다
            int stray = await Task.Run(HangCloseOurs);
            if (stray > 0) LoopNote($"closed {stray} leftover test program(s)");

            _loopRound = 1;
            LoopStage(1, "① 문제 만들기 — 시험 프로그램 둘을 켭니다 (FaultLab · PrintQueueHelper)",
                      "FaultLab 이 PrintQueueHelper 의 창에 메시지를 보내고 대답을 기다려요. 상대는 대답하지 않아요 — 화면 한쪽의 작은 창이 '응답 없음'이 돼요.");
            if (!await AutoWait(AutoStepMs)) return;
            if (await HangStart() is { } startWhy) { end = startWhy; return; }

            (end, code) = await LoopRounds("사용자의 '멈췄어요' 표시", "바퀴마다 멈춤 → 표시 → 진단 → 기다리게 한 상대 끝내기 → 다시 응답 확인 → 원복.",
                () => HangRound(tools),
                async () =>
                {
                    int n = await Task.Run(HangCloseOurs);
                    LoopNote($"closed {n} test program(s) for a fresh round");
                    await Task.Delay(1500);
                    return await HangStart();
                });
        }
        catch (Exception ex)
        {
            end = "반복 시연을 진행하지 못했어요: " + ex.Message;
            LoopNote("ERROR " + ex);
        }
        finally
        {
            int closed = 0;
            try { closed = HangCloseOurs(); } catch (Exception) { }
            if (closed > 0) LoopNote($"closed {closed} test program(s)");
            _loopActive = false;
            _demoRunning = false;
            btnDemoFault.IsEnabled = true;
            chkAutoDiagnose.IsChecked = true;
            RestoreBoundsAfterLoop();
            StopAutoPlay(end + (closed > 0 ? " 시연이 켠 시험 프로그램은 닫았어요." : ""));
            LoopShot("end");
            StationEnd();
            LoopFinishedCli((code == 0 ? "OK " : "STOP ") + end, code);
            StationForgetLog();
        }
    }

    /// <summary>
    /// 멈추는 창이 진단 화면에 가리지 않게 자리를 잡는다. 화면이 넓으면 브라우저 시연처럼 앱을 왼쪽에 두고 오른쪽에,
    /// 좁으면 앱을 조금 줄여 아래에 띠만큼 자리를 낸다(창은 '늘 위'로 켜므로 앱을 더 줄일 수 없어도 보인다).
    /// </summary>
    private void ArrangeForHang()
    {
        Rect wa = DemoArea ?? SystemParameters.WorkArea;
        if (ArrangeForLoop() is { } right)
        {
            _hangPlace = (right.X + 40, right.Y + 120);
            return;
        }
        if (!(SuppressDialogs && _loopShotDir != null && Left < -1000))
        {
            _boundsBeforeLoop = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : null;
            WindowState = WindowState.Normal;
            Left = wa.Left; Top = wa.Top; Width = Math.Max(MinWidth, wa.Width); Height = Math.Max(MinHeight, wa.Height - 180);
        }
        _hangPlace = ((int)(wa.Right - 450), (int)(wa.Bottom - 172));
    }

    /// <summary>상대(대답하지 않는 프로그램)를 켜고, 이어서 멈추는 프로그램을 켠다. 못 하면 까닭.</summary>
    private async Task<string?> HangStart()
    {
        try
        {
            var psi = new ProcessStartInfo(_hangPartnerExe) { WorkingDirectory = Path.GetDirectoryName(_hangPartnerExe)!, UseShellExecute = false, CreateNoWindow = true };
            foreach (string a in new[] { "hold", "window", "86400" }) psi.ArgumentList.Add(a);
            using var partner = Process.Start(psi);
            if (partner is null) return "상대 시험 프로그램(PrintQueueHelper)을 켜지 못했어요.";
            _loopBrowserPid = partner.Id;       // 실행기에 거는 한계(--only-roots)의 대상
            LoopNote($"partner started pid={partner.Id}");
        }
        catch (Exception ex) { return "상대 시험 프로그램(PrintQueueHelper)을 켜지 못했어요: " + ex.Message; }
        await Task.Delay(3000);                 // 상대가 창을 만들 시간
        return HangLaunchVictim();
    }

    private string? HangLaunchVictim()
    {
        try
        {
            var psi = new ProcessStartInfo(_hangVictimExe) { WorkingDirectory = Path.GetDirectoryName(_hangVictimExe)!, UseShellExecute = false, CreateNoWindow = true };
            // hang-wait message <기다릴 초> <보고까지 0> <상대> <풀린 뒤 창을 둘 초>: 사람이 멈춰 놓고 설명하는 동안 스스로 풀리지 않게 넉넉히
            foreach (string a in new[] { "hang-wait", "message", "3600", "0", HangPartnerName, "3600" }) psi.ArgumentList.Add(a);
            psi.Environment["FAULTLAB_WINDOW_X"] = _hangPlace.X.ToString();
            psi.Environment["FAULTLAB_WINDOW_Y"] = _hangPlace.Y.ToString();
            psi.Environment["FAULTLAB_WINDOW_TOPMOST"] = "1";
            _hangVictim?.Dispose();
            _hangVictim = Process.Start(psi);
            if (_hangVictim is null) return "시험 프로그램(FaultLab)을 켜지 못했어요.";
            LoopNote($"victim started pid={_hangVictim.Id}");
            AddAutoLog($"FaultLab 켬 (pid {_hangVictim.Id}) — PrintQueueHelper 의 대답을 기다림");
            return null;
        }
        catch (Exception ex) { return "시험 프로그램(FaultLab)을 켜지 못했어요: " + ex.Message; }
    }

    /// <summary>설치 폴더의 그 시험 프로그램인가(경로로 확인) — 이 시연이 닫을 수 있는 것은 이것뿐이다.</summary>
    private static bool IsOurTestProgram(Process p, string exe)
    {
        try { return string.Equals(Path.GetFullPath(p.MainModule?.FileName ?? ""), exe, StringComparison.OrdinalIgnoreCase); }
        catch (Exception) { return false; }
    }

    /// <summary>지금 떠 있는 상대(우리 폴더의 PrintQueueHelper) 가운데 가장 나중에 켜진 것의 PID. 없으면 0.</summary>
    private int HangFindPartner()
    {
        int pid = 0;
        DateTime newest = DateTime.MinValue;
        foreach (var p in Process.GetProcessesByName(HangPartnerName))
        {
            try
            {
                if (IsOurTestProgram(p, _hangPartnerExe) && !p.HasExited && p.StartTime > newest) { newest = p.StartTime; pid = p.Id; }
            }
            catch (Exception) { }
            finally { p.Dispose(); }
        }
        return pid;
    }

    /// <summary>멈췄던(지금은 응답하는) 프로그램을 닫는다: 먼저 창에 닫기를 요청하고, 안 닫히면 끝낸다(우리 시험 프로그램).</summary>
    private void HangCloseVictim()
    {
        foreach (var p in Process.GetProcessesByName(HangVictimName))
        {
            try
            {
                if (!IsOurTestProgram(p, _hangVictimExe) || p.HasExited) continue;
                if (p.MainWindowHandle != IntPtr.Zero) p.CloseMainWindow();
                if (!p.WaitForExit(2500)) p.Kill();
                p.WaitForExit(2000);
            }
            catch (Exception) { }
            finally { p.Dispose(); }
        }
        _hangVictim?.Dispose();
        _hangVictim = null;
    }

    /// <summary>이 시연이 켠 시험 프로그램 둘(멈추는 쪽 · 상대)을 닫는다. 닫은 개수.</summary>
    private int HangCloseOurs()
    {
        int n = 0;
        foreach (var (name, exe) in new[] { (HangVictimName, _hangVictimExe), (HangPartnerName, _hangPartnerExe) })
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                try
                {
                    if (!IsOurTestProgram(p, exe) || p.HasExited) continue;
                    p.Kill();
                    p.WaitForExit(3000);
                    n++;
                }
                catch (Exception) { }
                finally { p.Dispose(); }
            }
        }
        _hangVictim?.Dispose();
        _hangVictim = null;
        return n;
    }

    /// <summary>멈추는 프로그램의 창이 실제로 '응답 없음'이 될 때까지. 1 = 멈춤, 0 = 시간 초과(또는 프로그램이 끝남), -1 = 사용자가 멈춤.</summary>
    private async Task<int> HangWaitHung(int timeoutSec)
    {
        var until = DateTime.Now.AddSeconds(timeoutSec);
        while (DateTime.Now < until)
        {
            if (!_autoPlay) return -1;
            if (_autoPaused && !await AutoHoldIfPaused()) return -1;
            var v = _hangVictim;
            if (v is null) return 0;
            // Process.Responding: 창이 메시지에 답하는지 Windows 에 묻는다(답이 없으면 5초 뒤 false) — 화면이 서지 않게 다른 스레드에서
            int state = await Task.Run(() =>
            {
                try
                {
                    v.Refresh();
                    if (v.HasExited) return -1;
                    return v.MainWindowHandle != IntPtr.Zero && !v.Responding ? 1 : 0;
                }
                catch (Exception) { return 0; }
            });
            if (state == 1) return 1;
            if (state == -1) return 0;
            pbAutoWait.Value = Math.Max(0, (until - DateTime.Now).TotalSeconds / timeoutSec);
            await Task.Delay(700);
        }
        return 0;
    }

    /// <summary>그 조치(stop_process:대상)의 대상이 이 프로그램 이름인가.</summary>
    private static bool StopTargetIs(string automation, string processName)
    {
        if (!automation.StartsWith("stop_process:", StringComparison.Ordinal)) return false;
        string subject = automation["stop_process:".Length..];
        int colon = subject.IndexOf(':');
        if (colon >= 0) subject = subject[..colon];
        subject = subject.Trim();
        if (subject.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) subject = subject[..^4];
        return string.Equals(subject, processName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>한 바퀴. 끝까지 갔으면 (true, null), 막혔으면 (false, 까닭), 사용자가 멈췄으면 (false, null).</summary>
    private async Task<(bool Ok, string? Message)> HangRound((string Engine, string CeExec) tools)
    {
        // ① 문제 발생: 창이 실제로 '응답 없음'이 될 때까지 기다린다
        if (_loopRound > 1)
            LoopStage(1, "① 문제 발생 — 다시 연 프로그램이 같은 상대를 기다리다 또 멈춤",
                      "되돌리기로 상대 프로그램이 다시 켜졌어요. 같은 일을 다시 시키자 또 멈춰요 — 화면 한쪽의 작은 창(FaultLab)을 보세요.");
        txtAutoWhy.Text = "FaultLab 의 창이 '응답 없음'이 될 때까지 기다려요(Windows 에 그 창이 메시지에 답하는지 물어요).";
        int hung = await HangWaitHung(45);
        if (hung < 0) return (false, null);
        if (hung == 0) return (false, "시험 프로그램을 켰지만 창이 멈추지 않았어요(상대 프로그램이 켜지지 않았을 수 있어요).");
        AddAutoLog("문제 발생: FaultLab 의 창이 응답 없음");
        LoopNote("hung");

        if (!await LoopCountdown(12, "블랙박스가 이 상황을 기록하는 중",
                                 "수집기는 멈춘 창의 스레드가 누구를 기다리는지(대기 사슬)를 읽어 둬요. 지금은 메모리의 링버퍼에만 있고, 표시하기 전에는 디스크에 쓰지 않아요.")) return (false, null);

        // ② 탐지: 멈춤도 Windows 가 스스로 기록하지 않는다(사용자가 강제로 닫아야 기록이 남는다) — 사용자의 표시가 탐지다
        LoopStage(2, "② 탐지 — '멈췄어요' 표시 (시연이 사용자 대신 보냄 · 단축키 Ctrl+Shift+F12 와 같음)",
                  "멈춘 창을 앞에 두고 단축키를 누른 것과 같아요(시연이 대신 누름). 블랙박스가 그 순간 앞뒤를 저장해요. 무엇을 기다리는지는 알려 주지 않아요.");
        if (!await AutoWait(AutoStepMs)) return (false, null);
        chkAutoDiagnose.IsChecked = true;
        string? before = _sourcePath;
        if (!_collector!.Mark("freeze " + HangVictimName + ".exe")) return (false, "수집기가 꺼져 있어 표시를 보내지 못했어요.");
        AppendLog("[반복 시연] 수동 마킹: m freeze " + HangVictimName + ".exe (무엇을 기다리는지는 알려 주지 않음)");
        AddAutoLog("'멈췄어요' 표시 → 블랙박스가 기록 저장");
        LoopNote("marked freeze");
        int rec = await LoopWaitRecord(before, timeoutSec: 110, symptom: "freeze");
        if (rec < 0) return (false, null);
        if (rec == 0) return (false, "기록이 저장되고 검진되기를 기다리다 멈췄어요.");
        chkAutoDiagnose.IsChecked = false;     // 진행 중에 늦게 저장된 다른 기록이 화면을 바꾸지 않게
        BringToFront();

        // ③ 진단: 엔진이 낸 것을 그대로 읽는다
        var cands = CandidatesNow();
        string top = cands.Count > 0 ? CandidateName(Str(cands[0]?["id"])) : "(후보 없음)";
        double topPct = cands.Count > 0 ? Num(cands[0]?["probability"]) * 100 : 0;
        string second = cands.Count > 1 ? $" · 2순위 {ShortName(CandidateName(Str(cands[1]?["id"])))} {Num(cands[1]?["probability"]) * 100:0}%" : "";
        LoopStage(3, $"③ 진단 — 1순위: {ShortName(top)} {topPct:0}%",
                  "엔진(규칙 기반)이 기록만 보고 낸 순위예요" + ShortName(second) + ". 근거는 수집기가 읽은 대기 사슬이에요 — 아래 화면에서 볼 수 있어요.");
        AddAutoLog($"진단: 1순위 {ShortName(top)} {topPct:0}%");
        RoundSet(top: $"{ShortName(top)} {topPct:0}%");
        LoopNote($"diagnosed top={top} {topPct:0.0}%{second} snapshot={_sourcePath}");
        if (!await AutoWait(AutoStepMs + 1500)) return (false, null);

        // 점검: 사람이 직접 하는 것은 넘기고, 이 시연이 켠 상대를 끝내는 점검이 오면 실행기에 넘긴다
        string checkId = "", automation = "", label = "";
        for (int guard = 0; ; guard++)
        {
            if (!_autoPlay) return (false, null);
            if (Str(_view?["status"]) != "checking" || _view?["next_check"] is not JsonNode nc)
                return (false, "엔진이 다음 점검을 내지 않았어요.");
            label = Str(nc["label"]);
            string target = Str(nc["target"]);
            checkId = Str(nc["check_id"]);
            automation = Str(nc["action"]?["automation"]);
            if (StopTargetIs(automation, HangPartnerName)) break;
            if (automation.Length == 0 && guard < 3)
            {
                ShowAutoBanner("점검: " + label + " → 사람이 직접 하는 점검", "실행기가 할 수 없는 점검이에요. 시연에서는 '할 수 없어요'로 넘기고 다음 점검으로 가요.");
                LoopNote($"manual check skipped: {checkId}");
                if (!await AutoWait(AutoStepMs + 1000)) return (false, null);
                await AutoPress(btnSkipped);
                if (!_autoPlay) return (false, null);
                await Report("skipped");
                if (!await AutoWait(1200)) return (false, null);
                continue;
            }
            LoopNote($"unexpected next check: {checkId} automation={automation}");
            return (false, $"엔진의 다음 점검은 '{label}" + (target.Length > 0 ? " → " + target : "") + "' 예요. 이 시연이 켠 상대 프로그램을 끝내는 점검이 아니어서 자동으로 실행하지 않았어요.");
        }

        // ④ 조치: 실행기(ce-exec)가 한다 — 화면은 부르고 결과를 옮길 뿐이다
        LoopStage(4, $"④ 조치 (Lv1 일시 조치) — {label}: {HangPartnerName}",
                  "실행기가 차례로: 원복 지점(다시 켤 경로 · 인자) 기록 → 멈춘 프로그램은 건드리지 않고 기다리게 한 상대만 끝냄 → 멈췄던 창이 다시 응답하는지 확인.");
        if (!await AutoWait(AutoStepMs)) return (false, null);
        RoundSet(action: $"Lv1 · {HangPartnerName} 끝내기(원복 지점 먼저)");
        await AutoPress(btnTraceFix);
        // 실행기에 거는 한계(--only-roots): 시연이 켠 상대만. 지금 다시 확인한다 — 원복으로 다시 켜진 것은 PID 가 바뀐다.
        int partnerPid = await Task.Run(HangFindPartner);
        if (partnerPid <= 0) return (false, "시연이 켠 상대 프로그램을 찾지 못해 조치를 실행하지 않았어요.");
        _loopBrowserPid = partnerPid;
        JsonNode? result = await LoopRunExecutor(tools, checkId, automation, force: false);
        if (result is null) return (false, "실행기가 결과를 남기지 않았어요 — [조치 기록 폴더]를 확인해 주세요.");
        string outcome = Str(result["outcome"]), verification = Str(result["verification"]), engineResult = Str(result["engine_result"]);
        var stopped = Texts(result["stopped"]);
        var details = Texts(result["verify_details"]);
        LoopNote($"executor outcome={outcome} verification={verification} engine_result={engineResult} stopped=[{string.Join(" | ", stopped)}] details=[{string.Join(" | ", details)}] dir={_loopExecDir}");
        if (outcome != "executed") return (false, "실행기가 실행하지 않았어요 — " + Str(result["reason"]));
        AddAutoLog("조치: 원복 지점 기록 → " + (stopped.Count > 0 ? stopped[0] : HangPartnerName + " 끝냄"));

        // ⑤ 해결 확인: 실행기가 확인한 것을 그대로 보인다
        string measured = details.Count > 0 ? string.Join("  →  ", details) : Str(result["reason"]);
        if (engineResult == "solved")
        {
            LoopStage(5, "⑤ 해결 확인 — 멈췄던 창이 다시 응답해요",
                      "실행기가 상대를 끝낸 뒤 멈췄던 창을 다시 확인했어요" + (measured.Length > 0 ? " (" + measured.TrimEnd('.', ' ') + ")" : "") + ". 다시 응답하므로 엔진에 '증상이 사라졌어요'로 알려요.");
            AddAutoLog("확인: 멈췄던 창이 다시 응답");
            RoundSet(verified: "멈췄던 창이 다시 응답(실행기가 확인)");
            if (!await AutoWait(AutoStepMs + 1500)) return (false, null);
            await AutoPress(btnSolved);
            if (!_autoPlay) return (false, null);
            await Report("solved");
            AddAutoLog("'증상이 사라졌어요' → 원인 확인");
            LoopShot($"r{_loopRound}-5b-confirmed");
        }
        else if (engineResult == "not_solved")
        {
            LoopStage(5, "⑤ 확인 — 상대를 끝내도 그대로 멈춰 있어 실행기가 스스로 되돌렸어요", measured);
            if (!await AutoWait(AutoStepMs)) return (false, null);
            await Report("not_solved");
            return (false, "상대를 끝내도 창이 그대로 멈춰 있었어요 — 그 프로그램이 원인이 아니라고 보고 실행기가 다시 켰어요.");
        }
        else
        {
            return (false, "실행기가 효과를 확인하지 못했어요 — " + measured);
        }
        if (!await AutoWait(AutoStepMs)) return (false, null);
        if (_loopMaxRounds > 0 && _loopRound >= _loopMaxRounds) return (true, null);   // 마지막 바퀴는 되돌리지 않고 끝낸다

        // ⑥ 원복: 실행기의 원복 지점대로 상대를 다시 켠다. 멈췄던 프로그램을 닫았다 다시 열면 같은 문제가 다시 생긴다
        LoopStage(6, $"⑥ 원복 — 실행 전에 적어 둔 원복 지점대로 {HangPartnerName} 을(를) 다시 켭니다",
                  "제품의 [되돌리기]와 같은 일이에요. 같은 경로 · 같은 인자로 켜요. 그리고 멈췄던 프로그램을 닫았다 다시 열어 같은 일을 시키면 또 멈춰요 → 다음 바퀴.");
        if (!await AutoWait(AutoStepMs)) return (false, null);
        string dir = _loopExecDir!;
        var (exit, _, err) = await Task.Run(() => RunTool(tools.CeExec, new[] { "restore", "--out", dir }, 60));
        if (exit != 0) { LoopNote($"restore exit={exit} {err}".TrimEnd()); return (false, "되돌리지 못했어요(종료 코드 " + exit + ") — [조치 기록 폴더]의 actions.log.jsonl 을 확인해 주세요."); }
        int restored = 0;
        for (int i = 0; i < 20 && restored == 0; i++)
        {
            await Task.Delay(500);
            restored = await Task.Run(HangFindPartner);
        }
        LoopNote($"restore exit={exit} partner_pid={restored}");
        if (restored == 0) return (false, "되돌렸지만 다시 켜진 상대 프로그램을 찾지 못했어요.");
        _loopBrowserPid = restored;
        AddAutoLog($"원복: {HangPartnerName} 다시 켬 (pid {restored})");
        await Task.Run(HangCloseVictim);
        await Task.Delay(2500);                // 다시 켜진 상대가 창을 만들 시간
        if (HangLaunchVictim() is { } launchWhy) return (false, launchWhy);
        if (!await AutoWait(1500)) return (false, null);
        return (true, null);
    }
}
