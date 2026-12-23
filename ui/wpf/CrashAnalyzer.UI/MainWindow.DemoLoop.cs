using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CrashAnalyzer.UI.Models;
using CrashAnalyzer.UI.Services;
using CrashAnalyzer.UI.Services.Executor;

namespace CrashAnalyzer.UI;

// 반복 시연 · 일시정지 (2026-12-06, 정태웅:
//   "1. 상용프로그램으로 가능해야함. 2. 크롬 및 기타 프로그램도 고려. 3. 원복 기능을 이용해서, 발표 중 시연용 컴퓨터에서
//    문제발생->탐지->조치->해결이 반복되는 시연을 제공. 4. 시연중간에 멈춰서 사람들이 확인할 수 있어야 함.")
//
// 한 바퀴 = ① 문제 발생 → ② 탐지(표시) → ③ 진단 → ④ 조치 → ⑤ 해결 확인 → ⑥ 원복. 원복하면 문제가 다시 생기므로 다음 바퀴로 이어진다.
//   * 브라우저(Chrome · Edge · Whale · Brave — 이 PC 에 설치된 것 그대로): 탭 하나가 CPU 를 계속 쓴다 → 단축키와 같은 표시 → 엔진의 진단 →
//     실행기(ce-exec)가 Lv1 로 그 브라우저를 끝낸다(원복 지점 먼저 · 정상 종료 먼저 · 끝낸 뒤 PC 부하를 다시 잼) → 원복 지점대로 다시 켠다.
//   * Godot: 4.3 이 꺼진다 → 수집기가 스스로 감지 → 진단 → 업데이트(시연용: '설치된 버전' 표시만 바꿈) → 다시 실행해 확인 → 되돌리기(4.3) → 다시.
// 화면은 판단하지 않는다: 무엇이 원인인지 · 무엇을 할지는 엔진이, 해도 되는지 · 나아졌는지는 실행기가 정한다. 엔진의 다음 점검이 이 시연이 켠
// 프로그램을 끝내는 것이 아니면 자동으로 실행하지 않고 멈춘다(그 사실을 띠에 적는다).
// 조치 수준은 시연을 시작할 때 발표자가 고른다(시작 확인 창 = Lv1 을 고른 것). 그 수준을 넘는 조치는 실행기가 하지 않는다.
// 일시정지([⏸ 일시정지] · F8) · 한 단계([⏭ 한 단계] · F9) · 단계마다 멈춤은 모든 자동 진행(시나리오 · Godot · 반복 시연)에 같이 듣는다.
public partial class MainWindow
{
    // ═══════════════════════ 일시정지 · 한 단계씩 ═══════════════════════

    private bool _autoPaused;          // 지금 멈춰 있다
    private bool _autoStepMode;        // 단계마다 멈춤
    private bool _autoOneStep;         // [한 단계]: 다음 단계를 보여 준 뒤 다시 멈춘다
    private bool _autoBannerFresh;     // 띠가 새 단계로 바뀌었다(그 단계의 기다림이 끝나면 멈출 자리)
    private string? _headBeforePause;
    /// <summary>단계마다 멈춤에서 머무는 시간(--step-hold). 0 이면 사람이 넘길 때까지 기다린다.</summary>
    public int AutoStepHoldMs { get; set; }
    /// <summary>리허설(--demo-area WxH): 이 크기의 화면인 것처럼 창을 놓는다 — 발표 컴퓨터의 화면 크기로 미리 보기. 없으면 실제 작업 영역.</summary>
    public Rect? DemoArea { get; set; }
    private bool _autoPauseByStep;     // 지금의 멈춤은 '단계마다 멈춤'이 건 것이다(사람이 F8 로 건 멈춤은 스스로 풀지 않는다)
    private bool _demoKeysHooked;

    private void OnAutoPause(object sender, RoutedEventArgs e) => SetAutoPaused(!_autoPaused);

    private void OnAutoStepOnce(object sender, RoutedEventArgs e)
    {
        _autoOneStep = true;
        SetAutoPaused(false);
    }

    private void OnAutoStepMode(object sender, RoutedEventArgs e) => _autoStepMode = chkAutoStepMode.IsChecked == true;

    /// <summary>띠의 [■ 멈추기]: 지금 단계가 끝나면 멈춘다. 반복 시연이면 우리가 켠 프로그램을 닫고 끝낸다.</summary>
    private void OnAutoStop(object sender, RoutedEventArgs e)
    {
        _loopStop = true;
        if (_autoPlay)
        {
            _autoPlay = false;
            btnAutoPlay.Content = "▶ 자동 진행 (시연용)";
            txtAutoHead.Text = "■ 멈추는 중…";
        }
        SetAutoPaused(false);
        SetStatus("자동 진행을 멈춰요");
    }

    private void OnAutoRecord(object sender, RoutedEventArgs e)
    {
        if (_loopExecDir != null && Directory.Exists(_loopExecDir))
            Process.Start(new ProcessStartInfo("explorer.exe", _loopExecDir) { UseShellExecute = true });
    }

    private void SetAutoPaused(bool paused, string? why = null)
    {
        if (paused == _autoPaused) return;
        _autoPaused = paused;
        _autoPauseByStep = paused && why == "단계마다 멈춤";
        btnAutoPause.Content = paused ? "▶ 계속 (F8)" : "⏸ 일시정지 (F8)";
        if (paused)
        {
            _headBeforePause = FlatText(txtAutoHead);
            // 어느 단계에서 멈췄는지는 남긴다(보는 사람이 살펴보는 때가 바로 이때다)
            string where = _headBeforePause.StartsWith("▶ ") ? _headBeforePause[2..] : _headBeforePause;
            if (where.StartsWith("반복 시연 · ")) where = where["반복 시연 · ".Length..];   // 멈춘 띠는 짧게: 몇 바퀴 · 어느 단계
            txtAutoHead.Text = "⏸ 일시정지" + (why is null ? "" : "(" + why + ")") + " · " + where;
            bdAutoPlay.Background = Ui.Hex("#8A5300");
            SetStatus("자동 진행을 잠시 멈췄어요 — 화면의 탭 · 근거 · 기록 폴더를 살펴볼 수 있어요. F8 계속 · F9 한 단계");
        }
        else
        {
            if (_headBeforePause != null && txtAutoHead.Text.StartsWith("⏸")) txtAutoHead.Text = _headBeforePause;
            bdAutoPlay.Background = (Brush)FindResource("Accent");
        }
    }

    /// <summary>멈춰 있는 동안 기다린다. 그사이에 자동 진행이 끝났으면 false.</summary>
    private async Task<bool> AutoHoldIfPaused()
    {
        int held = 0;
        while (_autoPaused && _autoPlay)
        {
            await Task.Delay(100);
            held += 100;
            if (!_autoPauseByStep || AutoStepHoldMs <= 0) continue;
            // 머무는 시간이 있는 '단계마다 멈춤'(--step-hold): 멈춘 화면을 한 장 남기고, 시간이 지나면 스스로 넘어간다
            if (held == 500 && _loopShotDir != null) LoopShot($"pause-r{_loopRound}-{_loopStage}");
            if (held >= AutoStepHoldMs)
            {
                LoopNote($"step pause held {held} ms at: {FlatText(txtAutoStep)}");
                SetAutoPaused(false);
            }
        }
        return _autoPlay;
    }

    /// <summary>띠의 글을 되읽을 때: 두 줄로 감기는 글은 한글 단어 줄바꿈(KoreanWordWrap)이 빈칸을 줄바꿈으로 바꿔 둔다 — 펴서 읽는다.</summary>
    private static string FlatText(System.Windows.Controls.TextBlock tb) => (tb.Text ?? "").Replace("\r\n", " ").Replace('\n', ' ');

    /// <summary>띠가 좁으면(창이 좁은 발표 컴퓨터) '방금 한 일' 칸을 접어 단계 이름 · 까닭에 자리를 준다 (2026-12-06 밤).</summary>
    private void OnAutoBandSize(object sender, SizeChangedEventArgs e)
    {
        bool narrow = e.NewSize.Width < 900;
        if (narrow == (bdAutoLog.Visibility != Visibility.Visible)) return;
        bdAutoLog.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        colAutoLog.Width = narrow ? new GridLength(0) : new GridLength(9, GridUnitType.Star);
    }

    /// <summary>F8 = 일시정지/계속, F9 = 한 단계. 자동 진행 띠가 보일 때만.</summary>
    private void HookDemoKeys()
    {
        if (_demoKeysHooked) return;
        _demoKeysHooked = true;
        PreviewKeyDown += (_, e) =>
        {
            if (bdAutoPlay.Visibility != Visibility.Visible || pnlAutoCtl.Visibility != Visibility.Visible) return;
            if (e.Key == Key.F8) { SetAutoPaused(!_autoPaused); e.Handled = true; }
            else if (e.Key == Key.F9) { _autoOneStep = true; SetAutoPaused(false); e.Handled = true; }
        };
    }

    // ═══════════════════════ 지금 PC 상태 (띠의 오른쪽 위) ═══════════════════════

    private readonly PcLoad _pcLoad = new();
    private DispatcherTimer? _loadTimer;
    private (double Cpu, double Mem)? _lastLoad;
    private double? _lastGpu;          // PC 전체 GPU(3D) % — 2026-12-09, 실제 웹 페이지(WebGL)의 느려짐
    private int _loadTicks;
    private string _browserMode = "";  // "" = 우리가 만든 페이지 · "web" = 실제 공개 페이지(가) · "crash" = 브라우저 자체의 고장 경로(나)

    private void StartLoadMeter()
    {
        if (_loadTimer != null) return;
        _pcLoad.Sample();
        _loadTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _loadTimer.Tick += (_, _) =>
        {
            if (_pcLoad.Sample() is not { } s) return;
            _lastLoad = (s.CpuPct, s.MemoryPct);
            if (_loadTicks++ % 3 == 0) _ = Task.Run(PcLoad.GpuPct).ContinueWith(t => _lastGpu = t.Result);
            txtAutoLoad.Text = $"PC 전체 CPU {s.CpuPct:0}% · 메모리 {s.MemoryPct:0}%" + (_lastGpu is { } g ? $" · GPU {g:0}%" : "");
            txtAutoLoad.Foreground = s.CpuPct >= 50 || s.MemoryPct >= 85 || _lastGpu >= 50 ? Ui.Hex("#FFD27A") : Brushes.White;
        };
        _loadTimer.Start();
    }

    private void StopLoadMeter()
    {
        _loadTimer?.Stop();
        _loadTimer = null;
        txtAutoLoad.Text = "";
    }

    // ═══════════════════════ 반복 시연 — 공통 ═══════════════════════

    private bool _loopActive;          // 반복 시연 중(브라우저) — 새 기록이 열려도 자동 진행을 멈추지 않는다
    private bool _loopStop;            // [■ 멈추기]를 눌렀다
    private int _loopRound;
    private int _loopStage;            // 1~6
    private string? _loopExecDir;      // 마지막 조치의 기록 폴더(원복 지점 · 조치 로그 · 결과)
    private string? _loopLogPath;      // --demo-loop: 단계마다 한 줄
    private string? _loopShotDir;      // --demo-loop: 단계마다 화면(창 내용만)
    private int _loopMaxRounds;        // 0 = 멈출 때까지
    private bool _loopExitWhenDone;    // --demo-loop: 끝나면 앱을 닫는다
    private bool _loopPlanOnly;        // --plan-only: ④에서 실행기의 계획만 받고(아무것도 끝내지 않음) 끝낸다
    private Rect? _boundsBeforeLoop;

    private static readonly string[] LoopStages = { "문제", "탐지", "진단", "조치", "해결", "원복" };

    private string LoopHead()
    {
        // 단계 줄은 줄바꿈 없는 빈칸(U+00A0)으로 잇는다 — 좁은 띠에서 감길 때 단계 줄이 통째로 다음 줄로 간다 (2026-12-06 밤)
        var sb = new StringBuilder("▶ 반복 시연 · ");
        if (_stationCase.Length > 0) sb.Append(_stationCase.Replace(' ', (char)0xA0)).Append(" · ");
        sb.Append(_loopRound).Append("바퀴");
        if (_roundsDone > 0) sb.Append("(해결").Append((char)0xA0).Append(_roundsSolved).Append('/').Append(_roundsDone).Append(')');
        sb.Append(" · ");
        for (int i = 0; i < LoopStages.Length; i++)
        {
            if (i > 0) sb.Append((char)0xA0);
            string name = "①②③④⑤⑥"[i] + LoopStages[i];
            sb.Append(i + 1 == _loopStage ? "【" + name + "】" : name);
        }
        return sb.ToString();
    }

    private bool LoopHeadActive => _loopActive || _godotRepeat;

    private void LoopStage(int stage, string step, string why)
    {
        _loopStage = stage;
        ShowAutoBanner(step, why);
        LoopNote($"round {_loopRound} stage {stage} {LoopStages[stage - 1]}: {step}");
        LoopShot($"r{_loopRound}-{stage}-{LoopStages[stage - 1]}");
    }

    private void LoopNote(string line)
    {
        if (_loopLogPath is null) return;
        try
        {
            string load = _lastLoad is { } l ? $" cpu={l.Cpu:0} mem={l.Mem:0}" : "";
            // 사용자 폴더 경로는 적지 않는다(수집기의 덤프와 같은 규칙)
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (home.Length > 3) line = line.Replace(home, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
            File.AppendAllText(_loopLogPath, $"{DateTime.Now:HH:mm:ss}{load} {line}{Environment.NewLine}", new UTF8Encoding(false));
        }
        catch (IOException) { }
    }

    private void LoopShot(string name)
    {
        if (_loopShotDir is null) return;
        // 화면이 그려진 뒤에 찍는다(창 내용만 — 사용자 화면을 캡처하지 않는다)
        Dispatcher.BeginInvoke(new Action(() =>
        {
            try { Directory.CreateDirectory(_loopShotDir); SaveWindowPng(Path.Combine(_loopShotDir, name + ".png")); } catch { }
        }), DispatcherPriority.ApplicationIdle);
    }

    private void BeginLoopBand()
    {
        HookDemoKeys();
        _autoStepNo = 0;
        _autoLogNo = 0;
        _autoLog.Clear();
        icAutoLog.ItemsSource = _autoLog;
        bdAutoPlay.Background = (Brush)FindResource("Accent");
        btnAutoClose.Visibility = Visibility.Collapsed;
        pbAutoWait.Visibility = Visibility.Visible;
        pnlAutoCtl.Visibility = Visibility.Visible;
        btnAutoRecord.Visibility = Visibility.Collapsed;
        _loopExecDir = null;
        _loopStop = false;
        _autoPaused = false;
        _autoOneStep = false;
        btnAutoPause.Content = "⏸ 일시정지 (F8)";
        SetAutoBanner(true);
        StartLoadMeter();
    }

    /// <summary>화면이 넓으면 앱을 왼쪽에 두고 브라우저가 열릴 자리(오른쪽)를 돌려준다. 좁으면 그대로 두고 null.</summary>
    private (int X, int Y, int W, int H)? ArrangeForLoop()
    {
        Rect wa = DemoArea ?? SystemParameters.WorkArea;
        if (wa.Width < 1800 || SuppressDialogs && _loopShotDir != null && Left < -1000) return null;
        _boundsBeforeLoop = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : null;
        WindowState = WindowState.Normal;
        // 앱은 화면의 60%, 다만 머리줄(탭 · 점검 방식)이 잘리지 않는 폭(1340) 아래로는 줄이지 않는다 — 브라우저에는 적어도 500 을 남긴다 (2026-12-06 밤)
        double appW = Math.Max(MinWidth, Math.Min(wa.Width - 500, Math.Max(1340, Math.Round(wa.Width * 0.60))));
        Left = wa.Left; Top = wa.Top; Width = appW; Height = wa.Height;
        // 브라우저의 창 위치 · 크기 인자는 화면 배율을 곱하기 전의 값으로 준다(배율이 다르면 조금 어긋날 수 있다 — 보기 좋게 놓는 것일 뿐이다)
        return ((int)(wa.Left + appW), (int)wa.Top, (int)(wa.Width - appW), (int)wa.Height);
    }

    private void RestoreBoundsAfterLoop()
    {
        if (_boundsBeforeLoop is { } b) { Left = b.Left; Top = b.Top; Width = b.Width; Height = b.Height; }
        _boundsBeforeLoop = null;
    }

    /// <summary>부르고 표준 출력 · 오류를 받는다(창 없이). 제한 시간을 넘기면 우리가 띄운 그 프로세스만 닫는다.</summary>
    private static (int Exit, string Out, string Err) RunTool(string exe, IEnumerable<string> args, int timeoutSec)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(exe)) ?? "",
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException(Path.GetFileName(exe) + " 를 시작하지 못함");
        var o = p.StandardOutput.ReadToEndAsync();
        var e = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(timeoutSec * 1000)) { try { p.Kill(true); } catch { } return (-1, "", "시간 초과"); }
        // 출력은 잠깐만 기다린다 — 실행기가 켠 프로그램이 출력 관을 물려받아 쥐고 있어도 화면이 멈추지 않게
        string so = o.Wait(3000) ? o.Result : "", se = e.Wait(1000) ? e.Result : "";
        return (p.ExitCode, so, se);
    }

    // ═══════════════════════ 반복 시연 — 브라우저 ═══════════════════════

    private int _loopBrowserPid;       // 우리가 켠(또는 실행기가 원복으로 다시 켠) 브라우저의 뿌리 프로세스
    private DateTime _loopSince;       // 이 시연이 브라우저를 처음 켠 때 — 끝낼 때 우리 창을 제목으로 다시 찾는 범위

    private async void StartBrowserLoop(BrowserInfo b, string mode = "")
    {
        try { await BrowserLoopAsync(b, mode); }
        catch (Exception ex) { SetStatus("반복 시연을 진행하지 못했어요: " + ex.Message); LoopNote("ERROR " + ex); }
    }

    /// <summary>--demo-loop 인자용: 창이 뜬 뒤 반복 시연을 시작하고, 끝나면(정한 바퀴 수 · 멈춤 · 오류) 기록을 남기고 앱을 닫는다.</summary>
    public void StartDemoLoopFromCli(string what, int rounds, string? logPath, string? shotDir, bool stepMode, bool planOnly = false, bool station = false)
    {
        _loopStation = station && !planOnly;     // --station: 막힌 바퀴에서 서지 않고 적은 뒤 새 바퀴로(스테이션의 자가 검수)
        _stationAutoLog = false;
        _loopPlanOnly = planOnly;
        _loopMaxRounds = Math.Max(0, rounds);
        _loopLogPath = logPath;
        _loopShotDir = shotDir;
        _loopExitWhenDone = true;
        if (stepMode) { _autoStepMode = true; chkAutoStepMode.IsChecked = true; }
        if (logPath != null) { try { File.WriteAllText(logPath, $"demo-loop {what} rounds={rounds} started {DateTime.Now:yyyy-MM-dd HH:mm:ss}{Environment.NewLine}", new UTF8Encoding(false)); } catch { } }
        if (StartLoopByName(what) is { } why) LoopFinishedCli("FAIL " + why, 1);
    }

    private void LoopFinishedCli(string line, int code)
    {
        LoopNote("RESULT " + line);
        if (!_loopExitWhenDone) return;
        // 마지막 화면이 저장될 시간을 주고 닫는다
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        t.Tick += (_, _) => { t.Stop(); Application.Current.Shutdown(code); };
        t.Start();
    }

    private (string Engine, string CeExec)? LoopTools(out string why)
    {
        why = "";
        if (_repoRoot is null) { why = "엔진 · 실행기 폴더를 찾지 못함"; return null; }
        string engine;
        try { engine = RepoPaths.ResolveEnginePath(_repoRoot); } catch (Exception ex) { why = ex.Message; return null; }
        string ce = RepoPaths.CeExecPath(_repoRoot);
        if (!File.Exists(ce)) { why = "실행기(ce-exec.exe)가 없음 — " + ce; return null; }
        return (engine, ce);
    }

    private async Task BrowserLoopAsync(BrowserInfo b, string mode = "")
    {
        _browserMode = mode;
        if (_demoRunning || _loopActive || _autoPlay || _godotRepeat) return;
        if (_repoRoot is null || _collector is null || _engine is null || _session is null) { SetStatus("엔진 · 수집기가 준비되지 않아 반복 시연을 시작할 수 없어요"); LoopFinishedCli("FAIL 엔진 · 수집기 없음", 1); return; }
        if (LoopTools(out string why) is not { } tools) { SetStatus("반복 시연을 시작할 수 없어요: " + why); LoopFinishedCli("FAIL " + why, 1); return; }

        int workers = RealPrograms.Workers();
        if (!SuppressDialogs)
        {
            string running = b.Running
                ? $"\n\nℹ {b.Name} 이(가) 이미 켜져 있어요. 시연은 전용 프로필의 새 창을 따로 켜고, 실행기에는 '그 창만'이라는 한계를 걸어 부릅니다. " +
                  "쓰던 창도 CPU 를 많이 써서 함께 대상이 되면 실행기는 아무것도 끝내지 않고 시연이 멈춰요(쓰던 창은 닫히지 않아요). " +
                  "그럴 때는 켜져 있지 않은 브라우저로 하세요."
                : "";
            var ask = MessageBox.Show(this,
                $"반복 시연 — {b.Name} {b.Version}\n\n" +
                (mode == "web" ? $"① {b.Name} 을(를) 시연 전용 프로필로 켜고, 실제 공개 웹 페이지(WebGL Aquarium — Google 의 3D 표본)를 엽니다. 인터넷이 필요해요.\n"
                 : mode == "crash" ? $"① {b.Name} 을(를) 시연 전용 프로필로 켜고 평범한 공개 페이지를 연 뒤, 주소창에 브라우저의 시험 주소 chrome://crash 를 칩니다(그 탭이 꺼져요 — 시연이 켠 창에만 키를 보내요).\n"
                 : $"① {b.Name} 을(를) 시연 전용 프로필로 켜고, 페이지 하나가 CPU 를 계속 쓰게 합니다(코어 {Environment.ProcessorCount}개 중 {workers}개 분량).\n") +
                "② 단축키(Ctrl+Shift+F12)와 같은 '느려요' 표시를 보내 블랙박스 기록을 남깁니다.\n" +
                "③ 엔진이 진단하고, ④ 실행기가 Lv1(일시 조치)로 그 프로그램을 끝냅니다 — 원복 지점을 먼저 적고, 창에 정상 종료를 먼저 요청합니다.\n" +
                "⑤ 끝낸 뒤 PC 부하를 다시 재서 확인하고, ⑥ 원복 지점대로 다시 켭니다. 그러면 문제가 다시 생기고 다음 바퀴로 갑니다.\n\n" +
                "조치 수준 Lv1(일시 조치: 프로그램 끝내기 · 되돌리면 다시 켜짐)로 진행할까요?\n" +
                "띠의 [⏸ 일시정지](F8) · [⏭ 한 단계](F9) · [■ 멈추기]로 언제든 멈출 수 있어요. 멈추면 시연이 켠 창을 닫습니다." + running + StationConsentNote(),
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
        StationBegin(mode.Length > 0 ? b.Id + "-" + mode : b.Id, (mode == "crash" ? "탭 꺼짐(브라우저의 시험 주소) · " : mode == "web" ? "느려짐(실제 웹 페이지) · " : "느려짐 · ") + b.Name);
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
            var place = ArrangeForLoop();
            BeginLoopBand();
            OnNavMain(this, new RoutedEventArgs());
            _autoPlay = true;
            btnAutoPlay.Content = "■ 자동 진행 멈추기";
            LoopNote($"browser={b.Id} {b.Version} exe={b.ExePath} workers={workers} cores={Environment.ProcessorCount} was_running={b.Running}");

            _loopRound = 1;
            LoopStage(1, $"① 문제 만들기 — {b.Name} 을(를) 켜고 페이지 하나를 엽니다",
                      mode == "web" ? $"설치된 {b.Name} 그대로예요(시연 전용 프로필). 실제 공개 웹 페이지(WebGL Aquarium)를 열어요 — 오른쪽 위 'PC 전체 CPU · GPU'를 보세요."
                      : mode == "crash" ? $"설치된 {b.Name} 그대로예요(시연 전용 프로필). 평범한 공개 페이지를 열어 둔 뒤 브라우저의 시험 주소로 그 탭을 꺼뜨려요."
                      : $"설치된 {b.Name} 그대로예요(시연 전용 프로필). 페이지의 스크립트 {workers}개가 끝나지 않고 계산해요 — 오른쪽 위 'PC 전체 CPU'를 보세요.");
            if (!await AutoWait(AutoStepMs)) return;
            // 처음 쓰는 전용 프로필이면 한 번 켰다 끈다 — 첫 실행 안내 창이 떠 있으면 조치의 정상 종료가 막힌다(RealPrograms 머리말)
            txtAutoWhy.Text = "시연 전용 프로필을 준비하는 중… (처음 한 번만 10초쯤)";
            string? warm = await Task.Run(() => RealPrograms.WarmUpIfNew(b));
            if (warm != null) { LoopNote("warm-up: " + warm); AppendLog("[반복 시연] " + warm); }
            if (!_autoPlay) return;
            string page = mode == "web" ? RealPrograms.RealHeavyPage : mode == "crash" ? RealPrograms.RealPlainPage : RealPrograms.WritePage();
            RealPrograms.TitlePrefix = mode == "" ? RealPrograms.PageTitle : "";
            LoopNote($"page={page} mode={(mode == "" ? "own-page" : mode)}");
            if (await LaunchLoopBrowser(b, page, workers, place) is { } launchWhy) { end = launchWhy; return; }

            (end, code) = await LoopRounds(mode == "crash" ? "수집기(브라우저 크래시 보고서) 또는 '꺼졌어요' 표시" : "사용자의 '느려요' 표시", "바퀴마다 문제 발생 → 탐지 → 진단 → 조치 → 해결 확인 → 원복.",
                () => mode == "crash" ? BrowserCrashRound(b, page) : BrowserRound(b, tools),
                async () =>
                {
                    // 막힌 바퀴 뒤: 이 시연이 켠 창만 닫고(쓰던 창은 건드리지 않는다) 다시 켠다
                    int pid = _loopBrowserPid;
                    DateTime since = _loopSince;
                    await Task.Run(() =>
                    {
                        if (!RealPrograms.CloseOurs(b, pid) && since != default && RealPrograms.FindOurRoot(b, since, 0) is > 0 and var stray) RealPrograms.CloseOurs(b, stray);
                    });
                    LoopNote("closed our browser for a fresh round");
                    await Task.Delay(2500);
                    return await LaunchLoopBrowser(b, page, workers, place);
                });
        }
        catch (Exception ex)
        {
            end = "반복 시연을 진행하지 못했어요: " + ex.Message;
            LoopNote("ERROR " + ex);
        }
        finally
        {
            // 우리가 켠 브라우저가 떠 있으면 닫는다(조치로 끝난 뒤면 이미 없다)
            bool closed = RealPrograms.CloseOurs(b, _loopBrowserPid);
            if (!closed && _loopSince != default && RealPrograms.FindOurRoot(b, _loopSince, 0) is > 0 and var stray)
            {
                _loopBrowserPid = stray;      // PID 를 놓친 경우(발사대가 켠 것 · 원복으로 다시 켜진 것) — 제목으로 찾은 우리 창
                closed = RealPrograms.CloseOurs(b, stray);
            }
            if (closed) LoopNote("closed our browser pid=" + _loopBrowserPid);
            _loopActive = false;
            _demoRunning = false;
            btnDemoFault.IsEnabled = true;
            chkAutoDiagnose.IsChecked = true;
            RealPrograms.TitlePrefix = RealPrograms.PageTitle;
            _browserMode = "";
            RestoreBoundsAfterLoop();
            StopAutoPlay(end + (closed ? " 시연이 켠 창은 닫았어요." : ""));
            LoopShot("end");
            StationEnd();
            LoopFinishedCli((code == 0 ? "OK " : "STOP ") + end, code);
            StationForgetLog();
        }
    }

    /// <summary>시작 확인 창에 덧붙이는 말: 사람 없이 도는 방식이면 그 약속을 적는다.</summary>
    private string StationConsentNote() => !_loopStation ? "" :
        "\n\n사람 없이 도는 방식(스테이션)이에요: 한 바퀴가 막히면 까닭을 [바퀴 기록]에 적고, 시연이 켠 것만 닫은 뒤 새 바퀴를 시작해요. " +
        $"물어야 하는 일(강제 종료 등)은 하지 않고 '막힘'으로 적어요. {StationMaxFailStreak}바퀴 연속으로 막히면 멈춰요. " +
        "도는 동안 화면이 꺼지거나 절전으로 들어가지 않게 Windows 에 요청해요(설정은 바꾸지 않아요 — 앱을 닫으면 풀려요)." +
        (StationAiOff ? "" : "\n\nAI 단계: 엔진의 진단 뒤에 등록된 API 키로 Claude 에 기록 요약과 엔진의 진단을 보내 다시 보게 하고, Godot 이면 웹에서 고친 판을 찾아요" +
                             "(바퀴마다 몇 센트 — 요금은 추적 화면에 나와요). 키가 없거나 인터넷이 없으면 그 단계만 건너뛰어요.");

    /// <summary>시연 전용 프로필로 브라우저를 켜고 우리 창(뿌리 프로세스)을 찾는다. 못 하면 까닭.</summary>
    private async Task<string?> LaunchLoopBrowser(BrowserInfo b, string page, int workers, (int X, int Y, int W, int H)? place)
    {
        for (int attempt = 1; ; attempt++)
        {
            _loopSince = DateTime.Now.AddSeconds(-2);
            DateTime since = _loopSince;
            int launched = RealPrograms.Launch(b, page, workers, startSec: 4, place);
            _loopBrowserPid = await Task.Run(() => RealPrograms.FindOurRoot(b, since, 25));
            LoopNote($"launched pid={launched} root={_loopBrowserPid} page={page}");
            if (_loopBrowserPid == 0)
            {
                RealPrograms.CloseOurs(b, launched);
                return $"{b.Name} 을(를) 켰지만 시연 페이지의 창을 찾지 못했어요.";
            }
            if (!RealPrograms.IsBlockedByDialog(_loopBrowserPid) || attempt >= 2) break;
            // 안내 창이 창을 막고 있다 — 우리가 방금 켠 것이므로 한 번 껐다 다시 켠다
            LoopNote("blocked by a dialog — restarting our browser once");
            int blockedPid = _loopBrowserPid;
            await Task.Run(() => RealPrograms.CloseOurs(b, blockedPid));
            await Task.Delay(1500);
        }
        if (RealPrograms.IsBlockedByDialog(_loopBrowserPid))
            AppendLog($"[반복 시연] {b.Name} 창 위에 안내 창이 떠 있어요 — 닫아 두지 않으면 조치에서 정상 종료가 막혀요");
        AddAutoLog($"{b.Name} 켬 (pid {_loopBrowserPid}, 시연 전용 프로필)");
        T(1, "실행", $"{Path.GetFileName(b.ExePath)} — 이 PC 에 깔려 있는 {b.Name} 그대로. 탭 하나가 계산을 멈추지 않는 페이지를 엽니다", "raw");
        return null;
    }

    /// <summary>한 바퀴. 끝까지 갔으면 (true, null), 멈췄으면 (false, 띠에 적을 말 — 사용자가 멈춘 것이면 null).</summary>
    private async Task<(bool Ok, string? Message)> BrowserRound(BrowserInfo b, (string Engine, string CeExec) tools)
    {
        // ① 문제 발생: 부하가 실제로 올라올 때까지 기다린다(브라우저가 켜지는 시간은 PC 마다 다르다)
        if (_loopRound > 1)
            LoopStage(1, $"① 문제 발생 — 다시 켜진 {b.Name} 의 탭이 CPU 를 쓰기 시작",
                      "되돌리기로 같은 페이지가 다시 열렸어요. 오른쪽 위 'PC 전체 CPU'가 다시 올라가는지 보세요.");
        T(1, "지금", _browserMode == "web"
            ? $"이 PC 에 깔려 있는 {b.Name}(실제 브라우저)로 실제 공개 웹 페이지(WebGL Aquarium — 3D 그래픽)를 엽니다 — 오른쪽 창"
            : $"이 PC 에 깔려 있는 {b.Name}(실제 브라우저)의 탭 하나가 계산을 멈추지 않습니다 — 오른쪽 창", "head");
        if (_browserMode == "web") T(1, "페이지", RealPrograms.RealHeavyPage + " — Google 이 만든 WebGL 표본(우리가 만든 페이지가 아님)", "raw");
        T(1, "실행", $"{Path.GetFileName(b.ExePath)} {b.Version} · 시연 전용 프로필 · pid {_loopBrowserPid}", "raw");
        txtAutoWhy.Text = "PC 전체 CPU 나 GPU 가 50% 를 넘어 몇 초 이어질 때까지 기다려요(엔진과 실행기가 'PC 가 바쁘다'고 보는 선).";
        int busy = await LoopWaitBusy(timeoutSec: 75, holdSec: 5);
        if (busy < 0) return (false, null);
        if (busy == 0)
            return (false, $"{b.Name} 을(를) 켰지만 PC 부하가 올라오지 않았어요(처음 실행 안내 창이 페이지를 가렸을 수 있어요). 그 창을 닫고 다시 해 주세요.");
        AddAutoLog($"문제 발생: PC 전체 CPU {_lastLoad?.Cpu:0}%" + (_lastGpu is { } gg ? $" · GPU {gg:0}%" : ""));
        T(1, "Windows", "느려짐은 Windows 이벤트 로그에 아무것도 남지 않아요 — 오류 창도 없어요", "dim");
        LoopNote("busy");

        // 수집기는 늘 기록하고 있다. 프로세스별 CPU 를 재는 주기가 있어 조금 더 둔다(시험 프로그램 시연과 같은 12초 + 여유)
        if (!await LoopCountdown(16, "블랙박스가 이 상황을 기록하는 중",
                                 "수집기는 사고 전부터 켜져 있었어요. 지금 이 순간도 메모리의 링버퍼에만 있고, 표시하기 전에는 디스크에 쓰지 않아요.")) return (false, null);

        // ② 탐지: 느려짐은 Windows 가 기록을 남기지 않는다 — 사용자의 표시가 탐지다
        LoopStage(2, "② 탐지 — '느려요' 표시 (시연이 사용자 대신 보냄 · 단축키 Ctrl+Shift+F12 와 같음)",
                  "느려짐은 Windows 이벤트 로그에 아무것도 남지 않아요. 표시하면 블랙박스가 그 순간 앞뒤를 저장해요. 어느 프로그램인지는 알려 주지 않아요.");
        if (!await AutoWait(AutoStepMs)) return (false, null);
        chkAutoDiagnose.IsChecked = true;
        string? before = _sourcePath;
        if (!_collector!.Mark("slow")) return (false, "수집기가 꺼져 있어 표시를 보내지 못했어요.");
        AppendLog("[반복 시연] 수동 마킹: m slow (대상 프로그램은 알려 주지 않음)");
        T(2, "사용자", "'느려요' 표시(시연이 대신 보냄 · 단축키 Ctrl+Shift+F12 와 같음) — 어느 프로그램 탓인지는 알려 주지 않았어요", "head");
        AddAutoLog("'느려요' 표시 → 블랙박스가 기록 저장");
        LoopNote("marked slow");
        int rec = await LoopWaitRecord(before, timeoutSec: 110, symptom: "slow");
        if (rec < 0) return (false, null);
        if (rec == 0) return (false, "기록이 저장되고 검진되기를 기다리다 멈췄어요. [최근 기록 열기]로 열어 직접 진행할 수 있어요.");
        chkAutoDiagnose.IsChecked = false;     // 진행 중에 늦게 저장된 다른 기록이 화면을 바꾸지 않게
        BringToFront();

        // ③ 진단: 엔진이 낸 것을 그대로 읽는다
        var cands = CandidatesNow();
        string top = cands.Count > 0 ? CandidateName(Str(cands[0]?["id"])) : "(후보 없음)";
        double topPct = cands.Count > 0 ? Num(cands[0]?["probability"]) * 100 : 0;
        string second = cands.Count > 1 ? $" · 2순위 {ShortName(CandidateName(Str(cands[1]?["id"])))} {Num(cands[1]?["probability"]) * 100:0}%" : "";
        LoopStage(3, $"③ 진단 — 1순위: {ShortName(top)} {topPct:0}%", "엔진(규칙 기반)이 기록만 보고 낸 순위예요" + ShortName(second) + ". 아래 화면에서 후보와 근거를 볼 수 있어요.");
        TraceDiagnosis();
        AddAutoLog($"진단: 1순위 {ShortName(top)} {topPct:0}%");
        RoundSet(top: $"{ShortName(top)} {topPct:0}%");
        LoopNote($"diagnosed top={top} {topPct:0.0}%{second} snapshot={_sourcePath}");
        if (!await AutoWait(AutoStepMs + 1500)) return (false, null);
        if (!await StationAiAsync(godot: false)) return (false, null);   // 스테이션: AI 진단 (MainWindow.StationAi.cs — 2026-12-09)

        // 점검: 사람이 직접 하는 것은 넘기고, 이 시연이 켠 프로그램을 끝내는 점검이 오면 실행기에 넘긴다
        string checkId = "", automation = "", label = "";
        for (int guard = 0; ; guard++)
        {
            if (!_autoPlay) return (false, null);
            if (Str(_view?["status"]) != "checking" || _view?["next_check"] is not JsonNode nc)
                return (false, "엔진이 다음 점검을 내지 않았어요 — 화면에서 직접 확인해 주세요.");
            label = Str(nc["label"]);
            string target = Str(nc["target"]);
            checkId = Str(nc["check_id"]);
            automation = Str(nc["action"]?["automation"]);
            if (automation.StartsWith("stop_process:", StringComparison.Ordinal) && TargetsBrowser(automation, b)) break;
            if (automation.Length == 0 && guard < 3)
            {
                ShowAutoBanner("점검: " + label + " → 사람이 직접 하는 점검",
                               "엔진의 첫 안내는 덜 거친 방법이에요(브라우저 작업 관리자 Shift+Esc 에서 그 탭만 끄기). 시연에서는 '할 수 없어요'로 넘기고, 실행기가 할 수 있는 다음 점검으로 가요.");
                LoopNote($"manual check skipped: {checkId}");
                LoopShot($"r{_loopRound}-3b-manual");
                if (!await AutoWait(AutoStepMs + 1000)) return (false, null);
                await AutoPress(btnSkipped);
                if (!_autoPlay) return (false, null);
                await Report("skipped");
                AddAutoLog("안내 점검(그 탭만 끄기) → 넘김");
                if (!await AutoWait(1200)) return (false, null);
                continue;
            }
            LoopNote($"unexpected next check: {checkId} automation={automation}");
            return (false, $"엔진의 다음 점검은 '{label}" + (target.Length > 0 ? " → " + target : "") + $"' 예요. 이 시연이 켠 {b.Name} 을(를) 끝내는 점검이 아니어서 자동으로 실행하지 않았어요 — 화면에서 직접 진행해 주세요.");
        }

        // ④ 조치: 실행기(ce-exec)가 한다 — 화면은 부르고 결과를 옮길 뿐이다
        LoopStage(4, $"④ 조치 (Lv1 일시 조치) — {label}: {b.Name}",
                  "실행기가 차례로: 원복 지점(다시 켤 경로 · 인자) 기록 → 끝내기 전 PC 부하 측정 → 창에 정상 종료 요청 → 끝낸 뒤 부하 다시 측정.");
        if (!await AutoWait(AutoStepMs)) return (false, null);
        RoundSet(action: $"Lv1 · {b.Name} 끝내기(원복 지점 먼저)");
        await AutoPress(btnTraceFix);
        if (!_loopPlanOnly)
        {
            // 실행기에 거는 한계(--only-roots): 시연이 켠 창만. 그 창을 지금 다시 확인한다 — 원복으로 다시 켜진 것은 PID 가 바뀐다.
            // 발표자가 쓰던 같은 브라우저의 창까지 대상이 되면 실행기는 아무것도 끝내지 않고(refused) 시연은 그 사실을 말하고 멈춘다.
            int ours = await Task.Run(() => RealPrograms.FindOurRoot(b, _loopSince, 0));
            if (ours > 0) _loopBrowserPid = ours;
            if (_loopBrowserPid <= 0 || !IsAlive(_loopBrowserPid))
                return (false, $"시연이 켠 {b.Name} 창을 찾지 못해 조치를 실행하지 않았어요.");
        }
        JsonNode? result = await LoopRunExecutor(tools, checkId, automation, force: false);
        if (_loopPlanOnly)
        {
            // 리허설: 실행기가 무엇을 대상으로 삼는지만 본다 — 원복 지점에 적힐 것(끝낼 프로그램의 뿌리)이 우리가 켠 창 하나인가
            var pids = new List<int>();
            if (result?["restore_point"] is JsonArray rp) foreach (var x in rp) if (x?["pid"] is JsonValue v && v.TryGetValue<int>(out int pp)) pids.Add(pp);
            bool oursOnly = pids.Count == 1 && pids[0] == _loopBrowserPid;
            LoopNote($"PLAN outcome={Str(result?["outcome"])} target={Str(result?["target"])} roots=[{string.Join(",", pids)}] ours={_loopBrowserPid} ours_only={oursOnly} reason={Str(result?["reason"])}");
            return (false, $"리허설(아무것도 끝내지 않음): 실행기가 끝낼 대상은 프로그램 {pids.Count}개(pid {string.Join(", ", pids)})" +
                           (oursOnly ? " — 시연이 켠 창 하나뿐이에요." : $" — 시연이 켠 창(pid {_loopBrowserPid}) 말고도 들어 있어요. 이 브라우저의 다른 창을 닫고 하거나 다른 브라우저로 하세요."));
        }
        if (result is not null && Str(result["outcome"]) == "needs_force")
        {
            string reason = Str(result["reason"]);
            LoopNote("needs_force: " + reason);
            if (SuppressDialogs || MessageBox.Show(this, reason + "\n\n강제로 끝낼까요? (시연 전용 프로필의 창이라 잃을 작업은 없어요)", "강제 종료 확인",
                                                   MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return (false, "정상 종료되지 않았고 강제 종료를 고르지 않아 멈췄어요 — " + reason);
            result = await LoopRunExecutor(tools, checkId, automation, force: true);
        }
        if (result is null) return (false, "실행기가 결과를 남기지 않았어요 — [조치 기록 폴더]를 확인해 주세요.");
        TraceExecutor(result, automation);
        string outcome = Str(result["outcome"]), verification = Str(result["verification"]), engineResult = Str(result["engine_result"]);
        var stopped = Texts(result["stopped"]);
        var details = Texts(result["verify_details"]);
        LoopNote($"executor outcome={outcome} verification={verification} engine_result={engineResult} stopped=[{string.Join(" | ", stopped)}] details=[{string.Join(" | ", details)}] restored={result["restored"]} dir={_loopExecDir}");
        if (outcome != "executed")
            return (false, $"실행기가 실행하지 않았어요 — {Str(result["reason"])}" +
                           (outcome == "refused" && Str(result["reason"]).Contains("허락받지 않은") ? $" 시연은 자기가 켠 창만 끝내요 — 쓰던 {b.Name} 창을 닫고 하거나 다른 브라우저로 하세요." : ""));
        AddAutoLog("조치: 원복 지점 기록 → " + (stopped.Count > 0 ? stopped[0] : "끝냄") + (stopped.Count > 1 ? " · " + stopped[^1] : ""));
        if (!IsAlive(_loopBrowserPid)) _loopBrowserPid = 0;

        // ⑤ 해결 확인: 실행기가 잰 것을 그대로 보인다
        string measured = details.Count > 0 ? string.Join("  →  ", details) : Str(result["reason"]);
        // 실행기가 잰 값(끝내기 전 → 끝낸 뒤)을 짧게 — 띠는 좁다
        string cpuLine = "", memLine = "", share = "";
        if (result["load_before"] is JsonNode lb && result["load_after"] is JsonNode la)
        {
            cpuLine = lb["gpu_pct"] is JsonNode gb && Num(gb) >= 50 && la["gpu_pct"] is JsonNode ga
                ? $"PC 전체 GPU {Num(gb):0}% → {Num(ga):0}%"            // 실제 웹 페이지(WebGL)는 GPU 를 쓴다 — 2026-12-09
                : $"PC 전체 CPU {Num(lb["cpu_pct"]):0}% → {Num(la["cpu_pct"]):0}%";
            memLine = $"메모리 {Num(lb["memory_pct"]):0}% → {Num(la["memory_pct"]):0}%";
            if (lb["target_cpu_pct"] is JsonNode tc) share = $" 끝내기 전 {b.Name} 의 몫은 CPU {Num(tc):0}%.";
        }
        if (engineResult == "solved")
        {
            LoopStage(5, cpuLine.Length > 0 ? "⑤ 해결 확인 — " + cpuLine : "⑤ 해결 확인 — 끝내자 PC 부하가 내려갔어요",
                      cpuLine.Length > 0 ? $"실행기가 끝내기 전과 끝낸 뒤에 잰 값이에요({memLine}).{share} 내려갔으므로 엔진에 '증상이 사라졌어요'로 알려요." : measured);
            if (cpuLine.Length > 0) AddAutoLog("확인: " + cpuLine);
            RoundSet(verified: cpuLine.Length > 0 ? cpuLine : "부하 내려감");
            if (!await AutoWait(AutoStepMs + 1500)) return (false, null);
            await AutoPress(btnSolved);
            if (!_autoPlay) return (false, null);
            await Report("solved");
            AddAutoLog("확인: 부하 내려감 → '증상이 사라졌어요' → 원인 확인");
            LoopShot($"r{_loopRound}-5b-confirmed");
        }
        else if (engineResult == "not_solved")
        {
            LoopStage(5, "⑤ 확인 — 끝내도 그대로여서 실행기가 스스로 되돌렸어요", measured);
            if (!await AutoWait(AutoStepMs)) return (false, null);
            await Report("not_solved");
            _loopBrowserPid = LastRestoredPid(_loopExecDir) is > 0 and var np ? np : _loopBrowserPid;
            return (false, "끝내도 PC 부하가 그대로였어요 — 그 프로그램이 원인이 아니라고 보고 실행기가 다시 켰어요. 반복 시연을 멈춥니다.");
        }
        else
        {
            return (false, "실행기가 효과를 재지 못했어요(끝내기 전에 PC 가 바쁘지 않았어요) — " + measured + " 화면에서 직접 결과를 알려 주세요.");
        }
        if (!await AutoWait(AutoStepMs)) return (false, null);
        if (_loopMaxRounds > 0 && _loopRound >= _loopMaxRounds) return (true, null);   // 마지막 바퀴는 되돌리지 않고 끝낸다

        // ⑥ 원복: 실행기의 원복 지점대로 — 같은 경로 · 같은 인자라 같은 페이지가 열리고 문제가 다시 생긴다
        LoopStage(6, $"⑥ 원복 — 실행 전에 적어 둔 원복 지점대로 {b.Name} 을(를) 다시 켭니다",
                  "제품의 [되돌리기]와 같은 일이에요. 같은 경로 · 같은 인자로 켜므로 같은 페이지가 다시 열리고, 문제가 다시 생겨요 → 다음 바퀴.");
        if (!await AutoWait(AutoStepMs)) return (false, null);
        string dir = _loopExecDir!;
        DateTime restoreAt = DateTime.Now.AddSeconds(-2);
        var (exit, _, err) = await Task.Run(() => RunTool(tools.CeExec, new[] { "restore", "--out", dir }, 60));
        int restoredPid = LastRestoredPid(dir) ?? 0;
        if (exit != 0) { LoopNote($"restore exit={exit} {err}".TrimEnd()); return (false, "되돌리지 못했어요(종료 코드 " + exit + ") — [조치 기록 폴더]의 actions.log.jsonl 을 확인해 주세요."); }
        // 다시 켜진 창을 제목으로 찾는다(실행기가 적은 PID 는 셸을 거쳐 켠 것이라 없을 수 있다)
        int found = await Task.Run(() => RealPrograms.FindOurRoot(b, restoreAt, 25));
        LoopNote($"restore exit={exit} new_pid={restoredPid} window_pid={found} {err}".TrimEnd());
        if (found > 0) restoredPid = found;
        if (restoredPid > 0) _loopBrowserPid = restoredPid;
        AddAutoLog($"원복: {b.Name} 다시 켬" + (restoredPid > 0 ? $" (pid {restoredPid})" : ""));
        if (!await AutoWait(1500)) return (false, null);
        return (true, null);
    }

    /// <summary>
    /// 실행기에 그 점검의 조치를 Lv1 로 실행하게 한다. 실행기가 읽는 것은 엔진의 자동 실행 방식(auto) 진단 파일이므로 먼저 그것을 받는다
    /// (화면의 세션은 사용자가 고른 안내 방식일 수 있다). 기록 폴더: %LOCALAPPDATA%\PcCrashAnalyzer\ce-exec\<시각>-demo-loop.
    /// </summary>
    private async Task<JsonNode?> LoopRunExecutor((string Engine, string CeExec) tools, string checkId, string automation, bool force)
    {
        string? snapshot = _snapshotPath;
        if (snapshot is null || !File.Exists(snapshot)) return null;
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PcCrashAnalyzer", "ce-exec",
                                  $"{DateTime.Now:yyyyMMdd-HHmmss}-demo-loop" + (force ? "-force" : ""));
        Directory.CreateDirectory(dir);
        _loopExecDir = dir;
        btnAutoRecord.Visibility = Visibility.Visible;
        string diag = Path.Combine(dir, "diagnosis.json");
        int onlyRoot = _loopBrowserPid;
        SetStatus("실행기에 넘기는 중… (진단 · 원복 지점 · 조치 · 확인까지 15초쯤)");
        return await Task.Run(() =>
        {
            RunTool(tools.Engine, new[] { "diagnose", snapshot, "--mode", "auto", "--json", diag }, 60);
            if (!File.Exists(diag)) return null;
            int step = -1, i = 0;
            if (JsonNode.Parse(File.ReadAllText(diag))?["plan"]?["steps"] is JsonArray steps)
            {
                foreach (var st in steps)
                {
                    if (Str(st?["check_id"]) == checkId) { step = i; break; }
                    if (step < 0 && Str(st?["action"]?["automation"]) == automation) step = i;
                    i++;
                }
            }
            if (step < 0) return (JsonNode?)new JsonObject { ["outcome"] = "refused", ["reason"] = "엔진의 점검 계획에서 그 점검(" + checkId + ")을 찾지 못했습니다." };
            if (_loopPlanOnly)
            {
                // 계획만: 실행기가 대상 · 원복 지점 · 할 일을 말한다(바꾸지 않는다). 결과는 표준 출력의 JSON.
                var (_, planOut, _) = RunTool(tools.CeExec, new[] { "plan", "--diagnosis", diag, "--snapshot", snapshot, "--step", step.ToString(), "--level", "1", "--out", dir }, 60);
                try { File.WriteAllText(Path.Combine(dir, "plan.json"), planOut, new UTF8Encoding(false)); return JsonNode.Parse(planOut); }
                catch (Exception) { return null; }
            }
            var args = new List<string> { "run", "--diagnosis", diag, "--snapshot", snapshot, "--step", step.ToString(), "--level", "1", "--out", dir,
                                          "--only-roots", onlyRoot.ToString() };
            if (force) args.Add("--force-kill");
            RunTool(tools.CeExec, args, 180);
            string rp = Path.Combine(dir, "result.json");
            return File.Exists(rp) ? JsonNode.Parse(File.ReadAllText(rp)) : null;
        });
    }

    /// <summary>실행기의 조치 로그에서 마지막으로 다시 켠 프로세스의 PID (없으면 null).</summary>
    private static int? LastRestoredPid(string? dir)
    {
        try
        {
            if (dir is null) return null;
            string log = Path.Combine(dir, "actions.log.jsonl");
            if (!File.Exists(log)) return null;
            int? pid = null;
            foreach (string line in File.ReadAllLines(log))
            {
                if (JsonNode.Parse(line) is not JsonNode n || Str(n["what"]) != "restored") continue;
                if (n["detail"]?["new_pid"] is JsonValue v && v.TryGetValue<int>(out int p)) pid = p;
            }
            return pid;
        }
        catch { return null; }
    }

    /// <summary>띠에 쓸 짧은 이름: 후보 이름 끝의 긴 풀이 "(…)"를 뗀다. "msedge 의 탭(페이지) (프로그램 안에서 끝나지 않는 작업)" → "msedge 의 탭(페이지)".</summary>
    private static string ShortName(string name)
    {
        int cut = name.IndexOf(" (", StringComparison.Ordinal);
        return cut > 0 ? name[..cut] : name;
    }

    private static List<string> Texts(JsonNode? array)
    {
        var list = new List<string>();
        if (array is JsonArray a) foreach (var x in a) if (Str(x) is { Length: > 0 } s) list.Add(s);
        return list;
    }

    private static bool IsAlive(int pid)
    {
        if (pid <= 0) return false;
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
        catch { return false; }
    }

    /// <summary>그 조치(stop_process:대상)의 대상이 이 브라우저인가 — 프로세스 이름이거나 실행 파일에 적힌 제품 이름 · 파일 설명.</summary>
    private static bool TargetsBrowser(string automation, BrowserInfo b)
    {
        string subject = automation["stop_process:".Length..];
        int colon = subject.IndexOf(':');
        if (colon >= 0) subject = subject[..colon];
        subject = subject.Trim();
        if (subject.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) subject = subject[..^4];
        if (string.Equals(subject, b.ProcessName, StringComparison.OrdinalIgnoreCase)) return true;
        try
        {
            var fv = FileVersionInfo.GetVersionInfo(b.ExePath);
            return string.Equals(subject, fv.ProductName?.Trim(), StringComparison.OrdinalIgnoreCase) || string.Equals(subject, fv.FileDescription?.Trim(), StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>PC 전체 CPU 가 50% 이상으로 holdSec 초 이어질 때까지. 1 = 그렇게 됨, 0 = 시간 초과, -1 = 멈춤.</summary>
    private async Task<int> LoopWaitBusy(int timeoutSec, int holdSec)
    {
        int over = 0;
        for (int i = 0; i < timeoutSec * 2; i++)
        {
            if (!_autoPlay) return -1;
            if (_autoPaused && !await AutoHoldIfPaused()) return -1;
            await Task.Delay(500);
            over = _lastLoad is { } l && (l.Cpu >= 50 || _lastGpu >= 50) ? over + 1 : 0;   // GPU: 2026-12-09
            pbAutoWait.Value = Math.Min(1.0, (double)over / (holdSec * 2));
            if (over >= holdSec * 2) return 1;
        }
        return 0;
    }

    /// <summary>남은 초를 띠에 적으며 기다린다. 멈추면 false.</summary>
    private async Task<bool> LoopCountdown(int seconds, string what, string why)
    {
        for (int i = 0; i < seconds * 2; i++)
        {
            if (!_autoPlay) return false;
            if (_autoPaused && !await AutoHoldIfPaused()) return false;
            txtAutoStep.Text = $"{what}… {Math.Max(0, seconds - i / 2)}초";
            txtAutoWhy.Text = why;
            pbAutoWait.Value = 1.0 - (double)i / (seconds * 2);
            await Task.Delay(500);
        }
        return _autoPlay;
    }

    /// <summary>표시한 뒤 그 증상(slow · freeze)의 새 기록이 저장되고 검진될 때까지. 1 = 열림, 0 = 시간 초과, -1 = 멈춤.</summary>
    private async Task<int> LoopWaitRecord(string? before, int timeoutSec, string symptom)
    {
        const int collectSec = 32;     // 수집기는 표시 뒤 30초의 변화까지 모아 저장한다 (+ 쓰는 시간)
        DateTime markedAt = DateTime.Now;
        for (int i = 0; i < timeoutSec * 2; i++)
        {
            if (!_autoPlay) return -1;
            await Task.Delay(500);
            bool ready = _sourcePath != null && _sourcePath != before && _view != null && Str(_diag?["symptom"]) == symptom;
            if (ready) return 1;
            int passed = (int)(DateTime.Now - markedAt).TotalSeconds, left = Math.Max(0, collectSec - passed);
            SetAutoBanner(true);
            txtAutoStep.Text = left > 0 ? $"블랙박스가 표시한 순간 앞뒤 기록을 모으는 중… {left}초" : "기록을 저장하고 검진하는 중…";
            txtAutoWhy.Text = "표시 전 몇 분과 표시 뒤 30초를 함께 저장해요. 그동안에도 문제는 계속되고 있어요(오른쪽 위 CPU).";
            pbAutoWait.Value = Math.Max(0, 1.0 - (double)passed / collectSec);
        }
        return 0;
    }

    // ═══════════════════════ 반복 시연 — Godot (업데이트 → 되돌리기) ═══════════════════════

    private bool _godotRepeat;                 // Godot 자동 진행이 끝나면 되돌리고 다시 한다
    private DemoFault? _godotRepeatFault;
    private ExecEntry? _godotUpdateEntry;      // 이번 바퀴의 업데이트 조치(앱 안 실행기의 기록) — 되돌리기는 이것을 되돌린다

    private void StartGodotLoop(DemoFault fault)
    {
        if (_demoRunning || _loopActive || _autoPlay || _godotRepeat) return;
        if (!SuppressDialogs && MessageBox.Show(this,
                "반복 시연 — Godot (실제 프로그램의 알려진 버그)\n\n" +
                "① Godot 4.3 이 그림을 가져오다 꺼집니다. ② 수집기가 스스로 감지해 기록합니다. ③ 엔진이 진단하고,\n" +
                "④ 점검 '프로그램 업데이트 후 재현'을 실행합니다 — 시연용 조치라 PC 의 프로그램은 건드리지 않고 demo-godot 폴더의 '설치된 버전' 표시만 4.5 로 바꿉니다.\n" +
                "⑤ 같은 작업을 다시 해서 꺼지지 않는지 확인하고, ⑥ 그 조치를 되돌립니다(4.3). 그러면 다시 꺼지므로 다음 바퀴로 갑니다.\n\n" +
                "이 시연 동안 '자동으로 해 주세요'와 실제 실행(시험 실행 끔)으로 바뀝니다. 수집기는 같은 프로그램의 꺼짐을 1시간에 6건까지만 기록하는데,\n" +
                "되풀이하는 동안에는 이 Godot 만 그 상한에서 뺍니다(수집기를 다시 켜면 풀립니다). 진행할까요?\n" +
                "띠의 [⏸ 일시정지](F8) · [⏭ 한 단계](F9) · [■ 멈추기]로 언제든 멈출 수 있어요." + StationConsentNote(),
                "반복 시연 — Godot", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes) return;
        _godotRepeat = true;
        _godotRepeatFault = fault;
        _loopRound = 1;
        _loopStage = 1;
        _loopStop = false;
        StationBegin(fault.Mode == "headless" ? "godot" : "godot-editor", "꺼짐 · Godot 4.3");
        _godotPlace = fault.Mode == "headless" ? null : ArrangeForLoop();   // 편집기 창이 진단 화면 옆에 뜨게 (2026-12-07)
        HookDemoKeys();
        StartLoadMeter();
        LoopNote($"godot loop mode={fault.Mode}");
        RunDemoFault(fault);
    }

    /// <summary>Godot 한 바퀴가 '해결책 적용'까지 끝났을 때: 정한 바퀴 수를 채웠으면 끝내고, 아니면 되돌리고 다음 바퀴를 시작한다. 이어 가면 true.</summary>
    private async Task<bool> GodotLoopNextRound(string root)
    {
        LoopNote($"round {_loopRound} fixed (installed={DemoFaults.InstalledVersion(root)})");
        LoopShot($"r{_loopRound}-5-해결");
        RoundEnd(true, "해결");
        _stationFailStreak = 0;
        if (_loopMaxRounds > 0 && _loopRound >= _loopMaxRounds) return false;
        _loopStage = 6;
        ShowAutoBanner("⑥ 원복 — 방금 한 조치(업데이트)를 되돌립니다: Godot " + DemoFaults.InstalledVersion(root) + " → " + DemoFaults.BuggyVersion,
                       "제품의 [지금 되돌리기]와 같은 일이에요. 실행 전에 적어 둔 '바꾸기 전 버전'으로 돌려요. 그러면 같은 작업에서 다시 꺼져요 → 다음 바퀴.");
        LoopNote($"round {_loopRound} stage 6 rollback");
        if (!await AutoWait(AutoStepMs)) return false;
        var entry = _godotUpdateEntry;
        if (entry != null) await Task.Run(() => _executor.Rollback(entry, "반복 시연: 다음 바퀴를 위해 처음 상태로 되돌려요"));
        if (DemoFaults.InstalledVersion(root) != DemoFaults.BuggyVersion) DemoFaults.SetInstalledVersion(root, DemoFaults.BuggyVersion);   // 기록이 없을 때
        _godotUpdateEntry = null;
        OnExecChanged();
        T(6, "실행기", $"원복 지점대로: 설치된 버전 → {DemoFaults.InstalledVersion(root)}", "raw");
        AddAutoLog("원복: Godot " + DemoFaults.BuggyVersion + " 으로 되돌림");
        LoopShot($"r{_loopRound}-6-원복");
        if (!await AutoWait(AutoStepMs)) return false;
        return _godotRepeat && !_loopStop;
    }

    /// <summary>
    /// Godot 반복 시연이 끝날 때(다 돌았든 멈췄든): '설치된 버전' 표시가 4.5 로 남아 있으면 처음 상태(4.3)로 돌려 둔다 — 그대로 두면 바로 다음의
    /// 시연 1("Godot 4.3 실행")이 고친 판으로 돌아 꺼지지 않는다. 조치 기록이 있으면 실행기의 되돌리기로 한다. 띠에 덧붙일 말을 돌려준다.
    /// </summary>
    private string GodotLoopCleanup()
    {
        try
        {
            string? root = DemoFaults.DemoRoot;
            if (root is null || DemoFaults.InstalledVersion(root) == DemoFaults.BuggyVersion) return "";
            if (_godotUpdateEntry is { } entry) { try { _executor.Rollback(entry, "반복 시연이 끝나 처음 상태로 되돌려요"); } catch (Exception) { } }
            if (DemoFaults.InstalledVersion(root) != DemoFaults.BuggyVersion) DemoFaults.SetInstalledVersion(root, DemoFaults.BuggyVersion);
            _godotUpdateEntry = null;
            OnExecChanged();
            LoopNote("godot marker restored to " + DemoFaults.InstalledVersion(root));
            return " Godot 의 '설치된 버전' 표시는 처음 상태(" + DemoFaults.BuggyVersion + ")로 돌려 두었어요.";
        }
        catch (Exception) { return ""; }
    }

    private void EndGodotLoop(string message, bool ok)
    {
        bool cli = _godotRepeat || _loopExitWhenDone;
        _godotRepeat = false;
        _godotRepeatFault = null;
        StopLoadMeter();
        StationEnd();
        if (cli) LoopFinishedCli((ok ? "OK " : "STOP ") + message, ok ? 0 : 1);
        StationForgetLog();
    }
}
