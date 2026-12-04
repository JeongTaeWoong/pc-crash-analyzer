using System.Text.Json;
using System.Text.Json.Nodes;

namespace CeExec;

/// <summary>추가 관찰 하나의 결과.</summary>
public sealed class ObservationResult
{
    public string Id { get; set; } = "";
    public string Automation { get; set; } = "";
    public string Outcome { get; set; } = "";   // observed | nothing_seen | not_implemented | refused | not_allowed | failed
    public string Reason { get; set; } = "";
    public int Rows { get; set; }               // 읽어 온 행 수 (응답 없는 창의 수 · 확장 프로그램의 수)
    public int Seconds { get; set; }
}

public sealed class ObserveResult
{
    public string Outcome { get; set; } = "";   // observed | nothing_to_observe | nothing_seen | not_allowed | failed
    public string Reason { get; set; } = "";
    public List<ObservationResult> Observations { get; set; } = new();
    /// <summary>관찰 결과를 더한 스냅샷의 경로. 엔진에 이것으로 다시 진단을 청한다. 더한 것이 없으면 null.</summary>
    public string? Snapshot { get; set; }
}

/// <summary>
/// 엔진이 청한 추가 관찰(진단 결과의 follow_up.observe)을 수행한다 (2026-12-04).
///
/// 기록만으로 원인이 가려지지 않을 때, 사용자가 표시한 뒤에도 그 일이 이어지고 있으면(창이 아직 멈춰 있으면) 지금 읽을 수 있는 것이 있다.
/// 관찰은 전부 읽기 전용이라 조치 수준 0 에서 실행된다 — 프로세스를 끝내거나 설정을 바꾸는 일은 여기 없다.
/// 실제로 읽는 것은 수집기다: 실행기는 수집기의 읽기 전용 관찰 모드를 정해진 인자로만 부르고, 그 결과를 스냅샷에 더한 새 파일을 만든다.
/// 원래 스냅샷은 고치지 않는다.
/// </summary>
public sealed class Observer
{
    /// <summary>할 줄 아는 관찰. 여기 없는 것은 not_implemented, "observe:" 로 시작하지 않는 것은 refused.</summary>
    public static readonly IReadOnlySet<string> Implemented = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "hung_windows", "browser_extensions" };

    /// <summary>
    /// 사용자의 허락이 있어야 하는 관찰 (2026-12-04, 정태웅 결정 — docs/handoff.md 7절 13번). 읽기 전용이라도 "이 사용자가 설치한 것"의 목록은
    /// 기본으로 읽지 않는다. 화면이 묻고, 허락하면 ce-exec 를 --allow-observe browser_extensions 로 부른다. 허락이 없으면 수집기를 부르지 않는다.
    /// 진단의 항목이 needs_permission 을 적지 않아도 여기 있는 것은 늘 허락을 청한다(엔진이 표시를 빠뜨려도 막힌다).
    /// </summary>
    public static readonly IReadOnlySet<string> NeedsPermission = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "browser_extensions" };

    /// <summary>확장 목록을 읽을 줄 아는 브라우저(수집기 BrowserExtensions 와 같은 이름).</summary>
    public static readonly IReadOnlySet<string> ExtensionBrowsers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "chrome", "edge", "brave", "vivaldi", "whale" };

    public const string NotAllowedReason = "사용자가 허락하지 않았습니다 — 확장 목록은 허락을 받고 읽습니다";

    /// <summary>사용자가 이번에 허락한 관찰의 이름(--allow-observe). 기본은 없음.</summary>
    public IReadOnlySet<string> Allowed { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private readonly Func<string, int, (int ExitCode, string Stdout, string? Error)> _runCollector;
    private readonly Action<string, object?> _log;

    /// <param name="runCollector">수집기를 (인자, 제한 시간 초)로 실행해 표준 출력을 돌려준다.</param>
    public Observer(Func<string, int, (int, string, string?)> runCollector, Action<string, object?> log)
    {
        _runCollector = runCollector;
        _log = log;
    }

    public int WatchSeconds { get; init; } = 13;   // 수집기는 처음 본 때와 10초마다 적는다: 13초면 같은 창을 두 번 읽는다

    /// <summary>진단 결과의 follow_up.observe → (id, automation) 목록.</summary>
    public static List<(string Id, string Automation, int Level)> Requested(JsonElement diagnosis)
    {
        var list = new List<(string, string, int)>();
        if (diagnosis.ValueKind != JsonValueKind.Object || !diagnosis.TryGetProperty("follow_up", out var fu) || !fu.TryGetProperty("observe", out var obs) || obs.ValueKind != JsonValueKind.Array)
            return list;
        foreach (var o in obs.EnumerateArray())
        {
            string id = o.TryGetProperty("id", out var i) && i.ValueKind == JsonValueKind.String ? i.GetString()! : "";
            string auto = o.TryGetProperty("automation", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString()! : "";
            int level = o.TryGetProperty("level", out var l) && l.ValueKind == JsonValueKind.Number && l.TryGetInt32(out int lv) ? lv : 0;
            list.Add((id, auto, level));
        }
        return list;
    }

    /// <summary>청한 관찰을 차례로 하고, 얻은 것을 스냅샷에 더한다. 더한 스냅샷(JSON 글)은 merged 로 나온다(없으면 null).</summary>
    public ObserveResult Run(JsonElement diagnosis, string snapshotJson, out string? merged)
    {
        merged = null;
        var result = new ObserveResult();
        var requested = Requested(diagnosis);
        if (requested.Count == 0)
        {
            result.Outcome = "nothing_to_observe";
            result.Reason = "진단이 청한 추가 관찰이 없습니다.";
            _log("nothing_to_observe", null);
            return result;
        }
        JsonObject? snapshot;
        try { snapshot = JsonNode.Parse(snapshotJson) as JsonObject; } catch { snapshot = null; }
        if (snapshot == null)
        {
            result.Outcome = "failed";
            result.Reason = "스냅샷을 읽지 못했습니다.";
            _log("failed", new { result.Reason });
            return result;
        }
        string? markTime = snapshot.TryGetPropertyValue("marked_at", out var m) && m is JsonValue mv && mv.TryGetValue(out string? ms) ? ms : null;

        bool added = false;
        var askPermission = PermissionFlags(diagnosis);
        foreach (var (id, automation, level) in requested)
        {
            var one = new ObservationResult { Id = id, Automation = automation };
            result.Observations.Add(one);
            var parts = automation.Split(':');
            if (parts.Length < 2 || !parts[0].Equals("observe", StringComparison.OrdinalIgnoreCase) || level != 0)
            {
                one.Outcome = "refused";
                one.Reason = "관찰(observe, 수준 0)이 아닌 것은 이 모드에서 실행하지 않습니다.";
                _log("refused", new { id, automation, level });
                continue;
            }
            if (!Implemented.Contains(parts[1]))
            {
                one.Outcome = "not_implemented";
                one.Reason = "이 관찰은 아직 실행기에 없습니다.";
                _log("not_implemented", new { id, automation });
                continue;
            }
            // 허락이 있어야 하는 관찰: 허락이 없으면 수집기를 부르지 않는다(읽는 일 자체가 없다)
            if ((NeedsPermission.Contains(parts[1]) || askPermission.Contains(id)) && !Allowed.Contains(parts[1]))
            {
                one.Outcome = "not_allowed";
                one.Reason = NotAllowedReason;
                _log("not_allowed", new { id, automation });
                continue;
            }
            if (parts[1].Equals("browser_extensions", StringComparison.OrdinalIgnoreCase))
            {
                if (ObserveExtensions(snapshot, one, parts.Length > 2 ? parts[2] : null, markTime)) added = true;
                continue;
            }
            // observe:hung_windows — 수집기의 읽기 전용 모드. 인자는 여기서 정한 것뿐이다.
            one.Seconds = WatchSeconds;
            string args = $"--watch-hung-windows {WatchSeconds} --json" + (markTime != null ? $" --mark-time {markTime}" : "");
            _log("observe_started", new { id, automation, seconds = WatchSeconds });
            var (exit, stdout, error) = _runCollector(args, WatchSeconds + 30);
            JsonObject? observed = null;
            if (error == null)
            {
                foreach (var line in stdout.Split('\n').Reverse())
                {
                    var t = line.Trim();
                    if (!t.StartsWith('{')) continue;
                    try { observed = JsonNode.Parse(t) as JsonObject; } catch { observed = null; }
                    break;
                }
            }
            if (observed == null)
            {
                one.Outcome = "failed";
                one.Reason = error ?? $"수집기의 관찰 모드가 결과를 내지 않았습니다(종료 코드 {exit}).";
                _log("observe_failed", new { id, one.Reason });
                continue;
            }
            var rows = (observed["hang_waits"] as JsonObject)?["windows"] as JsonArray;
            one.Rows = rows?.Count ?? 0;
            if (one.Rows == 0)
            {
                one.Outcome = "nothing_seen";
                one.Reason = $"{WatchSeconds}초 동안 응답 없는 창이 없었습니다(이미 풀렸거나 창이 닫혔습니다).";
                _log("observed", new { id, rows = 0 });
                continue;
            }
            MergeHungWindows(snapshot, rows!, observed["observed_at"]?.ToString(), WatchSeconds);
            one.Outcome = "observed";
            added = true;
            _log("observed", new { id, rows = one.Rows });
        }

        if (added)
        {
            merged = snapshot.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            result.Outcome = "observed";
        }
        else if (result.Observations.Any(o => o.Outcome == "nothing_seen")) { result.Outcome = "nothing_seen"; result.Reason = "관찰했지만 더할 것이 없었습니다."; }
        else if (result.Observations.All(o => o.Outcome == "not_allowed")) { result.Outcome = "not_allowed"; result.Reason = NotAllowedReason; }
        else { result.Outcome = "failed"; result.Reason = "할 수 있는 관찰이 없었습니다."; }
        return result;
    }

    /// <summary>진단의 follow_up.observe 가운데 needs_permission 이 true 인 항목의 id.</summary>
    public static HashSet<string> PermissionFlags(JsonElement diagnosis)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (diagnosis.ValueKind != JsonValueKind.Object || !diagnosis.TryGetProperty("follow_up", out var fu) || fu.ValueKind != JsonValueKind.Object
            || !fu.TryGetProperty("observe", out var obs) || obs.ValueKind != JsonValueKind.Array) return set;
        foreach (var o in obs.EnumerateArray())
            if (o.ValueKind == JsonValueKind.Object && o.TryGetProperty("needs_permission", out var np) && np.ValueKind == JsonValueKind.True
                && o.TryGetProperty("id", out var i) && i.ValueKind == JsonValueKind.String)
                set.Add(i.GetString()!);
        return set;
    }

    /// <summary>
    /// observe:browser_extensions:&lt;브라우저&gt; — 수집기의 읽기 전용 모드(--list-browser-extensions)로 확장 목록을 읽어 스냅샷 사본의
    /// browser_extensions 에 넣는다. 허락은 이미 확인했다. 브라우저 이름은 정해진 다섯 가운데 하나여야 한다(인자는 여기서 정한 것뿐).
    /// </summary>
    private bool ObserveExtensions(JsonObject snapshot, ObservationResult one, string? browser, string? markTime)
    {
        if (browser == null || !ExtensionBrowsers.Contains(browser))
        {
            one.Outcome = "refused";
            one.Reason = "확장 목록을 읽을 브라우저가 정해진 이름(chrome · edge · brave · vivaldi · whale)이 아닙니다.";
            _log("refused", new { one.Id, one.Automation });
            return false;
        }
        string args = $"--list-browser-extensions {browser.ToLowerInvariant()} --json" + (markTime != null ? $" --mark-time {markTime}" : "");
        _log("observe_started", new { one.Id, one.Automation, allowed_by_user = true });
        var (exit, stdout, error) = _runCollector(args, 30);
        JsonObject? observed = null;
        if (error == null)
        {
            foreach (var line in stdout.Split('\n').Reverse())
            {
                var t = line.Trim();
                if (!t.StartsWith('{')) continue;
                try { observed = JsonNode.Parse(t) as JsonObject; } catch { observed = null; }
                break;
            }
        }
        if (observed?["browser_extensions"] is not JsonObject be || be["browsers"] is not JsonArray browsers)
        {
            one.Outcome = "failed";
            one.Reason = error ?? $"수집기의 확장 목록 모드가 결과를 내지 않았습니다(종료 코드 {exit}).";
            _log("observe_failed", new { one.Id, one.Reason });
            return false;
        }
        int rows = 0;
        bool anyOk = false;
        var reasons = new List<string>();
        foreach (var b in browsers)
        {
            if (b is not JsonObject bo) continue;
            if (bo["status"]?.ToString() == "ok") anyOk = true;
            else if (bo["reason"]?.ToString() is { Length: > 0 } why) reasons.Add(why);
            if (bo["profiles"] is JsonArray profiles)
                foreach (var p in profiles)
                    if (p?["extensions"] is JsonArray exts) rows += exts.Count;
        }
        one.Rows = rows;
        if (!anyOk)
        {
            one.Outcome = "nothing_seen";
            one.Reason = reasons.Count > 0 ? string.Join(" ", reasons) : "읽을 확장 목록이 없었습니다.";
            _log("observed", new { one.Id, rows = 0, one.Reason });
            return false;
        }
        var copy = (JsonObject)be.DeepClone();
        copy["observed_after_mark"] = new JsonObject { ["at"] = observed["observed_at"]?.ToString(), ["browser"] = browser.ToLowerInvariant(), ["allowed_by_user"] = true };
        snapshot["browser_extensions"] = copy;
        one.Outcome = "observed";
        _log("observed", new { one.Id, rows });
        return true;
    }

    /// <summary>
    /// 방금 읽은 '응답 없는 창' 행들을 스냅샷의 hang_waits 에 더한다. 새로 읽은 것이 앞에 오고(마킹에 가까운 순 — 지금도 멈춰 있는 창이다),
    /// 기록에 이미 있던 같은 창(pid·tid)은 새 것으로 바뀐다. 언제 읽었는지는 hang_waits.observed_after_mark 에 남긴다.
    ///
    /// 방금 읽은 행에는 hung_when_observation_began 을 더한다(12/4 06시): 관찰을 시작한 순간 이미 멈춰 있던 창인가.
    /// 행의 hung_sec 는 "관찰한 동안 멈춰 있던 시간"이라 그것만 보면 오래 멈춘 창도 "10초 멈춤"으로 읽힌다 — 모델 하나가 실제로 그렇게 읽고
    /// "이것만으로는 원인이라 하기 어렵다"고 답했다(eval/runs/20261204-054726-P2-sonnet-5-5-b4, r1). 처음 본 때가 관찰 시작에서 3초 안이면
    /// (수집기는 2초마다 훑는다) 시작할 때 이미 멈춰 있던 것이다. 그 전 언제부터인지는 이 관찰로 알 수 없다 — 그래서 시간은 적지 않고 사실만 적는다.
    /// </summary>
    public static void MergeHungWindows(JsonObject snapshot, JsonArray observedRows, string? observedAt, int seconds)
    {
        var hw = snapshot["hang_waits"] as JsonObject;
        if (hw == null) { hw = new JsonObject(); snapshot["hang_waits"] = hw; }
        var old = hw["windows"] as JsonArray;
        var all = new JsonArray();
        var seen = new HashSet<string>();
        double? began = WatchBeganAfterMark(snapshot, observedAt, seconds);
        foreach (var r in observedRows)
        {
            if (r is not JsonObject row) continue;
            seen.Add(Key(row));
            var copy = (JsonObject)row.DeepClone();
            if (began is { } b && FirstSeenAfterMark(row) is { } first) copy["hung_when_observation_began"] = first - b <= 3.0;
            all.Add(copy);
        }
        if (old != null)
            foreach (var r in old)
                if (r is JsonObject row && !seen.Contains(Key(row))) all.Add(row.DeepClone());
        hw["windows"] = all;
        hw["observed_after_mark"] = new JsonObject { ["at"] = observedAt, ["seconds"] = seconds, ["rows"] = observedRows.Count };

        static string Key(JsonObject row) => $"{row["pid"]}/{row["tid"]}";
    }

    /// <summary>관찰을 시작한 때가 표시 몇 초 뒤인가. 관찰 결과의 시각(끝난 때)에서 관찰한 초를 뺀다. 시각을 읽지 못하면 null.</summary>
    private static double? WatchBeganAfterMark(JsonObject snapshot, string? observedAt, int seconds)
    {
        string? marked = snapshot.TryGetPropertyValue("marked_at", out var m) && m is JsonValue mv && mv.TryGetValue(out string? ms) ? ms : null;
        var style = System.Globalization.DateTimeStyles.RoundtripKind; var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (marked == null || observedAt == null || !DateTimeOffset.TryParse(marked, inv, style, out var mark) || !DateTimeOffset.TryParse(observedAt, inv, style, out var end)) return null;
        return (end - mark).TotalSeconds - seconds;
    }

    /// <summary>그 창을 처음 본 때가 표시 몇 초 뒤인가(행의 first_seen_sec_before_mark 는 표시 전이 양수다).</summary>
    private static double? FirstSeenAfterMark(JsonObject row) =>
        row["first_seen_sec_before_mark"] is JsonValue v && v.TryGetValue(out double before) ? -before : null;
}
