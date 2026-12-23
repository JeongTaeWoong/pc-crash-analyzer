using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using CrashAnalyzer.UI.Models;
using CrashAnalyzer.UI.Services;

namespace CrashAnalyzer.UI;

/// <summary>반복 시연의 한 바퀴 — [바퀴 기록] 창의 한 줄.</summary>
public sealed class LoopRoundRow
{
    public int No { get; init; }
    public string Started { get; init; } = "";
    public string Detected { get; set; } = "";
    public string Top { get; set; } = "";
    public string Action { get; set; } = "";
    public string Verified { get; set; } = "";
    public string Result { get; set; } = "";
    public string Took { get; set; } = "";
}

// 스테이션(사람 없이 도는 반복 시연) (2026-12-06 밤, 정태웅:
//   "1. 발표 장소가 컴퓨터실임. 여분 컴퓨터들에서 따로 시연을 병렬로 보여줄 것.
//    2. 퍼포먼스 느낌으로 발표 중에 각 케이스별 탐지 및 조치를 테스트컴에서 확인가능하다고 발표할 예정.
//    3. 발표내용에서는 언급만 하고 시연은 따로 안넣을 생각. 발표 막바지에 테스트컴에 찾아가서 보여주는 형식으로 진행할 생각중.")
//
// 테스트컴 한 대가 케이스 하나를 발표 내내 되풀이한다. 그래서 반복 시연에 세 가지를 더한다:
//   * 막힌 바퀴에서 서지 않는다: 까닭을 그 바퀴의 기록에 적고, 이 시연이 켠 것만 닫은 뒤 새 바퀴를 시작한다. 실행기가 거절한 것을 돌아서 하지 않는다
//     (묻는 창이 필요한 일 — 강제 종료 — 은 하지 않고 '막힘'으로 적는다). 세 바퀴 연속으로 막히면 멈추고 그 까닭을 띠에 남긴다.
//   * 지난 바퀴들이 화면에 남는다: 띠의 "N바퀴(해결 a/b)"와 [바퀴 기록] 창(바퀴마다 탐지 · 1순위 · 조치 · 확인 · 결과 · 걸린 시간).
//     찾아와서 보는 사람은 지금 화면만이 아니라 그동안 무슨 일이 있었는지를 본다. 같은 내용이 기록 파일의 ROUND 줄로도 남는다.
//   * 도는 동안 화면이 꺼지거나 절전으로 들어가지 않게 Windows 에 요청한다(설정을 바꾸지 않는다 — 앱이 끝나면 풀린다).
// 조치 수준은 여전히 시작할 때 사람이 고른다(시작 확인 창 · 또는 --demo-loop 인자). 그 뒤로는 묻는 창을 띄우지 않는다.
public partial class MainWindow
{
    private bool _loopStation;                 // 사람 없이 돈다(막힌 바퀴는 적고 새 바퀴로)
    private int _stationFailStreak;            // 연속으로 막힌 바퀴
    private string _stationCase = "";          // 띠 · 기록 창에 적을 케이스 이름
    private string _stationId = "";            // 기록 파일 이름에 쓸 것(chrome · godot · hang …)
    private DateTime _stationStartedAt;
    private bool _stationAutoLog;              // 기록 파일을 우리가 정했다 — 끝나면 비운다
    private bool? _dialogsBeforeStation;
    private readonly ObservableCollection<LoopRoundRow> _rounds = new();
    private LoopRoundRow? _roundNow;           // 이번 바퀴(끝나면 목록에 들어간다)
    private DateTime _roundStartedAt;
    private int _roundsDone, _roundsSolved;
    private Window? _roundsWindow;
    private TextBlock? _roundsSummary;

    private const int StationMaxFailStreak = 3;

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint esFlags);

    /// <summary>
    /// 도는 동안 절전 · 화면 꺼짐을 미뤄 달라고 요청한다: ES_CONTINUOUS(0x80000000) | ES_SYSTEM_REQUIRED(0x1) | ES_DISPLAY_REQUIRED(0x2).
    /// 전원 설정을 바꾸는 것이 아니라 이 스레드가 살아 있는 동안의 요청이다(끄면 ES_CONTINUOUS 만 — 앱이 끝나도 풀린다).
    /// 기관 정책으로 걸린 화면 잠금까지 막는지는 확인하지 못했다(컴퓨터실 PC 에서 볼 것).
    /// </summary>
    private void KeepAwake(bool on)
    {
        try { SetThreadExecutionState(on ? 0x80000003u : 0x80000000u); } catch (Exception) { }
    }

    private string StationTally() => _roundsDone == 0 ? "끝난 바퀴 없음" : $"{_roundsDone}바퀴 중 해결 {_roundsSolved}" + (_roundsDone > _roundsSolved ? $" · 막힘 {_roundsDone - _roundsSolved}" : "");

    /// <summary>반복 시연을 시작할 때(시작 확인 뒤): 바퀴 기록을 비우고, 스테이션이면 묻는 창을 끄고 절전을 미룬다.</summary>
    private void StationBegin(string id, string caseName)
    {
        _stationId = id;
        _stationCase = caseName;
        _stationFailStreak = 0;
        _rounds.Clear();
        _roundNow = null;
        _roundsDone = 0;
        _roundsSolved = 0;
        _stationStartedAt = DateTime.Now;
        btnAutoRounds.Visibility = Visibility.Visible;
        if (_loopStation)
        {
            _dialogsBeforeStation ??= SuppressDialogs;
            SuppressDialogs = true;     // 사람 없이 돈다 — 확인 창 앞에 서 있지 않는다. 물어야 하는 일은 하지 않고 그 바퀴를 '막힘'으로 적는다
            KeepAwake(true);
            if (_loopLogPath is null)
            {
                try
                {
                    string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PcCrashAnalyzer", "demo");
                    Directory.CreateDirectory(dir);
                    _loopLogPath = Path.Combine(dir, $"station-{id}-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
                    _stationAutoLog = true;
                    File.WriteAllText(_loopLogPath, $"station {id} started {DateTime.Now:yyyy-MM-dd HH:mm:ss}{Environment.NewLine}", new UTF8Encoding(false));
                }
                catch (Exception) { _loopLogPath = null; }
            }
        }
        LoopNote($"case=\"{caseName}\" station={_loopStation} max_rounds={_loopMaxRounds}");
        UpdateRoundsSummary();
    }

    /// <summary>반복 시연이 끝났을 때(다 돌았든 멈췄든): 묻는 창 · 절전 요청을 처음대로.</summary>
    private void StationEnd()
    {
        LoopNote($"SUMMARY rounds={_roundsDone} solved={_roundsSolved} blocked={_roundsDone - _roundsSolved} minutes={(DateTime.Now - _stationStartedAt).TotalMinutes:0.0} ai_usd={_stationAiUsd:0.0000}");
        if (_dialogsBeforeStation is { } before) { SuppressDialogs = before; _dialogsBeforeStation = null; }
        KeepAwake(false);
        UpdateRoundsSummary();
    }

    /// <summary>끝난 뒤(결과 줄까지 적은 뒤): 우리가 정한 기록 파일이면 비워 다음 시연이 새 파일을 쓰게 한다.</summary>
    private void StationForgetLog()
    {
        if (_stationAutoLog) { _loopLogPath = null; _stationAutoLog = false; }
    }

    private void RoundBegin(string detected)
    {
        _roundStartedAt = DateTime.Now;
        _roundNow = new LoopRoundRow { No = _loopRound, Started = _roundStartedAt.ToString("HH:mm:ss"), Detected = detected };
        TraceStart();   // 추적 화면: 새 바퀴 (MainWindow.Trace.cs)
        UpdateRoundsSummary();
    }

    // ─── Godot 의 꺼짐을 수집기가 스스로 알 수 없을 때 (2026-12-06 밤) ───
    // Windows 가 그 꺼짐을 오류 기록(Application Error 1000)에 남기지 않는 PC · 실행 경로가 있다(이 PC 에서는 Git Bash 에서 띄운 경우).
    // 그러면 관리자 권한이 없는 수집기는 알 길이 없다. 반복 시연은 꺼진 뒤 이만큼 기다려도 수집기가 기록을 시작하지 않으면,
    // 사용자가 단축키로 '꺼졌어요'를 표시하는 것과 같은 표시를 대신 보내고, 바퀴 기록의 '탐지'에 그렇게 적는다.
    private const int GodotMarkAfterSec = 15;
    private DateTime _collectorMarkAt;       // 수집기가 마지막으로 기록을 시작한 때([mark] 줄)
    private DateTime _godotLaunchedAt;       // 이번 바퀴의 Godot 를 띄운 때

    private void StationSeeCollectorLine(string line)
    {
        if (line.StartsWith("[mark]", StringComparison.Ordinal)) _collectorMarkAt = DateTime.Now;
    }

    /// <summary>이번 바퀴의 꺼짐을 수집기가 이미 기록하기 시작했는가.</summary>
    private bool CollectorSawThisCrash() => _collectorMarkAt >= _godotLaunchedAt && _godotLaunchedAt != default;

    /// <summary>반복 시연이 '꺼졌어요' 표시를 대신 보낸다. 보냈으면 true.</summary>
    private bool GodotMarkInstead()
    {
        bool ok = _collector?.Mark("app_crash " + DemoFaults.DemoAppExe) == true;
        LoopNote($"round {_loopRound} no crash event from Windows within {GodotMarkAfterSec}s -> mark app_crash sent={ok}");
        if (!ok) return false;
        if (_roundNow is { } r) r.Detected = "'꺼졌어요' 표시(Windows 가 꺼짐을 기록하지 않아 반복 시연이 대신 보냄)";
        AddAutoLog("Windows 가 이 꺼짐을 기록하지 않음 → '꺼졌어요' 표시를 대신 보냄");
        return true;
    }

    private (int X, int Y, int W, int H)? _godotPlace;   // 편집기 방식의 Godot 창이 뜰 자리(화면이 좁으면 null)

    private void RoundSet(string? top = null, string? action = null, string? verified = null)
    {
        if (_roundNow is not { } r) return;
        if (top != null) r.Top = top;
        if (action != null) r.Action = action;
        if (verified != null) r.Verified = verified;
    }

    private void RoundEnd(bool solved, string result)
    {
        if (_roundNow is not { } r) return;
        _roundNow = null;
        r.Result = solved ? result : "막힘 — " + result;
        if (solved) TraceSolved(); else TraceFail(result);
        r.Took = $"{(DateTime.Now - _roundStartedAt).TotalSeconds:0}초";
        _roundsDone++;
        if (solved) _roundsSolved++;
        _rounds.Insert(0, r);                                   // 최근 바퀴가 위
        while (_rounds.Count > 300) _rounds.RemoveAt(_rounds.Count - 1);
        LoopNote($"ROUND {r.No} {(solved ? "solved" : "blocked")} top=\"{r.Top}\" action=\"{r.Action}\" verified=\"{r.Verified}\" took={r.Took} result=\"{result}\" tally={_roundsSolved}/{_roundsDone}");
        UpdateRoundsSummary();
    }

    private void UpdateRoundsSummary()
    {
        if (_roundsSummary is null) return;
        string running = LoopHeadActive ? $" · 지금 {_loopRound}바퀴째 진행 중" : " · 지금은 돌고 있지 않아요";
        _roundsSummary.Text = $"{_stationCase} — {_stationStartedAt:HH:mm} 에 시작({(DateTime.Now - _stationStartedAt).TotalMinutes:0}분 지남) · {StationTally()}{running}" +
                              (_loopLogPath != null ? "\n기록 파일: " + _loopLogPath : "");
    }

    /// <summary>띠의 [바퀴 기록]: 지난 바퀴마다 무엇을 탐지했고 · 무엇을 1순위로 봤고 · 무엇을 했고 · 어떻게 확인했는지.</summary>
    private void OnAutoRounds(object sender, RoutedEventArgs e)
    {
        if (_roundsWindow is not null) { _roundsWindow.Activate(); UpdateRoundsSummary(); return; }
        var list = new ListView { ItemsSource = _rounds, Margin = new Thickness(12, 0, 12, 12), FontSize = 13 };
        var view = new GridView();
        void Col(string head, string path, double width) =>
            view.Columns.Add(new GridViewColumn { Header = head, DisplayMemberBinding = new Binding(path), Width = width });
        Col("바퀴", nameof(LoopRoundRow.No), 46);
        Col("시작", nameof(LoopRoundRow.Started), 72);
        Col("탐지", nameof(LoopRoundRow.Detected), 170);
        Col("진단 1순위", nameof(LoopRoundRow.Top), 230);
        Col("조치", nameof(LoopRoundRow.Action), 230);
        Col("확인", nameof(LoopRoundRow.Verified), 250);
        Col("결과", nameof(LoopRoundRow.Result), 210);
        Col("걸린 시간", nameof(LoopRoundRow.Took), 70);
        list.View = view;
        _roundsSummary = new TextBlock { Margin = new Thickness(14, 12, 14, 8), FontSize = 14, FontWeight = FontWeights.SemiBold };
        var dock = new DockPanel();
        DockPanel.SetDock(_roundsSummary, Dock.Top);
        dock.Children.Add(_roundsSummary);
        dock.Children.Add(list);
        _roundsWindow = new Window
        {
            Title = "바퀴 기록 — 지난 바퀴마다 탐지 · 진단 · 조치 · 확인", Owner = this, Width = 1320, Height = 440, Content = dock,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        _roundsWindow.Closed += (_, _) => { _roundsWindow = null; _roundsSummary = null; };
        UpdateRoundsSummary();
        _roundsWindow.Show();
    }

    /// <summary>
    /// 바퀴를 되풀이한다(브라우저 · 멈춤 케이스가 같이 쓴다). round = 한 바퀴(끝까지 갔으면 true, 막혔으면 까닭, 사용자가 멈췄으면 까닭 없이 false),
    /// recover = 막힌 뒤 새 바퀴를 위해 이 시연이 켠 것을 닫고 다시 켠다(못 하면 까닭). 끝난 까닭과 종료 코드를 돌려준다.
    /// </summary>
    private async Task<(string End, int Code)> LoopRounds(string detected, string roundsDoneText, Func<Task<(bool Ok, string? Message)>> round, Func<Task<string?>> recover)
    {
        string end = "반복 시연을 멈췄어요.";
        int code = 1;
        while (_autoPlay)
        {
            RoundBegin(detected);
            var (ok, message) = await round();
            if (ok)
            {
                RoundEnd(true, "증상 사라짐");   // 2026-12-09 점검 4.3: 이 바퀴들의 조치는 원인 프로그램을 끝내는 것 — "해결"(고침)이라 적지 않는다
                _stationFailStreak = 0;
            }
            else
            {
                // 사용자가 멈췄거나(까닭 없음), 리허설이거나, 스테이션이 아니면 여기서 끝낸다
                if (message is null || _loopStop || _loopPlanOnly || !_loopStation) { end = message ?? end; break; }
                RoundEnd(false, message);
                _stationFailStreak++;
                LoopShot($"r{_loopRound}-blocked");
                if (_stationFailStreak >= StationMaxFailStreak)
                {
                    end = $"{StationMaxFailStreak}바퀴 연속으로 막혀 멈췄어요({StationTally()}) — 마지막 까닭: {message}";
                    break;
                }
            }
            if (_loopMaxRounds > 0 && _loopRound >= _loopMaxRounds)
            {
                bool all = _roundsSolved == _roundsDone;
                end = all ? $"반복 시연 끝 — {_loopRound}바퀴를 돌았어요. {roundsDoneText}" : $"반복 시연 끝 — {StationTally()}.";
                code = all ? 0 : 1;
                break;
            }
            if (!ok)
            {
                // 새 바퀴: 이 시연이 켠 것만 닫고 처음부터 다시 — 막힌 까닭은 띠에 그대로 둔다
                bdAutoPlay.Background = Ui.Hex("#8A5300");
                bool go = await LoopCountdown(12, $"이번 바퀴는 막혔어요({_stationFailStreak}번째) — 시연이 켠 것을 닫고 새 바퀴를 준비해요", message!);
                bdAutoPlay.Background = (System.Windows.Media.Brush)FindResource("Accent");
                if (!go) break;
                string? err = await recover();
                while (err != null && _autoPlay)
                {
                    LoopNote("recover failed: " + err);
                    if (++_stationFailStreak >= StationMaxFailStreak) break;
                    if (!await LoopCountdown(15, "다시 켜지 못했어요 — 한 번 더 해 봐요", err)) break;
                    err = await recover();
                }
                if (err != null) { end = $"새 바퀴를 시작하지 못해 멈췄어요({StationTally()}) — {err}"; break; }
                if (!_autoPlay) break;
            }
            _loopRound++;
        }
        if (_loopStop && code != 0) { end = $"반복 시연을 멈췄어요 ({StationTally()})."; code = 0; }
        return (end, code);
    }

    // ═══════════════════════ Godot 반복의 무인 진행 ═══════════════════════

    /// <summary>
    /// Godot 반복이 막혔을 때(StopGodotAuto): 스테이션이면 멈추지 않고 그 바퀴를 '막힘'으로 적은 뒤, 표시를 처음 상태로 돌리고 새 바퀴를 시작한다.
    /// 이어 가기로 했으면 true(부른 쪽은 끝내는 일을 하지 않는다).
    /// </summary>
    private bool StationRetryGodot(string message, bool good)
    {
        if (!_loopStation || !_godotRepeat || _loopStop || good || _godotRepeatFault is not { } fault) return false;
        message = message.Replace(" [최근 기록 열기]로 열고 직접 진행해 주세요.", "");   // 사람이 없는 자리다 — 까닭만 남긴다
        if (_loopMaxRounds > 0 && _loopRound >= _loopMaxRounds) { RoundEnd(false, message); return false; }
        RoundEnd(false, message);
        LoopShot($"r{_loopRound}-blocked");
        if (++_stationFailStreak >= StationMaxFailStreak) return false;
        string cleaned = GodotLoopCleanup();
        _autoPlay = false;
        btnAutoPlay.Content = "▶ 자동 진행 (시연용)";
        chkAutoDiagnose.IsChecked = true;
        SetAutoBanner(true);
        bdAutoPlay.Background = Ui.Hex("#8A5300");
        txtAutoHead.Text = LoopHead();
        txtAutoStep.Text = $"이번 바퀴는 막혔어요({_stationFailStreak}번째) — 12초 뒤 새 바퀴를 시작해요";
        txtAutoWhy.Text = message + cleaned;
        pnlAutoCtl.Visibility = Visibility.Visible;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
        timer.Tick += (_, _) =>
        {
            if (_demoRunning && !_loopStop) return;      // 앞 바퀴의 정리가 아직 끝나지 않았다 — 다음 틱에
            timer.Stop();
            if (!_godotRepeat) return;
            if (_loopStop) { StopGodotAuto("반복 시연을 멈췄어요."); return; }
            bdAutoPlay.Background = (System.Windows.Media.Brush)FindResource("Accent");
            _loopRound++;
            RunDemoFault(fault);
        };
        timer.Start();
        return true;
    }

    // ═══════════════════════ 시작 — 이름으로 ═══════════════════════

    /// <summary>케이스 이름(chrome · msedge · whale · brave · godot · godot-editor · hang)으로 반복 시연을 시작한다. 시작하지 못하면 까닭.</summary>
    private string? StartLoopByName(string what)
    {
        if (what.StartsWith("godot", StringComparison.OrdinalIgnoreCase))
        {
            string? root = _repoRoot is null ? null : DemoFaults.GodotRoot(_repoRoot);
            if (root is null) return "demo-godot 폴더가 없음";
            DemoFaults.DemoRoot = root;
            if (DemoFaults.InstalledVersion(root) != DemoFaults.BuggyVersion) DemoFaults.SetInstalledVersion(root, DemoFaults.BuggyVersion);
            StartGodotLoop(DemoFaults.InstalledFault(root, what.EndsWith("headless", StringComparison.OrdinalIgnoreCase) ? "headless" : "editor"));
            return null;
        }
        if (what.Equals("hang", StringComparison.OrdinalIgnoreCase) || what.Equals("freeze", StringComparison.OrdinalIgnoreCase))
        {
            StartHangLoop();
            return null;
        }
        if (what.Equals("after-reboot", StringComparison.OrdinalIgnoreCase))   // 2026-12-09: 전원 차단 · 블루스크린 뒤
        {
            StartAfterReboot();
            return null;
        }
        if (DemoApps.Find(what) is { } app)   // 2026-12-09: blender · npp · python — 실제 프로그램의 알려진 버그
        {
            if (DemoApps.AppRoot(app) is null) return $"demo-apps\\{app.Id} 폴더(버그 판 · 고친 판)가 없음";
            StartAppLoop(app);
            return null;
        }
        // 2026-12-09: chrome-web = 실제 공개 웹 페이지(가) · chrome-crash = 브라우저 자체의 고장 경로(나). 접미사 없이는 우리가 만든 페이지
        string mode = what.EndsWith("-web", StringComparison.OrdinalIgnoreCase) ? "web" : what.EndsWith("-crash", StringComparison.OrdinalIgnoreCase) ? "crash" : "";
        string id = mode.Length > 0 ? what[..what.LastIndexOf('-')] : what;
        var b = RealPrograms.Find(id);
        if (b is null) return $"브라우저 '{id}' 가 이 PC 에 없음 (있는 것: {string.Join(", ", RealPrograms.Browsers().Select(x => x.Id))})";
        StartBrowserLoop(b, mode);
        return null;
    }

    /// <summary>
    /// --station &lt;케이스&gt;: 테스트컴에서 케이스 하나를 사람 없이 계속 돌린다. 시작 확인 창(= 조치 수준 Lv1 을 고르는 자리)은 한 번 뜬다.
    /// 멈출 때까지 돌고, 멈춰도 앱은 닫지 않는다(바퀴 기록을 볼 수 있게). rounds 를 주면 그만큼만 돈다.
    /// </summary>
    public void StartStationFromCli(string what, int rounds, string? logPath, bool stepMode)
    {
        _loopStation = true;
        _loopPlanOnly = false;
        _loopMaxRounds = Math.Max(0, rounds);
        _loopExitWhenDone = false;
        _loopShotDir = null;
        _loopLogPath = logPath;
        _stationAutoLog = false;
        if (logPath != null) { try { File.WriteAllText(logPath, $"station {what} started {DateTime.Now:yyyy-MM-dd HH:mm:ss}{Environment.NewLine}", new UTF8Encoding(false)); } catch (Exception) { } }
        if (stepMode) { _autoStepMode = true; chkAutoStepMode.IsChecked = true; }
        if (StartLoopByName(what) is { } why)
            MessageBox.Show(this, "스테이션을 시작하지 못했어요 — " + why + "\n\n[시연: 문제 일으키기] 메뉴의 '반복: …' 에서 이 PC 에 있는 것으로 시작할 수 있어요.",
                            "스테이션", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>메뉴에서 시작하는 반복 시연: 사람 없이 도는 방식(막힌 바퀴는 적고 새 바퀴로) · 멈출 때까지.</summary>
    private void PrepareMenuLoop()
    {
        _loopStation = true;
        _loopPlanOnly = false;
        _loopMaxRounds = 0;
        _loopExitWhenDone = false;
        _loopShotDir = null;
        if (!_stationAutoLog) _loopLogPath = null;
    }
}
