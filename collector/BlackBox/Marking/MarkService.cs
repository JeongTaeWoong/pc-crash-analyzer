using System.Text.Json;
using BlackBox.Core;
using BlackBox.Sources;

namespace BlackBox.Marking;

/// <summary>덤프 1건 완료 알림. 참여자판이 전송 대기열에 넣고 알림을 띄운다 — 수집기 자신은 업로드하지 않는다(CLAUDE.md 1).</summary>
public sealed record DumpRecord(string Dir, string Kind, DateTimeOffset MarkTime, bool Auto, string? ProcessName,
    int? Score, string? Tier, string? Symptom, string? Target, string? IncidentRole = null);

/// <summary>
/// 마킹 처리: T 시점에 상태 스냅샷을 뜨기 시작하고, T+post까지 수집을 계속한 뒤
/// 버퍼의 [T-pre, T+post] 구간과 스냅샷을 덤프한다.
/// 자동 트리거는 (1) denylist, (2) WER 후속 보고 중복 제거(1001↔1000, hang-1001↔1002, 180초),
/// (3) 쿨다운(10초) 병합을 거친다. 덤프 시 유의성 점수를 계산해 meta·엔진 스냅샷에 넣는다 — 낮은 점수도 덤프는 남긴다(2026-10-28 결정: 숨기기).
/// </summary>
public sealed class MarkService
{
    private static readonly TimeSpan AutoCooldown = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan DedupeWindow = TimeSpan.FromSeconds(180);
    /// <summary>
    /// 같은 대상(프로그램 이름, 없으면 종류)의 자동 덤프는 1시간에 6건까지. 크래시 반복(10초마다 재시작·크래시)이
    /// 하루 수천 개 덤프로 디스크·전송을 채우는 것을 막는다(10/29 검토 지적). 넘친 것은 트리거 줄에 suppressed 로 남는다.
    /// </summary>
    public const int AutoPerTargetPerHour = 6;

    /// <summary>
    /// 1시간 상한에서 빼 둔 대상(2026-12-06 — 반복 시연의 스테이션). 사용자가 같은 프로그램을 일부러 되풀이해 꺼뜨리는 동안에는
    /// 그 프로그램의 자동 덤프를 6건에서 끊지 않는다(끊으면 7바퀴째부터 수집기가 꺼짐을 보고도 기록하지 않는다).
    /// 표준 입력의 "repeat-ok 프로그램이름" 으로만 들어온다 — 설정 파일이나 수집기의 판단으로는 빠지지 않고, 수집기를 다시 켜면 비워진다.
    /// 중복 제거(WER 후속 보고) · 쿨다운 병합 · denylist 는 그대로 적용된다.
    /// </summary>
    private readonly HashSet<string> _noHourlyLimit = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>이 프로그램을 1시간 상한에서 뺀다. 처음 빼는 것이면 true. 이름이 비었으면 아무것도 하지 않는다.</summary>
    public bool AllowRepeats(string? processName)
    {
        var name = processName?.Trim();
        if (string.IsNullOrEmpty(name)) return false;
        if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name += ".exe";
        bool added;
        lock (_lock) added = _noHourlyLimit.Add(name);
        if (added)
            Console.WriteLine($"[config] {Json.Serialize(new { at = DateTimeOffset.Now, repeatOk = name, note = $"이 프로그램의 자동 덤프는 1시간 {AutoPerTargetPerHour}건 상한에서 뺀다(사용자가 일부러 되풀이 — 수집기를 다시 켜면 풀린다)" })}");
        return added;
    }

    private readonly RingBuffer _buffer;
    private readonly StateSnapshotter _snapshotter;
    private readonly DumpWriter _writer;
    private readonly TimeSpan _pre;
    private readonly TimeSpan _post;
    private readonly IReadOnlyList<SourceStatus> _statuses;
    private readonly BlackBoxConfig _config;
    private readonly MinuteRollup? _rollup;
    private readonly object _lock = new();
    private readonly List<Task> _pending = new();
    private readonly Dictionary<string, (string Kind, DateTimeOffset At)> _recentByProcess = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<DateTimeOffset>> _autoByTarget = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset _lastAutoMark = DateTimeOffset.MinValue;
    private List<EventLogTrigger>? _mergeTarget;

    /// <summary>
    /// 같은 사건으로 볼 표시의 간격(2026-12-04 정태웅 결정 — docs/handoff.md 7절 19번). 사용자의 표시와 자동 표시가 이 안에 같이 오면
    /// <b>둘 다 덤프로 남기고</b>(사용자가 느낀 문제는 수집기가 본 것과 다를 수 있다) 서로를 덤프의 related_marks 에 적는다.
    /// 사용자의 표시가 먼저다: 자동 덤프에는 incident_role "auto_with_user_mark" 를 적어 화면이 사용자의 기록을 먼저 열게 한다.
    /// 판단은 없다 — 시각이 가깝다는 것만 적는다(같은 프로그램인지는 읽는 쪽이 본다).
    /// </summary>
    public static readonly TimeSpan RelatedMarkWindow = TimeSpan.FromSeconds(60);
    private sealed class MarkEntry
    {
        public DateTimeOffset At;
        public string Kind = "";
        public bool UserMark;
        public string? Process;
        public string? Symptom;
    }
    private readonly List<MarkEntry> _recentMarks = new();

    /// <summary>덤프를 디스크에 다 쓴 직후(작업 스레드에서) 호출된다. 처리기 예외는 삼킨다.</summary>
    public event Action<DumpRecord>? DumpWritten;

    public MarkService(RingBuffer buffer, StateSnapshotter snapshotter, DumpWriter writer,
        TimeSpan pre, TimeSpan post, IReadOnlyList<SourceStatus> statuses, BlackBoxConfig config, MinuteRollup? rollup = null)
    {
        _rollup = rollup;
        _buffer = buffer;
        _snapshotter = snapshotter;
        _writer = writer;
        _pre = pre;
        _post = post;
        _statuses = statuses;
        _config = config;
    }

    public void MarkManual(string via) =>
        StartMark("manual", new { type = "manual", via }, null, null, null, null);

    /// <summary>
    /// 증상·대상을 지정한 수동 마킹 (콘솔 `m slow blender`, 이후 UI 증상 대화상자가 같은 경로를 쓴다).
    /// 대상이 있으면 롤업 초점·마지막 모듈 목록을 그 프로그램 이름으로 잡는다 — 전경(콘솔 창)이 초점이 되는 문제(10/29) 해결.
    /// </summary>
    public void MarkManual(string via, ManualMark manual, int? fgPidHint = null)
    {
        var m = NormalizeManual(manual);
        StartMark("manual", new { type = "manual", via, symptom = m.Symptom, target = m.Target, memo = m.Memo }, null, null, m.Target, null, m, fgPidHint);
    }

    /// <summary>
    /// 증상 대화상자용 마킹(참여자판): 마킹 시각·전경 PID 는 지금 고정하고, 증상·대상·메모는 대화상자 답을 덤프 직전까지 기다린다.
    /// 버퍼 구간은 T+post 에 먼저 잘라 두므로 답이 늦어도 T-pre 이벤트가 밀려나지 않는다. maxWait(마킹 기준) 안에 답이 없으면 증상 없이 덤프한다.
    /// </summary>
    public DateTimeOffset MarkManualDeferred(string via, int? fgPidHint, Task<ManualMark?> details, TimeSpan maxWait) =>
        StartMark("manual", new { type = "manual", via }, null, null, null, null, null, fgPidHint, details, maxWait, via);

    /// <summary>대상 이름에 .exe 를 붙이고, 알려진 증상만 남기고, 메모는 제어 문자를 지워 300자로 자른다.</summary>
    public static ManualMark NormalizeManual(ManualMark m)
    {
        string? target = m.Target?.Trim() is { Length: > 0 } t
            ? (t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? t : t + ".exe")
            : null;
        string? symptom = m.Symptom?.Trim() is { Length: > 0 } sy && ManualMark.KnownSymptoms.Contains(sy, StringComparer.OrdinalIgnoreCase)
            ? sy.ToLowerInvariant()
            : null;
        string? memo = null;
        if (m.Memo != null)
        {
            var chars = m.Memo.Where(c => !char.IsControl(c) || c == ' ').ToArray();
            var s = new string(chars).Trim();
            if (s.Length > 300) s = s[..300];
            memo = s.Length > 0 ? s : null;
        }
        return new ManualMark(symptom, target, memo);
    }

    public void OnAutoTrigger(EventLogTrigger t)
    {
        if (_config.IsDenied(t.ProcessName))
        {
            Console.WriteLine($"[trigger] {Json.Serialize(new { receivedAt = t.ReceivedAt, kind = t.Kind, processName = t.ProcessName, suppressed = true, reason = "denylist" })}");
            return;
        }

        List<EventLogTrigger> merged;
        lock (_lock)
        {
            var now = DateTimeOffset.Now;

            // WER 후속 보고(1001)는 같은 프로그램의 1000/1002가 직전에 있었으면 같은 사건 — 별도 덤프를 만들지 않는다
            if (t.ProcessName != null && _recentByProcess.TryGetValue(t.ProcessName, out var r) && now - r.At < DedupeWindow)
            {
                bool dup = (t.Kind == "crash-1001" && r.Kind == "crash-1000") || (t.Kind == "hang-1001" && r.Kind == "hang-1002");
                // 12/4: 브라우저의 크래시는 표지가 둘 온다 — 프로세스의 종료 코드와 보고서 파일(5초마다 봄). 어느 쪽이 먼저 올지는 정해져 있지 않다
                // (게스트 12/4 07시: Chrome 은 보고서가 13밀리초 먼저, Edge 의 메모리 부족 탭은 보고서가 5초 먼저, Firefox 는 종료 코드가 1초 먼저).
                // 종류가 다른 두 표지가 같은 프로그램에서 이어 오면 순서와 상관없이 같은 사건이다: 직전 표시가 아직 모으는 중이면 거기에 적어 두고
                // (덤프의 mergedWithinCooldown 에 남는다), 아니면 덤프를 또 만들지 않는다. 어느 쪽이든 1시간 상한에는 한 번만 센다.
                if (!dup && IsSelfHandledCrashKind(t.Kind) && IsSelfHandledCrashKind(r.Kind) && t.Kind != r.Kind)
                {
                    bool joined = now - _lastAutoMark < AutoCooldown && _mergeTarget != null;
                    if (joined) _mergeTarget!.Add(t);
                    Console.WriteLine($"[trigger] {Json.Serialize(new { receivedAt = t.ReceivedAt, kind = t.Kind, processName = t.ProcessName, suppressed = true, reason = joined ? $"같은 프로그램의 {r.Kind}와 같은 사건 — 직전 마킹에 병합" : $"같은 프로그램의 {r.Kind}와 같은 사건 — 덤프 생략" })}");
                    return;
                }
                if (dup)
                {
                    Console.WriteLine($"[trigger] {Json.Serialize(new { receivedAt = t.ReceivedAt, kind = t.Kind, id = t.EventId, werEventType = t.WerEventType, processName = t.ProcessName, suppressed = true, reason = $"같은 프로그램의 {r.Kind}와 중복(WER 후속 보고)" })}");
                    return;
                }
            }
            if ((t.Kind is "crash-1000" or "hang-1002" || IsSelfHandledCrashKind(t.Kind)) && t.ProcessName != null)
                _recentByProcess[t.ProcessName] = (t.Kind, now);

            var targetKey = t.ProcessName ?? t.Kind;
            if (!_autoByTarget.TryGetValue(targetKey, out var times)) _autoByTarget[targetKey] = times = new List<DateTimeOffset>();
            times.RemoveAll(x => now - x > TimeSpan.FromHours(1));
            if (times.Count >= AutoPerTargetPerHour && !_noHourlyLimit.Contains(targetKey))
            {
                Console.WriteLine($"[trigger] {Json.Serialize(new { receivedAt = t.ReceivedAt, kind = t.Kind, processName = t.ProcessName, suppressed = true, reason = $"같은 대상 1시간 {AutoPerTargetPerHour}건 초과(반복 크래시) — 덤프 생략" })}");
                return;
            }
            times.Add(now);

            if (now - _lastAutoMark < AutoCooldown && _mergeTarget != null)
            {
                _mergeTarget.Add(t);
                Console.WriteLine($"[trigger] {Json.Serialize(new { receivedAt = t.ReceivedAt, kind = t.Kind, id = t.EventId, suppressed = true, reason = "쿨다운 내 — 직전 마킹에 병합" })}");
                return;
            }
            _lastAutoMark = now;
            merged = new List<EventLogTrigger>();
            _mergeTarget = merged;
        }

        Console.WriteLine($"[trigger] {Json.Serialize(new { receivedAt = t.ReceivedAt, kind = t.Kind, log = t.Log, id = t.EventId, werEventType = t.WerEventType, processName = t.ProcessName, pid = t.Pid, exceptionCode = t.ExceptionCode, note = t.Class.Note })}");
        StartMark(t.Kind, t, t, t.Pid, t.ProcessName, merged);
    }

    /// <summary>
    /// 이 표시 앞뒤 <see cref="RelatedMarkWindow"/> 안의 다른 표시(덤프를 쓰는 지금까지 들어온 것). 뒤에 온 표시는 아직 덤프가 없을 수 있다 —
    /// 그 덤프 쪽이 이 표시를 적는다. role: 사용자의 표시 = "user_mark", 사용자의 표시가 곁에 있는 자동 표시 = "auto_with_user_mark".
    /// </summary>
    private (List<Dictionary<string, object?>> Related, string? Role) RelatedMarks(MarkEntry self)
    {
        var list = new List<Dictionary<string, object?>>();
        bool userNearby = false;
        lock (_lock)
        {
            foreach (var x in _recentMarks)
            {
                if (ReferenceEquals(x, self)) continue;
                var gap = x.At - self.At;
                if (gap.Duration() > RelatedMarkWindow) continue;
                userNearby |= x.UserMark;
                list.Add(new Dictionary<string, object?>
                {
                    ["kind"] = x.Kind,
                    ["user_mark"] = x.UserMark,
                    ["process"] = x.Process,
                    ["symptom"] = x.Symptom,
                    ["sec_from_this_mark"] = Math.Round(gap.TotalSeconds, 1),
                    ["dump"] = $"{x.At:yyyyMMdd-HHmmss}-{x.Kind}",
                });
            }
        }
        list.Sort((a, c) => ((double)a["sec_from_this_mark"]!).CompareTo((double)c["sec_from_this_mark"]!));
        string? role = list.Count == 0 ? null : self.UserMark ? "user_mark" : userNearby ? "auto_with_user_mark" : null;
        return (list, role);
    }

    /// <summary>Windows 이벤트 없이 프로그램이 스스로 처리한 크래시의 두 표지: 프로세스의 종료 코드, 브라우저의 보고서 파일.</summary>
    private static bool IsSelfHandledCrashKind(string kind) =>
        kind == CrashExitCodes.TriggerKind || kind == BlackBox.Sources.BrowserCrashReportSource.TriggerKind;

    private DateTimeOffset StartMark(string kind, object trigger, EventLogTrigger? autoTrigger, int? crashPid, string? crashProcessName, List<EventLogTrigger>? mergedTriggers,
        ManualMark? manual = null, int? fgPidHint = null, Task<ManualMark?>? lateDetails = null, TimeSpan? lateWait = null, string? via = null)
    {
        var markTime = DateTimeOffset.Now;
        Console.WriteLine($"[mark] {markTime:HH:mm:ss.fff} kind={kind} — {_post.TotalSeconds:0}초 후 덤프 예정");
        var self = new MarkEntry { At = markTime, Kind = kind, UserMark = autoTrigger == null, Process = crashProcessName ?? manual?.Target, Symptom = manual?.Symptom };
        lock (_lock)
        {
            _recentMarks.RemoveAll(x => markTime - x.At > TimeSpan.FromMinutes(10));
            _recentMarks.Add(self);
        }

        var task = Task.Run(async () =>
        {
            try
            {
                // 마킹 "시점"의 상태를 담아야 하므로 스냅샷은 지금 시작, post 대기와 병행
                var snapshotTask = Task.Run(() => _snapshotter.Capture(fgPidHint));
                await Task.Delay(_post);

                var from = markTime - _pre;
                var to = markTime + _post;
                // 대화상자 답을 기다리기 전에 구간을 잘라 둔다 — 버퍼 보존(pre+post+30초)을 넘겨 T-pre 가 밀려나지 않게
                var events = _buffer.Snapshot(from, to);

                if (lateDetails != null)
                {
                    var remaining = markTime + (lateWait ?? _post) - DateTimeOffset.Now;
                    if (!lateDetails.IsCompleted && remaining > TimeSpan.Zero)
                        await Task.WhenAny(lateDetails, Task.Delay(remaining));
                    ManualMark? answer = lateDetails.IsCompletedSuccessfully ? lateDetails.Result : null;
                    manual = answer is null ? null : NormalizeManual(answer);
                    crashProcessName = manual?.Target;
                    lock (_lock) { self.Process = manual?.Target; self.Symptom = manual?.Symptom; }
                    trigger = new { type = "manual", via, symptom = manual?.Symptom, target = manual?.Target, memo = manual?.Memo, answered = answer != null };
                }

                var snapResult = await snapshotTask;
                var snapshot = snapResult.Json;
                snapshot["etwImageLoadTopPids"] = TopImageLoadPids(events);
                if (manual != null)
                    snapshot["userReport"] = new { symptom = manual.Symptom, target = manual.Target, memo = manual.Memo };

                List<string>? crashModulePaths = null;
                if (crashPid.HasValue || crashProcessName != null)
                {
                    var found = FindLastModules(events, markTime, crashPid, crashProcessName);
                    snapshot["crashProcessLastModules"] = found.Dump;
                    crashModulePaths = found.Paths;
                }

                // 24시간 분 단위 롤업(느려짐 추세) — 크래시 프로세스를 초점으로, 없으면(수동 마킹) 마킹 시점 전경 프로세스
                object? resourceTrends = null;
                if (_rollup != null)
                {
                    try
                    {
                        // 초점: 크래시 PID > 지정 대상 이름 > 마킹 시점 전경 PID
                        int? focusPid = crashPid;
                        if (focusPid == null && crashProcessName == null && snapResult.ForegroundPid > 0) focusPid = snapResult.ForegroundPid;
                        var export = _rollup.Export(markTime, focusPid, crashProcessName);
                        snapshot["rollup24h"] = export.Full;
                        resourceTrends = export.Trends;
                    }
                    catch (Exception ex)
                    {
                        // 롤업 요약 실패가 덤프 전체를 잃게 하면 안 된다 (CLAUDE.md 4)
                        snapshot["rollup24h"] = new { status = "unavailable", reason = $"{ex.GetType().Name}: {ex.Message}" };
                    }
                }

                SignificanceResult? significance = null;
                if (autoTrigger != null)
                {
                    significance = ComputeSignificance(autoTrigger, events, markTime);
                    snapshot["significance"] = new { significance.Score, significance.Tier, significance.Tags, significance.Factors };
                }

                // 병합 목록은 OnAutoTrigger 가 쿨다운 동안 잠금 안에서 덧붙인다 — 같은 잠금으로 복사해 쓴다
                List<EventLogTrigger>? mergedCopy;
                lock (_lock) mergedCopy = mergedTriggers?.ToList();
                object triggerObj = mergedCopy is { Count: > 0 }
                    ? new { primary = trigger, mergedWithinCooldown = mergedCopy }
                    : trigger;

                var engineSnapshot = EngineSnapshotBuilder.Build(markTime, kind, autoTrigger, events, snapResult.Facts, crashModulePaths, significance, resourceTrends, manual, mergedCopy,
                    LiveProcessDetails.Query);
                var (related, role) = RelatedMarks(self);
                if (related.Count > 0 && engineSnapshot is Dictionary<string, object?> es)
                {
                    es["related_marks"] = related;
                    if (role != null) es["incident_role"] = role;
                }
                var dir = _writer.Write(markTime, kind, triggerObj, from, to, events, snapshot, engineSnapshot, significance, _buffer.Stats, _statuses);
                Console.WriteLine($"[dump] {Json.Serialize(new { dir, completedAt = DateTimeOffset.Now, kind, events = events.Count, significance = significance?.Score, tier = significance?.Tier, related = related.Count > 0 ? related.Count : (int?)null, incidentRole = role })}");
                try
                {
                    DumpWritten?.Invoke(new DumpRecord(dir, kind, markTime, autoTrigger != null, autoTrigger?.ProcessName ?? manual?.Target,
                        significance?.Score, significance?.Tier, manual?.Symptom, manual?.Target, role));
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[dump-notify-error] {ex.GetType().Name}: {ex.Message}");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[dump-error] {ex.GetType().Name}: {ex.Message}");
            }
        });

        lock (_lock) { _pending.Add(task); _pending.RemoveAll(x => x.IsCompleted); }
        return markTime;
    }

    /// <summary>
    /// 유의성 점수 입력을 버퍼에서 모은다: 사용자 대면(창 보유/전경), 수명(ETW processStart 또는 스냅샷 최초 관측),
    /// 7일 내 재발(이벤트 로그 조회), 오류 모듈 경로·예외 코드(트리거), 테스트 아티팩트(설정).
    /// </summary>
    private SignificanceResult ComputeSignificance(EventLogTrigger t, IReadOnlyList<SignalEvent> events, DateTimeOffset markTime)
    {
        bool? userFacing = null;
        double? lifetime = null;
        var crashAt = t.EventTime ?? t.ReceivedAt;

        if (t.Pid is { } pid)
        {
            DateTimeOffset? firstSeen = null;
            DateTimeOffset? etwStart = null;
            foreach (var e in events)
            {
                if (e.Timestamp > markTime) continue;
                try
                {
                    if (e.Source == "processes")
                    {
                        using var doc = JsonDocument.Parse(e.PayloadJson);
                        var root = doc.RootElement;
                        int fg = root.TryGetProperty("fgPid", out var f) ? f.GetInt32() : -1;
                        if (!root.TryGetProperty("processes", out var arr)) continue;
                        foreach (var p in arr.EnumerateArray())
                        {
                            if (p.GetProperty("pid").GetInt32() != pid) continue;
                            firstSeen ??= e.Timestamp;
                            bool win = p.TryGetProperty("win", out var w) && w.GetBoolean();
                            if (win || fg == pid) userFacing = true;
                            else userFacing ??= false;
                        }
                    }
                    else if (e.Source == "etw-kernel")
                    {
                        using var doc = JsonDocument.Parse(e.PayloadJson);
                        var r = doc.RootElement;
                        if (r.GetProperty("ev").GetString() == "processStart" && r.GetProperty("pid").GetInt32() == pid)
                            etwStart = e.Timestamp;
                    }
                }
                catch { /* 형식이 다른 이벤트는 건너뛴다 */ }
            }

            if (etwStart is { } s) lifetime = (crashAt - s).TotalSeconds;
            else if (firstSeen is { } fs && (crashAt - fs).TotalSeconds > 30) lifetime = (crashAt - fs).TotalSeconds; // 하한만 알 때는 30초 초과만 인정
        }

        int recurrence = 0;
        if (t.Kind == "crash-1000" && t.ProcessName != null)
            // 읽지 못하면(null) 재발 없음으로 센다 — 점수는 정렬 · 숨김 힌트라 모르는 것을 올려 세지 않는다
            recurrence = EventLogSource.CountRecentCrashes(t.ProcessName, TimeSpan.FromDays(7)) is { } n ? Math.Max(0, n - 1) : 0;

        // 12/4 07시: 브라우저 프로세스의 종료 코드는 WER 기록의 예외 코드와 같은 자리에 실려 오지만 점수에는 쓰지 않는다.
        // Firefox 의 탭과 Chrome · Edge 의 창은 크래시 때 스스로 0x80000003 으로 끝낸다 — WER 기록에서는 그 코드를 "디버그 중단점"으로 보고 10점을 깎는다.
        // 그대로 두면 같은 사건의 등급이 어느 표지가 먼저 왔느냐로 갈린다(게스트 07:12 — Firefox 탭 크래시: 종료 코드가 먼저 와 20점 hidden,
        // 보고서 파일이 먼저였으면 30점 minor). 두 표지 모두 기본 점수만으로 센다.
        string? exceptionCode = t.Kind == CrashExitCodes.TriggerKind ? null : t.ExceptionCode;

        return SignificanceScorer.Compute(new SignificanceInput(
            t.Class.BaseScore, userFacing, t.FaultingModule, t.FaultingModulePath, lifetime, recurrence,
            exceptionCode, _config.IsTestArtifact(t.ProcessName)));
    }

    /// <summary>
    /// 대상 프로세스의 모듈 목록 찾기. 재료는 둘이고 둘 다 이미 버퍼에 있다 — 여기서는 고르고 합치기만 한다(판단 없음).
    ///   (가) ETW ImageLoad 누적 (관리자). 그 PID 가 덤프 창 안에서 시작됐다면 처음부터의 전체 목록이다 — 수명이 짧은 프로세스도 잡힌다.
    ///   (나) 주기 프로세스 스냅샷(10초 틱의 Toolhelp 열거). 창보다 먼저 시작된 프로세스의 전체 목록은 여기에만 있다.
    /// 순서:
    ///   1. PID 를 알고 그 PID 의 시작이 창 안에 있으면 (가) 그대로 (예전과 같다).
    ///   2. 그 밖에는 (나)에서 찾고(PID 일치 우선, 없으면 이름), **같은 PID 에 그 스냅샷 뒤로 올라온** (가)를 덧붙인다 (2026-12-04 추가).
    ///   3. (나)에 없으면 (가)만, 둘 다 없으면 unavailable (예전과 같다).
    /// 2 를 더한 이유 — 본 것(12/4, 실험실): 멈춤 기록(트리거에 PID 가 없다 → 예전에는 (나)만 썼다) 11건 중 4건의 목록이 30개 중 6개였다.
    ///   멈춘 프로그램이 10초쯤만 살아서 그것을 본 틱이 하나뿐이었고, 그 틱이 시작 0.3~1.1초 뒤(아직 DLL 을 올리는 중)였다.
    ///   같은 기록의 ETW 로드 이벤트에는 30개가 다 있었다.
    /// 코드로만 확인한 것(실험실 기록에는 없다): PID 를 아는 크래시라도 프로세스가 창보다 먼저 시작됐으면 (가)에는 최근에 올라온
    ///   DLL 몇 개만 있다. 예전에는 그것이 목록 전체가 됐다(본체 실행 파일도 빠진다). 이제 (나)의 목록에 덧붙는다.
    /// 덧붙이는 범위를 좁게 둔 이유 (같은 날 저장된 기록 218건에 재생해 보고 정함):
    ///   - **스냅샷 뒤에 받은 로드만**(ETW 이벤트의 시각은 받은 시각이라 1~3초 늦다 — 5초의 여유를 둔다). 스냅샷 시점의 목록은
    ///     스냅샷이 정확하다. 그 전에 올라왔다 내려간 모듈(Edge 의 HEVC 디코더)을 다시 끌어오지 않는다.
    ///   - **파일 이름이 이미 목록에 있으면 넣지 않는다.** ETW 와 Toolhelp 가 같은 파일을 다른 경로로 적는 일이 있다 — Edge 와
    ///     WebView2 는 하드링크라, 스냅샷의 `…\Edge\Application\157…\msedge.dll` 이 ETW 에는 `…\EdgeWebView\Application\157…\msedge.dll` 로 온다.
    /// </summary>
    public static (object Dump, List<string>? Paths) FindLastModules(IReadOnlyList<SignalEvent> events, DateTimeOffset markTime, int? pid, string? processName)
    {
        var etw = pid.HasValue ? AccumulateEtwImageLoads(events, markTime, pid.Value) : null;
        if (etw is { StartedAt: not null }) return EtwOnly(etw);

        var snap = FindLastModulesFromSnapshots(events, markTime, pid, processName);
        if (snap == null)
        {
            if (etw != null) return EtwOnly(etw);
            return (new
            {
                status = "unavailable",
                reason = "버퍼의 모듈 스냅샷에서 크래시 프로세스를 찾지 못함 (프로세스 수명이 스냅샷 주기보다 짧았거나 열거 대상에서 제외됨)",
                pid,
                processName,
            }, null);
        }

        // 스냅샷이 가리킨 바로 그 PID 의 ETW 로드만 합친다. PID 를 아는데 스냅샷은 이름만 같은 다른 프로세스라면 예전처럼 한쪽만 낸다.
        if (pid.HasValue && snap.Pid != pid.Value)
            return etw != null ? EtwOnly(etw) : SnapshotOnly(snap);
        etw ??= AccumulateEtwImageLoads(events, markTime, snap.Pid);
        if (etw == null || LooksLikeAnotherProcess(etw, snap))
            return SnapshotOnly(snap);

        var merged = new List<string>(snap.Modules);
        var names = new HashSet<string>(snap.Modules.Select(FileNameOf), StringComparer.OrdinalIgnoreCase);
        var after = snap.At - EtwDeliveryGrace;
        foreach (var (path, lastAt) in etw.Loads)
        {
            if (lastAt < after) continue;                 // 스냅샷보다 먼저 올라온 것 — 스냅샷이 이미 봤다
            if (names.Add(FileNameOf(path))) merged.Add(path);
        }
        if (merged.Count == snap.Modules.Count) return SnapshotOnly(snap);   // 덧붙일 것이 없다 — 예전과 같은 출력

        var capped = merged.Take(60).ToList();
        return (new
        {
            matchedBy = snap.ByPid ? "pid" : "name",
            source = "snapshot+etw-imageload",
            snapshotAt = snap.At,
            pid = snap.Pid,
            name = snap.Name,
            snapshotModules = snap.Modules.Count,
            etwAdded = capped.Count - Math.Min(snap.Modules.Count, capped.Count),
            firstLoadAt = etw.First,
            lastLoadAt = etw.Last,
            modules = capped,
        }, capped);
    }

    /// <summary>ETW 이벤트의 시각은 실제가 아니라 받은 시각이다 — 1~3초 늦는다(10/9 실측). 그만큼의 여유.</summary>
    private static readonly TimeSpan EtwDeliveryGrace = TimeSpan.FromSeconds(5);

    /// <summary>경로의 마지막 조각. Path.GetFileName 은 경로에 못 쓰는 글자가 있으면 예외를 낼 수 있어 직접 자른다.</summary>
    private static string FileNameOf(string path)
    {
        int i = path.LastIndexOfAny(new[] { '\\', '/' });
        return i >= 0 ? path[(i + 1)..] : path;
    }

    /// <summary>Loads: 경로(처음 본 순서)와 그 경로가 **마지막으로** 올라온 시각(받은 시각).</summary>
    private sealed record EtwLoads(int Pid, string? Name, List<(string Path, DateTimeOffset LastAt)> Loads, DateTimeOffset? StartedAt, DateTimeOffset? First, DateTimeOffset? Last);

    private sealed record SnapshotHit(bool ByPid, DateTimeOffset At, int Pid, string Name, List<string> Modules);

    private static (object Dump, List<string>? Paths) EtwOnly(EtwLoads etw)
    {
        var capped = etw.Loads.Select(l => l.Path).Take(60).ToList();
        return (new
        {
            matchedBy = "etw-pid",
            source = "etw-imageload-accumulated",
            pid = etw.Pid,
            name = etw.Name,
            firstLoadAt = etw.First,
            lastLoadAt = etw.Last,
            modules = capped,
        }, capped);
    }

    /// <summary>
    /// PID 재사용 가드: 스냅샷이 본 프로세스와 ETW 로드의 프로세스가 같은 PID 의 **다른** 프로세스로 보이면 합치지 않는다.
    /// 창 안에서 그 PID 의 시작이 보였을 때만 따진다(안 보였으면 창 내내 같은 프로세스다).
    ///   - 이름이 다르면 다른 프로세스다.
    ///   - 시작이 스냅샷보다 5초 넘게 뒤면 다른 프로세스다. 5초의 여유를 두는 이유: ETW 이벤트의 시각은 받은 시각이라 실제보다
    ///     1~3초 늦다(위 AccumulateEtwImageLoads 주석). 갓 켜진 프로세스는 스냅샷이 먼저 보고 시작 이벤트가 나중에 도착할 수 있다.
    /// </summary>
    private static bool LooksLikeAnotherProcess(EtwLoads etw, SnapshotHit snap)
    {
        if (!etw.StartedAt.HasValue) return false;
        if (etw.StartedAt.Value > snap.At + EtwDeliveryGrace) return true;
        string? etwName = etw.Name;
        if (string.IsNullOrEmpty(etwName) || etwName == "?") return false;
        return !string.Equals(BareName(etwName), BareName(snap.Name), StringComparison.OrdinalIgnoreCase);
    }

    private static string BareName(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;

    private static (object Dump, List<string>? Paths) SnapshotOnly(SnapshotHit snap) => (new
    {
        matchedBy = snap.ByPid ? "pid" : "name",
        snapshotAt = snap.At,
        pid = snap.Pid,
        name = snap.Name,
        modules = snap.Modules,
    }, snap.Modules);

    /// <summary>
    /// 버퍼의 etw-kernel ImageLoad 이벤트에서 해당 PID의 로드 경로를 누적한다. 로드가 하나도 없으면 null.
    /// PID 재사용 대비: 그 PID의 마지막 processStart(마킹 이전) 이후 이벤트만 센다. 그 시작이 창 안에 있었으면 StartedAt 에 적는다.
    /// ETW 실시간 전달은 1~3초 늦게 도착하므로(수명 100ms급 크래시에서 실측), ImageLoad는 마킹 +5초까지 유예해 받아들인다.
    /// </summary>
    private static EtwLoads? AccumulateEtwImageLoads(IReadOnlyList<SignalEvent> events, DateTimeOffset markTime, int pid)
    {
        var graceCap = markTime + TimeSpan.FromSeconds(5);
        DateTimeOffset? lastStart = null;
        foreach (var e in events)
        {
            if (e.Source != "etw-kernel" || e.Timestamp > markTime) continue;
            try
            {
                using var doc = JsonDocument.Parse(e.PayloadJson);
                if (doc.RootElement.GetProperty("ev").GetString() == "processStart" &&
                    doc.RootElement.GetProperty("pid").GetInt32() == pid)
                    lastStart = e.Timestamp;
            }
            catch { /* 형식이 다른 이벤트는 건너뛴다 */ }
        }

        var loads = new List<(string Path, DateTimeOffset LastAt)>();
        string? name = null;
        DateTimeOffset? first = null, last = null;
        foreach (var e in events)
        {
            if (e.Source != "etw-kernel" || e.Timestamp > graceCap) continue;
            if (lastStart.HasValue && e.Timestamp < lastStart.Value) continue;
            try
            {
                using var doc = JsonDocument.Parse(e.PayloadJson);
                var root = doc.RootElement;
                if (root.GetProperty("ev").GetString() != "imageLoad" || root.GetProperty("pid").GetInt32() != pid) continue;
                name ??= root.TryGetProperty("proc", out var p) ? p.GetString() : null;
                var path = root.GetProperty("path").GetString();
                if (!string.IsNullOrEmpty(path))
                {
                    int at = loads.FindIndex(l => l.Path == path);
                    if (at < 0) loads.Add((path, e.Timestamp));
                    else if (e.Timestamp > loads[at].LastAt) loads[at] = (path, e.Timestamp);
                }
                first ??= e.Timestamp;
                last = e.Timestamp;
            }
            catch { /* 형식이 다른 이벤트는 건너뛴다 */ }
        }

        if (loads.Count == 0) return null;
        return new EtwLoads(pid, name, loads, lastStart, first, last);
    }

    /// <summary>
    /// 주기 스냅샷: 최신부터 거슬러 PID 일치 우선, 프로세스명(확장자 제외) 일치는 차선. 없으면 null.
    /// 마킹 시점 이후 스냅샷 제외 — 이름 폴백이 크래시 후 새로 뜬 동명 프로세스를 집어오는 오류 방지.
    /// </summary>
    private static SnapshotHit? FindLastModulesFromSnapshots(IReadOnlyList<SignalEvent> events, DateTimeOffset markTime, int? pid, string? processName)
    {
        string? bareName = processName?.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) == true
            ? processName[..^4] : processName;
        SnapshotHit? nameMatch = null;

        for (int i = events.Count - 1; i >= 0; i--)
        {
            var e = events[i];
            if (e.Source != "processes" || e.Timestamp > markTime) continue;
            try
            {
                using var doc = JsonDocument.Parse(e.PayloadJson);
                if (!doc.RootElement.TryGetProperty("modules", out var modules)) continue;
                foreach (var m in modules.EnumerateArray())
                {
                    int mPid = m.GetProperty("pid").GetInt32();
                    string mName = m.GetProperty("name").GetString() ?? "";
                    bool pidHit = pid.HasValue && mPid == pid.Value;
                    bool nameHit = bareName != null && string.Equals(mName, bareName, StringComparison.OrdinalIgnoreCase);
                    if (!pidHit && !nameHit) continue;

                    var mods = m.GetProperty("mods").EnumerateArray()
                        .Select(x => x.GetString()).Where(x => !string.IsNullOrEmpty(x)).Cast<string>().ToList();
                    var entry = new SnapshotHit(pidHit, e.Timestamp, mPid, mName, mods);
                    if (pidHit) return entry;
                    nameMatch ??= entry;
                }
            }
            catch { /* 형식이 다른 이벤트는 건너뛴다 */ }
        }

        return nameMatch;
    }

    /// <summary>
    /// 덤프 구간의 ETW ImageLoad를 PID별로 집계해 상위 10개를 낸다. 같은 구간의 processStart와
    /// 매칭해(시작 시각·부모 PID·명령줄) "무엇이 로드 폭주를 유발했는지"를 덤프만으로 짚게 한다.
    /// </summary>
    private static object TopImageLoadPids(IReadOnlyList<SignalEvent> events)
    {
        var agg = new Dictionary<int, PidAgg>();
        var starts = new Dictionary<int, (DateTimeOffset At, int Ppid, string? Cmd)>();
        int total = 0;

        foreach (var e in events)
        {
            if (e.Source != "etw-kernel") continue;
            try
            {
                using var doc = JsonDocument.Parse(e.PayloadJson);
                var root = doc.RootElement;
                string? ev = root.GetProperty("ev").GetString();
                int pid = root.GetProperty("pid").GetInt32();
                if (ev == "imageLoad")
                {
                    total++;
                    if (!agg.TryGetValue(pid, out var a)) agg[pid] = a = new PidAgg();
                    a.Count++;
                    a.Name ??= root.TryGetProperty("proc", out var pn) ? pn.GetString() : null;
                    if (root.TryGetProperty("path", out var pp) && pp.GetString() is { } path) a.Mods.Add(path);
                    a.First ??= e.Timestamp;
                    a.Last = e.Timestamp;
                }
                else if (ev == "processStart")
                {
                    starts[pid] = (e.Timestamp,
                        root.TryGetProperty("ppid", out var pp2) ? pp2.GetInt32() : -1,
                        root.TryGetProperty("cmd", out var cm) ? cm.GetString() : null);
                }
            }
            catch { /* 형식이 다른 이벤트는 건너뛴다 */ }
        }

        if (total == 0)
            return new { status = "unavailable", reason = "덤프 구간에 ETW ImageLoad 없음 (비관리자이거나 로드 활동 없음)" };

        var top10 = agg.OrderByDescending(kv => kv.Value.Count).Take(10).Select(kv =>
        {
            bool started = starts.TryGetValue(kv.Key, out var st);
            string? cmd = st.Cmd;
            if (cmd is { Length: > 120 }) cmd = cmd[..120] + "...";
            return new
            {
                pid = kv.Key,
                name = kv.Value.Name,
                imageLoads = kv.Value.Count,
                distinctModules = kv.Value.Mods.Count,
                firstAt = kv.Value.First,
                lastAt = kv.Value.Last,
                startedInWindow = started,
                parentPid = started ? st.Ppid : (int?)null,
                startCmd = started ? cmd : null,
            };
        }).ToList();

        return new { totalImageLoadsInWindow = total, distinctPids = agg.Count, top10 };
    }

    private sealed class PidAgg
    {
        public string? Name;
        public int Count;
        public readonly HashSet<string> Mods = new(StringComparer.OrdinalIgnoreCase);
        public DateTimeOffset? First;
        public DateTimeOffset? Last;
    }

    /// <summary>종료 시 진행 중인 덤프를 기다린다.</summary>
    public void Drain(TimeSpan timeout)
    {
        Task[] pending;
        lock (_lock) pending = _pending.ToArray();
        if (pending.Length > 0)
            Task.WaitAll(pending, timeout);
    }
}
