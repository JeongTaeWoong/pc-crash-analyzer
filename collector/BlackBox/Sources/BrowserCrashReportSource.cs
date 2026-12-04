using BlackBox.Core;

namespace BlackBox.Sources;

/// <summary>
/// 브라우저가 자기 폴더에 남기는 크래시 보고서를 지켜본다 (2026-12-04, 읽기만).
///
/// 탭이나 창이 죽어도 Windows 이벤트 로그에는 아무것도 남지 않는다 — 브라우저가 스스로 처리하기 때문이다(Crashpad · Firefox 의 crash reporter).
/// 그래서 수집기는 탭 크래시를 스스로 알아채지 못했고 사용자가 단축키로 표시해야 했다. 브라우저는 그때 자기 폴더에 보고서 파일을 하나 만든다
/// (12/3 스파이크 두 번, NOTES.md "크래시 보고서 폴더": Chrome · Edge 는 "보고서 보내기" 설정과 무관하게 생기고, 파일 시각이 프로세스 종료와 1초 안에서 맞았다).
///
/// 보는 것은 **파일의 수 · 크기 · 만들어진 시각뿐**이다. 파일을 열지 않고, 이름(무작위 GUID)도 적지 않는다(CLAUDE.md 6).
/// "지금 폴더에 무엇이 있나"가 아니라 "새 파일이 생겼다"는 순간만 적는다 — 시작할 때 이미 있던 파일은 사건이 아니다.
/// 판단하지 않는다: 새 파일이 생겼다는 사실을 버퍼에 적고 자동 표시를 청할 뿐, 무엇이 왜 죽었는지는 엔진의 몫이다.
///
/// 보지 못하는 것(스파이크에서 확인): 네이버 웨일은 탭 크래시에 보고서를 남기지 않았다 — 웨일은 지금처럼 종료 코드로만 남는다.
/// 미확인: 프로필 여럿 · 휴대용 설치의 폴더 위치, Firefox · Edge 의 그래픽 프로세스 크래시.
///
/// 2026-12-04 10시, 넓혔다(정태웅 결정 — docs/handoff.md 7절 12번): 세 브라우저 말고도 Crashpad 를 쓰는 프로그램(Chromium 브라우저 ·
/// Electron 프로그램 · WebView2)은 같은 모양의 폴더를 만든다. 이 PC 의 스파이크(12/4 10:50): 사용자 폴더 아래 16곳 — VS Code(보고서 5개) ·
/// Discord · G HUB · Riot 클라이언트 · WebView2 · Copilot 등. 그래서 사용자 폴더(AppData\Local · Roaming)의 두 단계 아래에서
/// "Crashpad\reports" 를 찾아 같이 본다(Temp 는 빼고, 10분마다 다시 찾는다). 찾은 폴더는 프로그램 이름을 모른다 — 폴더 이름을 적고
/// 대상 프로그램은 비운다. 기본 점수는 20(재 본 적이 없다 — 화면이 숨기는 등급). 같은 크래시는 보통 종료 코드 쪽(CrashExitCodes)도 같이 온다.
/// </summary>
public sealed class BrowserCrashReportSource : ISignalSource
{
    /// <param name="Measured">실험실에서 보고서가 생기는 것을 본 브라우저인가(Chrome · Edge · Firefox). 아니면 기본 점수 20.</param>
    public sealed record Folder(string Browser, string? ProcessName, string Path, bool Measured = true);
    public sealed record FileInfoLite(string Name, long Size, DateTime CreatedUtc);
    public sealed record NewReports(Folder Folder, int Count, long LargestBytes, DateTime EarliestCreatedUtc);

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RediscoverEvery = TimeSpan.FromMinutes(10);

    private readonly List<Folder> _folders;
    private readonly Func<IReadOnlyList<Folder>>? _discover;
    private DateTimeOffset _lastDiscover = DateTimeOffset.MinValue;
    private readonly Func<string, IReadOnlyList<FileInfoLite>?> _list;
    private readonly Dictionary<string, HashSet<string>> _known = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _cts;
    private Task? _loop;

    public string Name => "browser-crash-reports";

    public event Action<SignalEvent>? OnSignal;
    /// <summary>새 보고서가 생겼을 때 자동 표시를 청한다(브라우저 하나에 한 번).</summary>
    public event Action<EventLogTrigger>? OnTrigger;

    public BrowserCrashReportSource() : this(DefaultFolders(), ListDumps, DiscoverDefault) { }

    /// <summary>시험용: 폴더 목록과 "그 폴더의 파일 목록(없으면 null)"을 바꿔 끼운다. discover 가 있으면 10분마다 더 찾는다.</summary>
    public BrowserCrashReportSource(IReadOnlyList<Folder> folders, Func<string, IReadOnlyList<FileInfoLite>?> list, Func<IReadOnlyList<Folder>>? discover = null)
    {
        _folders = folders.ToList();
        _list = list;
        _discover = discover;
    }

    private static IReadOnlyList<Folder> DiscoverDefault() =>
        Discover(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));

    /// <summary>
    /// 사용자 폴더 두 곳의 두 단계 아래에서 Crashpad 의 보고서 폴더를 찾는다: &lt;프로그램&gt;\Crashpad\reports · &lt;프로그램&gt;\User Data\Crashpad\reports ·
    /// &lt;회사&gt;\&lt;프로그램&gt;\(User Data\)Crashpad\reports. Temp 는 뺀다(시험용 프로필이 드나든다). 이름은 그 폴더 이름(파일은 보지 않는다).
    /// </summary>
    public static IReadOnlyList<Folder> Discover(params string[] roots)
    {
        var found = new List<Folder>();
        foreach (var root in roots)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
            foreach (var d1 in SafeDirs(root))
            {
                if (string.Equals(System.IO.Path.GetFileName(d1), "Temp", StringComparison.OrdinalIgnoreCase)) continue;
                Check(d1, System.IO.Path.GetFileName(d1));
                foreach (var d2 in SafeDirs(d1)) Check(d2, System.IO.Path.GetFileName(d2));
            }
        }
        return found;

        void Check(string dir, string name)
        {
            // "<프로그램>\User Data" · "<프로그램>\Crashpad" 는 두 번째 단계에서 다시 걸린다 — 프로그램 폴더에서 이미 봤다
            if (name.Equals("User Data", StringComparison.OrdinalIgnoreCase) || name.Equals("Crashpad", StringComparison.OrdinalIgnoreCase)) return;
            foreach (var sub in new[] { @"Crashpad\reports", @"User Data\Crashpad\reports" })
            {
                string p = System.IO.Path.Combine(dir, sub);
                if (Directory.Exists(p) && !found.Any(f => string.Equals(f.Path, p, StringComparison.OrdinalIgnoreCase)))
                    found.Add(new Folder(name, null, p, Measured: false));
            }
        }
    }

    private static IEnumerable<string> SafeDirs(string dir)
    {
        try { return Directory.EnumerateDirectories(dir).ToList(); }
        catch { return Array.Empty<string>(); }   // 권한 · 연결 끊긴 폴더
    }

    /// <summary>새로 찾은 폴더를 더한다(이미 아는 경로는 건너뜀). 더할 때 그 폴더에 이미 있던 파일은 사건이 아니다.</summary>
    private int AddDiscovered()
    {
        if (_discover == null) return 0;
        int added = 0;
        foreach (var f in _discover())
        {
            if (_folders.Any(x => string.Equals(System.IO.Path.GetFullPath(x.Path), System.IO.Path.GetFullPath(f.Path), StringComparison.OrdinalIgnoreCase))) continue;
            _folders.Add(f);
            _known[f.Path] = new HashSet<string>((SafeList(f.Path) ?? Array.Empty<FileInfoLite>()).Select(x => x.Name), StringComparer.OrdinalIgnoreCase);
            added++;
        }
        _lastDiscover = DateTimeOffset.Now;
        return added;
    }

    /// <summary>12/3 스파이크에서 파일이 생기는 것을 본 폴더 셋. 현재 사용자의 프로필 아래다.</summary>
    public static IReadOnlyList<Folder> DefaultFolders()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return new[]
        {
            new Folder("chrome", "chrome.exe", System.IO.Path.Combine(local, @"Google\Chrome\User Data\Crashpad\reports")),
            new Folder("edge", "msedge.exe", System.IO.Path.Combine(local, @"Microsoft\Edge\User Data\Crashpad\reports")),
            new Folder("firefox", "firefox.exe", System.IO.Path.Combine(roaming, @"Mozilla\Firefox\Crash Reports\pending")),
            // 12/4 10시 넓힘: 같은 구조의 Chromium 브라우저 — 폴더 위치는 Chrome 과 같은 모양(재 본 적은 없다)
            new Folder("brave", "brave.exe", System.IO.Path.Combine(local, @"BraveSoftware\Brave-Browser\User Data\Crashpad\reports"), Measured: false),
            new Folder("vivaldi", "vivaldi.exe", System.IO.Path.Combine(local, @"Vivaldi\User Data\Crashpad\reports"), Measured: false),
        };
    }

    /// <summary>폴더의 *.dmp 목록(이름 · 크기 · 만든 시각). 폴더가 없으면 null — 크래시가 한 번도 없던 PC 에는 폴더 자체가 없다.</summary>
    private static IReadOnlyList<FileInfoLite>? ListDumps(string path)
    {
        var dir = new DirectoryInfo(path);
        if (!dir.Exists) return null;
        var list = new List<FileInfoLite>();
        foreach (var f in dir.EnumerateFiles("*.dmp", SearchOption.TopDirectoryOnly))
        {
            try { list.Add(new FileInfoLite(f.Name, f.Length, f.CreationTimeUtc)); }
            catch { /* 방금 지워진 파일 */ }
        }
        return list;
    }

    public SourceStatus Start()
    {
        try
        {
            int present = 0, files = 0, fixedCount = _folders.Count;
            foreach (var f in _folders)
            {
                var now = SafeList(f.Path);
                _known[f.Path] = new HashSet<string>((now ?? Array.Empty<FileInfoLite>()).Select(x => x.Name), StringComparer.OrdinalIgnoreCase);
                if (now != null) { present++; files += now.Count; }
            }
            int discovered = AddDiscovered();
            foreach (var f in _folders.Skip(fixedCount)) files += _known[f.Path].Count;
            _cts = new CancellationTokenSource();
            _loop = Task.Run(() => LoopAsync(_cts.Token));
            // 찾은 폴더의 이름(설치된 프로그램)은 상태 줄에 적지 않는다 — 수만 적는다. 새 보고서가 생길 때만 그 폴더 이름이 기록에 남는다
            return SourceStatus.Ok(Name, $"interval={Interval.TotalSeconds:0}s, 정해 둔 폴더 {fixedCount}곳 중 {present}곳 있음 + 찾은 Crashpad 폴더 {discovered}곳(10분마다 다시 찾음), 시작할 때 있던 보고서 {files}개(사건으로 치지 않음)");
        }
        catch (Exception ex)
        {
            return SourceStatus.Unavailable(Name, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        try
        {
            using var timer = new PeriodicTimer(Interval);
            while (await timer.WaitForNextTickAsync(ct))
            {
                try
                {
                    if (_discover != null && DateTimeOffset.Now - _lastDiscover > RediscoverEvery) AddDiscovered();
                    Poll(DateTimeOffset.Now);
                }
                catch (Exception ex) { OnSignal?.Invoke(SignalEvent.Create(Name, new { status = "unavailable", reason = $"{ex.GetType().Name}: {ex.Message}" })); }
            }
        }
        catch (OperationCanceledException) { }
    }

    private IReadOnlyList<FileInfoLite>? SafeList(string path)
    {
        try { return _list(path); }
        catch { return null; }   // 권한 · 잠금: 이번에는 못 본 것으로 둔다(다음 차례에 다시 본다)
    }

    /// <summary>한 번 훑는다. 새로 생긴 것을 버퍼에 적고 자동 표시를 청한다. 시험에서 직접 부른다.</summary>
    public IReadOnlyList<NewReports> Poll(DateTimeOffset now)
    {
        var found = new List<NewReports>();
        foreach (var f in _folders.ToList())
        {
            var listing = SafeList(f.Path);
            if (listing == null) continue;
            if (!_known.TryGetValue(f.Path, out var known)) _known[f.Path] = known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var fresh = Diff(known, listing);
            if (fresh.Count == 0) continue;
            foreach (var x in fresh) known.Add(x.Name);
            var n = new NewReports(f, fresh.Count, fresh.Max(x => x.Size), fresh.Min(x => x.CreatedUtc));
            found.Add(n);
            var created = new DateTimeOffset(DateTime.SpecifyKind(n.EarliestCreatedUtc, DateTimeKind.Utc)).ToLocalTime();
            OnSignal?.Invoke(SignalEvent.Create(Name, new
            {
                ev = "new-report", browser = f.Browser, process = f.ProcessName, count = n.Count,
                largestKb = (int)Math.Round(n.LargestBytes / 1024.0), createdAt = created,
            }));
            OnTrigger?.Invoke(ToTrigger(n, now, created));
        }
        return found;
    }

    /// <summary>이미 본 이름에 없는 파일들.</summary>
    public static IReadOnlyList<FileInfoLite> Diff(IReadOnlySet<string> known, IReadOnlyList<FileInfoLite> listing) =>
        listing.Where(x => !known.Contains(x.Name)).ToList();

    public const string TriggerKind = "crash-browser-report";

    /// <summary>자동 표시용 기록. 이벤트 로그의 것과 같은 길(MarkService.OnAutoTrigger)을 지난다 — 같은 대상 1시간 상한 · 직전 표시와 병합이 그대로 적용된다.</summary>
    public static EventLogTrigger ToTrigger(NewReports n, DateTimeOffset now, DateTimeOffset created) =>
        new(now, "browser-crash-reports", 0, "browser crash report folder", created,
            $"{n.Folder.Browser} 의 크래시 보고서 폴더에 새 보고서 {n.Count}개(가장 큰 것 {Math.Round(n.LargestBytes / 1024.0):0} KB). 파일은 열지 않았습니다.",
            n.Folder.ProcessName, null, null, TriggerKind, null, null, null, null,
            n.Folder.Measured
                ? new TriggerClass(TriggerKind, "app_crash", "single_app", 30, "브라우저가 자기 폴더에 크래시 보고서를 남겼다")
                : new TriggerClass(TriggerKind, "app_crash", n.Folder.ProcessName != null ? "single_app" : "unknown", 20,
                    "Crashpad 를 쓰는 프로그램이 자기 폴더에 크래시 보고서를 남겼다(폴더: " + n.Folder.Browser + ")"));

    public void Stop()
    {
        _cts?.Cancel();
        try { _loop?.Wait(2000); } catch { }
    }

    public void Dispose() => Stop();
}
