using System.Diagnostics;
using System.Text.RegularExpressions;
using BlackBox.Core;
using BlackBox.Marking;
using BlackBox.Sources;

namespace BlackBox.Hosting;

/// <summary>수집기 조립 옵션. 콘솔판(Program.cs)과 참여자판(participant/BlackBox.Participant)이 같은 조립을 쓴다.</summary>
public sealed record CollectorHostOptions
{
    /// <summary>덤프 폴더. 마킹 전에는 아무것도 쓰지 않는다(CLAUDE.md 2).</summary>
    public string DumpRoot { get; init; } = Path.Combine(Environment.CurrentDirectory, "dumps");

    /// <summary>마킹 전 구간.</summary>
    public TimeSpan Pre { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>마킹 후 구간.</summary>
    public TimeSpan Post { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>ETW 프로세스 시작 명령줄에서 인자를 지우고 실행 파일만 남긴다(참여자판: 인자에 토큰·주소가 들어갈 수 있다).</summary>
    public bool StripCommandLineArgs { get; init; }

    /// <summary>meta.json 의 edition 값 ("console" / "participant").</summary>
    public string Edition { get; init; } = "console";

    /// <summary>시작 시 이번 부팅 이후 41·BugCheck·WHEA 기록을 재생할지 (v0.6.1).</summary>
    public bool ReplaySinceBoot { get; init; } = true;

    /// <summary>커널 ETW 세션 이름(관리자일 때만 쓰임). 같은 이름은 서로 대체되므로 판마다 다르게.</summary>
    public string EtwSessionName { get; init; } = EtwKernelSource.DefaultSessionName;

    /// <summary>
    /// 시작할 때 수집기 자기 프로세스의 우선순위 등급을 보통 초과로 올릴지 (2026-12-03, CollectorHost.RaiseOwnPriority 의 설명 참고).
    /// 기본은 끔 — 콘솔판(제품 패키지·실험실)만 켠다. 참여자판은 배포된 판의 동작을 바꾸는 일이라 따로 정한다.
    /// </summary>
    public bool RaiseOwnPriority { get; init; }

    /// <summary>
    /// 응답 없는 창과 그 스레드의 대기 사슬을 지켜볼지 (2026-12-04, HungWindowSource). 읽기만 하고 창 제목은 읽지 않는다.
    /// 기본은 끔 — 콘솔판(제품 패키지·실험실)만 켠다. 참여자판은 동의서에 적은 수집 항목이 달라지는 일이라 따로 정한다.
    /// </summary>
    public bool WatchHungWindows { get; init; }

    /// <summary>
    /// 브라우저의 크래시 보고서 폴더를 지켜보고, 새 보고서가 생기면 자동 표시할지 (2026-12-04, BrowserCrashReportSource).
    /// 파일의 수 · 크기 · 시각만 보고 내용은 열지 않는다. 기본은 끔 — WatchHungWindows 와 같은 까닭으로 콘솔판만 켠다.
    /// </summary>
    public bool WatchBrowserCrashReports { get; init; }

    /// <summary>
    /// 브라우저의 프로세스가 크래시의 종료 코드로 끝나면 자동 표시할지 (2026-12-04, CrashExitCodes). 새로 수집하는 것은 없다 —
    /// 이미 버퍼에 적던 종료 코드를 자동 표시 조건으로 쓸 뿐이다. 기본은 끔 — 자동 표시가 늘어나는 일이라 콘솔판만 켠다.
    /// </summary>
    public bool MarkOnCrashExitCodes { get; init; }

    /// <summary>
    /// 하드웨어 신호를 받을지 (2026-12-05 저녁, 정태웅 "ㅊ. 넣기" — docs/hardware-signals-research.md 6절):
    /// ① 이벤트 구독에 WHEA 전부 · 저장장치 오류 · 경고(버퍼만, HardwareEvents) ② 센서 표본에 NVIDIA GPU 의 클럭 사유 비트(NVML, NvmlReader)
    /// ③ 표시 순간의 드라이버 변경 · 디스크 건강 · PCIe 링크 · 메모리 속도(HardwareFacts). 전부 비관리자 · 읽기 전용이고 설치하는 것은 없다.
    /// 기본은 끔 — 콘솔판(제품 패키지 · 실험실)만 켠다. 참여자판은 동의서에 적은 수집 항목이 달라지는 일이라 따로 정한다(12/4 와 같은 까닭).
    /// </summary>
    public bool HardwareSignals { get; init; }
}

/// <summary>
/// 소스·링버퍼·롤업·마킹 서비스를 묶는다. 수집·버퍼·덤프만 — 분석·조치·업로드는 여기 없다(CLAUDE.md 1·3).
/// 단축키는 호출자 몫이다(콘솔판은 즉시 마킹, 참여자판은 증상 대화상자를 띄운다).
/// </summary>
public sealed class CollectorHost : IDisposable
{
    public const string Version = "0.7";

    public CollectorHostOptions Options { get; }
    public RingBuffer Buffer { get; }
    public EventLogSource EventLog { get; }
    public SensorSource Sensors { get; }
    public ProcessListSource Processes { get; }
    public ResourceSource Resources { get; }
    public EtwKernelSource Etw { get; }
    public HungWindowSource? HungWindows { get; }
    public BrowserCrashReportSource? BrowserCrashReports { get; }
    public MinuteRollup Rollup { get; }
    public BlackBoxConfig Config { get; }
    public MarkService Marks { get; }
    public SnapshotStrategy Strategy { get; } = SnapshotStrategy.ForegroundPlusRecent;
    public DateTimeOffset StartedAt { get; private set; }
    public int ReplayedSinceBoot { get; private set; }

    /// <summary>소스별 시작 결과. 호출자가 단축키 상태 등을 덧붙일 수 있다.</summary>
    public List<SourceStatus> Statuses { get; } = new();

    private readonly ISignalSource[] _sources;
    private bool _started;

    public CollectorHost(CollectorHostOptions? options = null)
    {
        Options = options ?? new CollectorHostOptions();
        // 버퍼 보존 기간: T+post 시점 덤프에서 T-pre 이벤트가 밀려나지 않도록 pre+post+여유
        Buffer = new RingBuffer(Options.Pre + Options.Post + TimeSpan.FromSeconds(30));
        EventLog = new EventLogSource(Options.HardwareSignals);
        Sensors = new SensorSource(Options.HardwareSignals);
        // 모듈 스냅샷 전략: 2026-10-08 벤치 결과 ForegroundPlusRecent 확정 (NOTES.md "자동 감지 마킹" 절)
        Processes = new ProcessListSource(Strategy);
        Resources = new ResourceSource();
        Etw = new EtwKernelSource(Options.StripCommandLineArgs, Options.EtwSessionName);
        // 12/4: 응답 없는 창과 그 스레드의 대기 사슬 — 멈춘 프로그램이 "무엇을 기다렸나"는 멈춰 있는 동안에만 읽을 수 있다
        if (Options.WatchHungWindows) HungWindows = new HungWindowSource();
        // 12/4: 브라우저의 크래시 보고서 폴더 — 탭 · 창 크래시는 이벤트 로그에 남지 않는다
        if (Options.WatchBrowserCrashReports) BrowserCrashReports = new BrowserCrashReportSource();
        var sources = new List<ISignalSource> { EventLog, Sensors, Processes, Resources, Etw };
        if (HungWindows != null) sources.Add(HungWindows);
        if (BrowserCrashReports != null) sources.Add(BrowserCrashReports);
        _sources = sources.ToArray();
        Rollup = new MinuteRollup(TimeSpan.FromHours(24));
        Config = BlackBoxConfig.Load();
        var snapshotter = new StateSnapshotter(Sensors, Options.HardwareSignals);
        var writer = new DumpWriter(Options.DumpRoot, Options.Edition, Version);
        Marks = new MarkService(Buffer, snapshotter, writer, Options.Pre, Options.Post, Statuses, Config, Rollup);
    }

    public IReadOnlyList<ISignalSource> Sources => _sources;

    /// <summary>소스 시작 → 롤업 → 자동 감지 연결 → 부팅 재생. 소스 하나가 실패해도 나머지는 계속한다(CLAUDE.md 4).</summary>
    public void Start(Action<string>? log = null)
    {
        if (_started) return;
        _started = true;
        log ??= Console.WriteLine;
        StartedAt = DateTimeOffset.Now;

        if (Options.RaiseOwnPriority)
        {
            var prio = RaiseOwnPriority();
            Statuses.Add(prio);
            log($"[source] {Json.Serialize(prio)}");
        }

        foreach (var source in _sources)
        {
            source.OnSignal += Buffer.Append;
            SourceStatus status;
            try { status = source.Start(); }
            catch (Exception ex) { status = SourceStatus.Unavailable(source.Name, $"{ex.GetType().Name}: {ex.Message}"); }
            Statuses.Add(status);
            log($"[source] {Json.Serialize(status)}");
        }

        // v0.6: 24시간 분 단위 롤업 (메모리에만) — 덤프 시 60분 기울기 요약(resource_trends)으로 나간다
        Rollup.Start(() => Resources.Latest, () => Sensors.LatestGpu, () => Processes.LatestSummary, TimeSpan.FromMinutes(1));
        log($"[config] {Json.Serialize(new { testArtifacts = Config.TestArtifacts, denylist = Config.Denylist })}");

        // 자동 감지: 구독 중인 이벤트(= 전부 크래시/전원/디스플레이/WHEA 계열)는 수신 즉시 자동 마킹
        EventLog.OnTrigger += Marks.OnAutoTrigger;
        if (BrowserCrashReports != null) BrowserCrashReports.OnTrigger += Marks.OnAutoTrigger;
        if (Options.MarkOnCrashExitCodes) Etw.OnTrigger += Marks.OnAutoTrigger;

        if (Options.ReplaySinceBoot)
        {
            var dumped = DumpedRecordIds(Options.DumpRoot);
            ReplayedSinceBoot = EventLog.ReplaySinceBoot(dumped.Contains);
            log($"[boot] 이번 부팅 이후 기록 재생 {ReplayedSinceBoot}건 (41·BugCheck·WHEA{(Options.HardwareSignals ? " 전부·저장장치 오류" : "")}, 이미 덤프한 {dumped.Count}건 제외)");
        }
    }

    /// <summary>
    /// 수집기 '자기 프로세스'의 우선순위 등급을 보통 초과(AboveNormal)로 올린다 (2026-12-03). 다른 프로세스·시스템 설정은 건드리지 않는다.
    ///
    /// 왜: 블랙박스는 PC 가 굳었을 때 기록해야 하는데, 굳게 만든 프로그램과 같은 우선순위로는 그 순간에 CPU 를 얻지 못한다.
    /// 12/3 웹 사례(실험실 게스트, 코어 4개): Edge 158 의 한 탭이 코어마다 워커를 돌리자 그 스레드들이 우선순위 10(기본 8 + 올림)으로
    /// 돌았고, 옆에서 보통 우선순위로 돈 25ms 짜리 작업이 1.9~6.5초 걸렸다(70~260배). 같은 페이지를 Whale 5.41 로 열면
    /// 스레드는 8 이었고 같은 작업은 72~171ms 였다. 수집기는 평소 CPU 를 거의 쓰지 않으므로(표본 수집) 등급을 올려도
    /// 다른 프로그램에 주는 영향은 작다 — 작업 관리자가 높은 우선순위로 도는 것과 같은 이유다.
    /// 실패하면(권한·정책) 그 사실을 기록하고 그대로 계속한다. 이미 그 이상이면 내리지 않는다.
    /// </summary>
    private static SourceStatus RaiseOwnPriority()
    {
        try
        {
            using var me = Process.GetCurrentProcess();
            var before = me.PriorityClass;
            if (before is ProcessPriorityClass.AboveNormal or ProcessPriorityClass.High or ProcessPriorityClass.RealTime)
                return SourceStatus.Ok("priority", $"{before} (그대로 둠)");
            me.PriorityClass = ProcessPriorityClass.AboveNormal;
            me.Refresh();
            return SourceStatus.Ok("priority", $"{before} -> {me.PriorityClass}");
        }
        catch (Exception ex)
        {
            return SourceStatus.Unavailable("priority", $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// v0.6.1: 부팅 직후 기록(41·BugCheck·WHEA)은 수집기가 켜지기 전에 써져 실시간으로 못 받는다 → 이번 부팅 이후 기록을 한 번 재생.
    /// 이미 덤프한 레코드는 기존 dumps/*/meta.json 의 RecordId 로 거른다(읽기만).
    /// </summary>
    public static HashSet<long> DumpedRecordIds(string dumpRoot)
    {
        var ids = new HashSet<long>();
        try
        {
            if (Directory.Exists(dumpRoot))
                foreach (var meta in Directory.EnumerateFiles(dumpRoot, "meta.json", SearchOption.AllDirectories))
                    foreach (Match m in Regex.Matches(File.ReadAllText(meta), "\"RecordId\":\\s*(\\d+)"))
                        ids.Add(long.Parse(m.Groups[1].Value));
        }
        catch { /* 기존 덤프를 못 읽으면 중복 덤프가 생길 수 있을 뿐 — 수집은 계속 */ }
        return ids;
    }

    /// <summary>진행 중인 덤프를 기다린 뒤 소스를 멈춘다.</summary>
    public void Stop(TimeSpan drain)
    {
        if (!_started) return;
        _started = false;
        try { EventLog.OnTrigger -= Marks.OnAutoTrigger; } catch { }
        try { if (BrowserCrashReports != null) BrowserCrashReports.OnTrigger -= Marks.OnAutoTrigger; } catch { }
        try { if (Options.MarkOnCrashExitCodes) Etw.OnTrigger -= Marks.OnAutoTrigger; } catch { }
        Marks.Drain(drain);
        foreach (var source in _sources)
        {
            try { source.Stop(); source.Dispose(); } catch { }
        }
        try { Rollup.Dispose(); } catch { }
    }

    public void Dispose() => Stop(TimeSpan.FromSeconds(10));
}
