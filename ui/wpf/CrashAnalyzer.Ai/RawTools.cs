using System.Globalization;
using System.Numerics;
using System.Text;
using static CrashAnalyzer.Ai.RawCompact;

namespace CrashAnalyzer.Ai;

/// <summary>
/// AI 가 원본 기록을 골라 읽는 도구 넷 (2026-12-05, 정태웅: "넣고 기본으로 키기. 좋은 성능을 보여주는 것이 우선").
/// 평가 도구 eval/agent_raw.py 의 Raw 를 그대로 옮긴 것이다 — 같은 덤프 · 같은 호출에서 같은 글을 낸다는 시험이 있다
/// (CrashAnalyzer.Ai.Tests/golden-raw/*/agent-calls.json — eval/export_raw_golden.py 가 쓴다). 그래야 개발용에서 잰 성능(방법 P3)이 제품의 것이다.
///
///  - raw_index: 목차(출처 · 이벤트별 개수와 시간 범위, 프로세스별 개수, 이벤트 로그의 종류, 상태 조회의 칸). 값은 없다.
///  - raw_events · raw_process · raw_snapshot: 고른 부분을 값 그대로(RawCompact 의 무손실 표기, 되돌려 확인).
///  - 덤프 파일을 읽기만 한다. PC 에는 아무것도 하지 않는다(조치 수준 0 보다도 아래 — 이미 남은 기록).
///  - 한 결과 14,000자, 너무 많은 행이 맞으면 마킹에 가까운 행만 주고 몇 행을 뺐는지 적는다.
/// 실험실의 구동 스크립트를 가리는 일(eval/lab_mask.py)은 평가 쪽의 일이다 — 사용자의 PC 에는 그런 스크립트가 없다.
/// </summary>
public sealed class RawTools
{
    private static readonly string[] NameKeys = ["proc", "name", "Name", "subject", "process", "app", "exe", "image"];

    private readonly PyDict _ev;
    private readonly PyDict _sn;
    private readonly object? _mark;                 // Python: self.ev.get("markTime") or ""
    private readonly long? _markTicks;
    private readonly List<object?> _events;
    private readonly double?[] _secs;

    /// <summary>지금까지 내준 결과의 수 — [raw1], [raw2] … 의 번호.</summary>
    public int Served { get; private set; }

    /// <summary>예전 덤프 파일의 라이브 덤프 보고에 표시를 붙인 행의 수(r2, <see cref="MarkOldReports"/>). 표시를 끈 r1 이면 null.</summary>
    public int? ReportsMarked { get; }

    public RawTools(string eventsJson, string snapshotJson, bool markReports = true)
    {
        _ev = (PyDict)Parse(eventsJson)!;
        _sn = Parse(snapshotJson) as PyDict ?? new PyDict();
        ReportsMarked = markReports ? MarkOldReports(_ev) : null;
        object? m = _ev.Get("markTime");
        _mark = Truthy(m) ? m : "";
        _markTicks = Ticks(_mark) is { } t ? t.Ticks : null;
        _events = _ev.Get("events") is List<object?> l && l.Count > 0 ? l : [];
        _secs = _events.Select(e => Sec(e is PyDict d ? d.Get("t") : null)).ToArray();
    }

    /// <summary>덤프 폴더(스냅샷 옆의 events.json · snapshot.json). 없거나 읽지 못하면 null.</summary>
    public static RawTools? FromDumpFolder(string dumpDir)
    {
        string ev = Path.Combine(dumpDir, "events.json"), sn = Path.Combine(dumpDir, "snapshot.json");
        if (!File.Exists(ev) || !File.Exists(sn)) return null;
        try { return new RawTools(File.ReadAllText(ev), File.ReadAllText(sn)); }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidCastException or IOException) { return null; }
    }

    /// <summary>도구 하나를 부른다(eval/agent_raw.py run_tool). input = 모델이 준 입력(JSON 객체의 글).</summary>
    public string Run(string name, string inputJson)
    {
        PyDict a;
        try { a = Parse(string.IsNullOrWhiteSpace(inputJson) ? "{}" : inputJson) as PyDict ?? new PyDict(); }
        catch (System.Text.Json.JsonException) { a = new PyDict(); }
        return name switch
        {
            "raw_index" => Index(),
            "raw_events" => ReadEvents(a),
            "raw_process" => ReadProcess(a),
            "raw_snapshot" => ReadSnapshot(a),
            _ => $"알 수 없는 도구: {name}",
        };
    }

    // ================================================================ r2: 예전 덤프 파일의 라이브 덤프 보고 (eval/agent_raw.py mark_old_reports)
    // 수집기는 12/4 부터 라이브 덤프 보고(WER 1001 LiveKernelEvent) 행에 reportFileAt(붙은 덤프 파일 이름의 날짜)과 staleReport(그 파일이
    // 이벤트보다 24시간 넘게 앞서면 true)를 적는다(EventLogSource · TriggerClassifier). 그 전에 남은 기록에는 두 칸이 없어, 같은 규칙으로
    // 붙인다 — 이미 적힌 기록은 그대로. 12/5 시험용 P3(r1)에서 GPU 게스트가 다시 보고한 11/12 의 라이브 덤프를 AI 가 "방금 멈춤"으로 읽었다.
    internal const double StaleReportHours = 24;   // 수집기 TriggerClassifier.StaleReportHours
    private static readonly System.Text.RegularExpressions.Regex LiveReportFile = new(
        @"LiveKernelReports[^\s]*?-([0-9]{8})-([0-9]{4})\.dmp", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    private static readonly System.Text.RegularExpressions.Regex WallClock = new(
        @"^([0-9]{4})-([0-9]{2})-([0-9]{2})T([0-9]{2}):([0-9]{2}):([0-9]{2})(?:\.([0-9]+))?", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static bool AsciiDigits(string? s) => !string.IsNullOrEmpty(s) && s.All(c => c is >= '0' and <= '9');

    /// <summary>벽시계 시각 → 100ns 틱(시간대 없음 — 수집기도 두 지역 시각을 뺀다). 날짜가 아니면 null.</summary>
    private static long? TicksOf(string y, string mo, string d, string h, string mi, string s = "0", string? frac = null)
    {
        if (!AsciiDigits(y) || !AsciiDigits(mo) || !AsciiDigits(d) || !AsciiDigits(h) || !AsciiDigits(mi) || !AsciiDigits(s)) return null;
        if (frac != null && !AsciiDigits(frac)) return null;
        int Y = int.Parse(y, CultureInfo.InvariantCulture), M = int.Parse(mo, CultureInfo.InvariantCulture), D = int.Parse(d, CultureInfo.InvariantCulture);
        if (Y < 1 || Y > 9999 || M < 1 || M > 12 || D < 1 || D > DateTime.DaysInMonth(Y, M)) return null;
        int hh = int.Parse(h, CultureInfo.InvariantCulture), mm = int.Parse(mi, CultureInfo.InvariantCulture), ss = int.Parse(s, CultureInfo.InvariantCulture);
        if (hh > 23 || mm > 59 || ss > 59) return null;
        string f = frac ?? "";
        long f7 = long.Parse(f[..Math.Min(7, f.Length)].PadRight(7, '0'), CultureInfo.InvariantCulture);
        long days = new DateTime(Y, M, D).Ticks / TimeSpan.TicksPerDay;
        return (days * 86400 + hh * 3600L + mm * 60L + ss) * 10_000_000L + f7;
    }

    /// <summary>라이브 덤프 보고 행 가운데 두 칸이 없는 것에 수집기의 규칙으로 붙인다(recordId 앞 — 수집기가 적는 자리). 붙인 행의 수.</summary>
    internal static int MarkOldReports(PyDict ev)
    {
        int n = 0;
        if (ev.Get("events") is not List<object?> events) return 0;
        foreach (var o in events)
        {
            if (o is not PyDict e || e.Get("source") is not string src || src != "eventlog") continue;
            if (e.Get("payload") is not PyDict p || p.ContainsKey("staleReport") || p.ContainsKey("reportFileAt")) continue;
            string head = p.Get("werEventType") is string wt && wt.Length >= 15 ? wt[..15] : "";
            if (head.Length < 15 || !head.All(char.IsAscii) || !string.Equals(head, "LiveKernelEvent", StringComparison.OrdinalIgnoreCase)) continue;
            string? fileAt = null;
            double? ageH = null;
            var m = p.Get("message") is string msg ? LiveReportFile.Match(msg) : null;
            if (m is { Success: true })
            {
                string g1 = m.Groups[1].Value, g2 = m.Groups[2].Value;
                long? ft = TicksOf(g1[..4], g1[4..6], g1[6..8], g2[..2], g2[2..4]);
                if (ft is { } ftv)
                {
                    fileAt = $"{g1[..4]}-{g1[4..6]}-{g1[6..8]}T{g2[..2]}:{g2[2..4]}:00";
                    object? when = p.Get("eventTime") is string et0 ? et0 : e.Get("t");
                    var w = when is string ws ? WallClock.Match(ws) : null;
                    long? et = w is { Success: true }
                        ? TicksOf(w.Groups[1].Value, w.Groups[2].Value, w.Groups[3].Value, w.Groups[4].Value, w.Groups[5].Value, w.Groups[6].Value, w.Groups[7].Success ? w.Groups[7].Value : null)
                        : null;
                    if (et is { } etv) ageH = (etv - ftv) / 36_000_000_000.0;
                }
            }
            object? stale = ageH is { } a && a > StaleReportHours ? true : null;
            var q = new PyDict();
            foreach (var (k, v) in p.Items)
            {
                if (k == "recordId") { q["reportFileAt"] = fileAt; q["staleReport"] = stale; }
                q[k] = v;
            }
            if (!q.ContainsKey("staleReport")) { q["reportFileAt"] = fileAt; q["staleReport"] = stale; }
            e["payload"] = q;
            n++;
        }
        return n;
    }

    // ================================================================ Python 의 작은 함수들
    private static bool Truthy(object? x) => x switch
    {
        null => false,
        string s => s.Length > 0,
        bool b => b,
        BigInteger i => !i.IsZero,
        double d => d != 0,
        List<object?> l => l.Count > 0,
        PyDict d => d.Count > 0,
        _ => true,
    };

    private static string Str(object? x)
    {
        try { return PyStr(x); }
        catch (InvalidOperationException) { return WritePy(x); }
    }

    /// <summary>norm(s): str(s or "").strip().lower(), 끝의 ".exe" 를 뗀다.</summary>
    internal static string Norm(object? s)
    {
        string x = (Truthy(s) ? Str(s) : "").Trim().ToLowerInvariant();
        return x.EndsWith(".exe", StringComparison.Ordinal) ? x[..^4] : x;
    }

    private static double? Num(object? x)
    {
        switch (x)
        {
            case null: return null;
            case string s when s.Length == 0: return null;
            case bool b: return b ? 1.0 : 0.0;
            case BigInteger i: return (double)i;
            case double d: return d;
            case string s:
                string t = s.Trim();
                string low = t.ToLowerInvariant().TrimStart('+');
                if (low is "inf" or "infinity") return double.PositiveInfinity;
                if (low is "-inf" or "-infinity") return double.NegativeInfinity;
                if (low is "nan" or "-nan") return double.NaN;
                return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
            default: return null;
        }
    }

    private static BigInteger? Int(object? x)
    {
        switch (x)
        {
            case null: return null;
            case string s when s.Length == 0: return null;
            case bool b: return b ? BigInteger.One : BigInteger.Zero;
            case BigInteger i: return i;
            case double d: return double.IsFinite(d) ? new BigInteger(Math.Truncate(d)) : null;
            case string s:
                return BigInteger.TryParse(s.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v) ? v : null;
            default: return null;
        }
    }

    private static List<string> Names(PyDict row)
    {
        var o = new List<string>();
        foreach (var k in NameKeys) if (row.Get(k) is string s && s.Length > 0) o.Add(Norm(s));
        return o;
    }

    private static bool Match(PyDict row, string? q, BigInteger? pid)
    {
        if (pid is not null)
        {
            object? rp = row.ContainsKey("pid") ? row["pid"] : row.Get("Pid");
            if (!PyEq(rp, pid.Value)) return false;
        }
        if (!string.IsNullOrEmpty(q))
        {
            int ql = CodePoints(q);
            if (!Names(row).Any(n => n == q || (ql >= 4 && n.Contains(q, StringComparison.Ordinal)))) return false;
        }
        return true;
    }

    private double? Sec(object? t)
    {
        if (Ticks(t) is not { } x || _markTicks is null) return null;
        return (double)(x.Ticks - _markTicks.Value) / 1e7;
    }

    private static string Group(PyDict e)
    {
        string name = e.Get("payload") is PyDict p && p.Get("ev") is string s ? s : "";
        return name.Length > 0 ? Str(e.Get("source")) + ":" + name : Str(e.Get("source"));
    }

    private static bool InWindow(double? s, double? lo, double? hi)
    {
        if (lo is not null && (s is null || s.Value < lo.Value)) return false;
        if (hi is not null && (s is null || s.Value > hi.Value)) return false;
        return true;
    }

    private static string N0(long n) => n.ToString("N0", CultureInfo.InvariantCulture);
    private static string F1(double? x) => x is null ? "-" : "@" + PyFormat.Fixed(x.Value, 1);

    private IEnumerable<(PyDict E, double? S)> Rows()
    {
        for (int i = 0; i < _events.Count; i++)
            if (_events[i] is PyDict e) yield return (e, _secs[i]);
    }

    // ================================================================ 목차
    private sealed class Proc
    {
        public readonly List<object?> Pids = [];
        public readonly HashSet<string> PidKeys = new(StringComparer.Ordinal);
        public readonly List<double?> Start = [], Stop = [];
        public int Loads, Samples, TopCpu;
        public readonly OrderedCounter Other = new();
        public void AddPid(object? p) { if (PidKeys.Add(HashKey(p))) Pids.Add(p); }
        public long Weight => Other.Sum * 100L + (Start.Count > 0 ? 30 : 0) + (Stop.Count > 0 ? 30 : 0) + Loads + TopCpu * 3L;
    }

    /// <summary>Python 의 Counter: 넣은 순서를 기억하고, most_common() 은 개수가 같으면 넣은 순서.</summary>
    private sealed class OrderedCounter
    {
        private readonly List<string> _order = [];
        private readonly Dictionary<string, int> _n = new(StringComparer.Ordinal);
        public void Add(string k) { if (_n.TryGetValue(k, out int v)) _n[k] = v + 1; else { _n[k] = 1; _order.Add(k); } }
        public int Sum => _n.Values.Sum();
        public int Count => _order.Count;
        public IEnumerable<(string Key, int N)> MostCommon() => _order.Select(k => (k, _n[k])).OrderByDescending(x => x.Item2);
    }

    public string Index()
    {
        var groups = new OrderedCounter();
        var first = new Dictionary<string, double>(StringComparer.Ordinal);
        var last = new Dictionary<string, double>(StringComparer.Ordinal);
        var procOrder = new List<string>();
        var procs = new Dictionary<string, Proc>(StringComparer.Ordinal);
        Proc P(string k) { if (!procs.TryGetValue(k, out var d)) { d = new Proc(); procs[k] = d; procOrder.Add(k); } return d; }
        int nSamples = 0, nRes = 0;
        foreach (var (e, s) in Rows())
        {
            string g = Group(e);
            groups.Add(g);
            if (s is not null)
            {
                first.TryAdd(g, s.Value);
                last[g] = s.Value;
            }
            if (e.Get("payload") is not PyDict p) continue;
            object? src = e.Get("source");
            if (src is string ss && ss == "processes")
            {
                nSamples++;
                foreach (var r in p.Get("processes") as List<object?> ?? [])
                    if (r is PyDict rd && Truthy(rd.Get("name")))
                    {
                        var d = P(Norm(rd["name"]));
                        d.AddPid(rd.Get("pid"));
                        d.Samples++;
                    }
                continue;
            }
            if (src is string sr && sr == "resources")
            {
                nRes++;
                foreach (var r in p.Get("topCpu") as List<object?> ?? [])
                    if (r is PyDict rd && Truthy(rd.Get("Name")))
                    {
                        var d = P(Norm(rd["Name"]));
                        d.AddPid(rd.Get("Pid"));
                        d.TopCpu++;
                    }
                continue;
            }
            var names = Names(p);
            if (names.Count == 0) continue;
            var dd = P(names[0]);
            if (p.Get("pid") is not null) dd.AddPid(p.Get("pid"));
            object? ev = p.Get("ev");
            if (ev is string evs && evs == "processStart") dd.Start.Add(s);
            else if (ev is string evp && evp == "processStop") dd.Stop.Add(s);
            else if (ev is string evi && evi == "imageLoad") dd.Loads++;
            else dd.Other.Add(g);
        }

        double? lo = first.Count > 0 ? first.Values.Min() : null;
        double? hi = last.Count > 0 ? last.Values.Max() : null;
        var outL = new List<string>
        {
            $"[idx] 원본 기록의 목차 — 마킹 {Str(_mark)}. 기록된 이벤트 {_events.Count}개({F1(lo)} ~ {F1(hi)}초, 마킹 기준). 값은 도구로 읽습니다.",
            "출처:이벤트 — 개수 (처음 ~ 마지막, 마킹으로부터의 초)",
        };
        foreach (var (g, n) in groups.MostCommon())
            outL.Add($"  {g} — {n} ({F1(first.TryGetValue(g, out var f0) ? f0 : null)} ~ {F1(last.TryGetValue(g, out var l0) ? l0 : null)})");

        static string When(List<double?> xs0)
        {
            var xs = xs0.Where(x => x is not null).Select(x => x!.Value).ToList();
            if (xs.Count == 0) return "0";
            return xs.Count == 1 ? $"1(@{PyFormat.Fixed(xs[0], 1)})" : $"{xs.Count}(@{PyFormat.Fixed(xs.Min(), 1)}~@{PyFormat.Fixed(xs.Max(), 1)})";
        }
        var rows = procOrder.Select(k => (Key: k, D: procs[k])).OrderByDescending(x => x.D.Weight).ToList();   // 안정 정렬 = sorted(reverse=True)
        var busy = rows.Where(x => x.D.Weight > 0).ToList();
        var rest = rows.Where(x => x.D.Weight == 0).Select(x => x.Key).ToList();
        outL.Add($"프로세스(이름별) — pid · 시작 횟수(때) · 끝 횟수(때) · DLL 로드 수 · 프로세스 표본에 든 횟수(표본 {nSamples}개) · 자원 표본의 CPU 상위 목록에 든 횟수(표본 {nRes}개) · 그 밖의 이벤트 수");
        foreach (var (k, d) in busy.Take(50))
        {
            var pids = PySort(d.Pids.Where(x => x is not null).ToList());
            string pidS = string.Join(",", pids.Take(6).Select(Str)) + (pids.Count > 6 ? $" 외 {pids.Count - 6}" : "");
            string other = string.Join(" ", d.Other.MostCommon().Select(x => $"{x.Key}×{x.N}"));
            outL.Add($"  {k} | pid {(pidS.Length > 0 ? pidS : "-")} | 시작 {When(d.Start)} | 끝 {When(d.Stop)} | DLL {d.Loads} | 표본 {d.Samples} | CPU 상위 {d.TopCpu}" + (other.Length > 0 ? $" | {other}" : ""));
        }
        var more = busy.Skip(50).Select(x => x.Key).Concat(rest).ToList();
        if (more.Count > 0)
        {
            string names = string.Join(", ", more);
            outL.Add($"  그 밖에 표본에만 있는 프로세스 {more.Count}개: " + (CodePoints(names) > 1500 ? CpPrefix(names, 1500) + " …" : names));
        }
        var el = new List<(string Key, object? A, object? B, object? C)>();
        var elN = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (e, _) in Rows())
        {
            if (e.Get("source") is string s0 && s0 == "eventlog" && e.Get("payload") is PyDict p)
            {
                string key = HashKey(p.Get("log")) + "\u0001" + HashKey(p.Get("id")) + "\u0001" + HashKey(p.Get("provider"));
                if (elN.TryGetValue(key, out int v)) elN[key] = v + 1;
                else { elN[key] = 1; el.Add((key, p.Get("log"), p.Get("id"), p.Get("provider"))); }
            }
        }
        if (el.Count > 0)
        {
            outL.Add("이벤트 로그 — 로그 · ID · 제공자 · 개수");
            foreach (var x in el.OrderByDescending(x => elN[x.Key])) outL.Add($"  {Str(x.A)} · {Str(x.B)} · {Str(x.C)} · {elN[x.Key]}");
        }
        outL.Add("마킹 시점의 상태 조회(raw_snapshot 의 section) — " + string.Join(", ", _sn.Keys.Select(k => $"{k}({N0(CodePoints(WritePy(_sn[k])))}자)")));
        return string.Join("\n", outL);
    }

    /// <summary>sorted(): 숫자는 값으로, 글은 코드 포인트 순(Python 이라면 섞여 있을 때 멈춘다 — 숫자를 앞에 둔다).</summary>
    private static List<object?> PySort(List<object?> xs) =>
        xs.OrderBy(x => x is string ? 1 : 0)
          .ThenBy(x => x switch { BigInteger i => (double)i, double d => d, bool b => b ? 1.0 : 0.0, _ => 0.0 })
          .ThenBy(x => x as string ?? "", CodePointComparer.Instance)
          .ToList();

    private static string CpPrefix(string s, int n)
    {
        var sb = new StringBuilder();
        int i = 0;
        foreach (var r in s.EnumerateRunes()) { if (i++ >= n) break; sb.Append(r.ToString()); }
        return sb.ToString();
    }

    // ================================================================ 조각
    private string Text(List<object?> events, PyDict snapshot)
    {
        var sub = new PyDict();
        sub["markTime"] = _mark;
        sub["events"] = events;
        try
        {
            var c = Compact(sub, snapshot);
            string text = Write(c);
            if (CheckObjects(sub, snapshot, text)) return text;
        }
        catch (Exception e) when (e is InvalidOperationException or InvalidCastException or KeyNotFoundException or NullReferenceException or ArgumentException or FormatException)
        {
        }
        var all = new PyDict();
        all["markTime"] = _mark;
        all["events"] = events;
        all["snapshot"] = snapshot;
        return Write(all);
    }

    private string Serve(string head, List<object?> events, PyDict? snapshot = null)
    {
        Served++;
        string tag = $"[raw{Served}]";
        snapshot = snapshot is { Count: > 0 } ? snapshot : new PyDict();
        if (events.Count == 0 && snapshot.Count == 0) return $"{tag} {head}\n일치하는 기록이 없습니다.";
        string body = Text(events, snapshot);
        int piece = AiPrompt.AgentLimits.PieceChars;
        if (CodePoints(body) <= piece)
            return events.Count > 0 ? $"{tag} {head} — {events.Count}행\n{body}" : $"{tag} {head}\n{body}";
        if (events.Count == 0)
        {
            object? sec = snapshot[snapshot.Keys[0]];
            string keys = sec is PyDict sd ? string.Join(", ", sd.Keys.Select(k => $"{k}({N0(CodePoints(WritePy(sd[k])))}자)")) : "";
            return $"{tag} {head}\n이 부분은 {N0(CodePoints(body))}자라 한 번에 줄 수 없습니다. process 로 좁혀 다시 읽으세요." + (keys.Length > 0 ? $" 들어 있는 칸: {keys}" : "");
        }
        var order = Enumerable.Range(0, events.Count)
            .OrderBy(i => Sec(events[i] is PyDict d ? d.Get("t") : null) is { } s ? Math.Abs(s) : 1e9).ToList();
        int loK = 1, hiK = events.Count;
        while (loK < hiK)
        {
            int mid = (loK + hiK + 1) / 2;
            if (CodePoints(Text(order.Take(mid).OrderBy(i => i).Select(i => events[i]).ToList(), snapshot)) <= piece) loK = mid;
            else hiK = mid - 1;
        }
        var keep = order.Take(loK).OrderBy(i => i).Select(i => events[i]).ToList();
        return $"{tag} {head} — 일치 {events.Count}행 가운데 마킹에 가까운 {loK}행만 적었습니다(나머지 {events.Count - loK}행은 시간 구간 · 프로세스 · 낱말로 좁혀 다시 읽을 수 있습니다)\n"
               + Text(keep, snapshot);
    }

    private string NoMatchHint(string q)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (e, _) in Rows())
        {
            if (e.Get("payload") is not PyDict p) continue;
            foreach (var n in Names(p)) names.Add(n);
            var lists = (p.Get("processes") as List<object?> ?? []).Concat(p.Get("topCpu") as List<object?> ?? []);
            foreach (var r in lists) if (r is PyDict rd) foreach (var n in Names(rd)) names.Add(n);
        }
        var close = PyDifflib.GetCloseMatches(q, names.OrderBy(x => x, CodePointComparer.Instance), 5, 0.5);
        return close.Count > 0 ? $" 비슷한 이름: {string.Join(", ", close)}" : "";
    }

    private string ReadEvents(PyDict a)
    {
        object? src = Truthy(a.Get("source")) ? a.Get("source") : null;
        object? ev = Truthy(a.Get("ev")) ? a.Get("ev") : null;
        string? q = Norm(a.Get("process")) is { Length: > 0 } qq ? qq : null;
        BigInteger? pid = Int(a.Get("pid"));
        double? lo = Num(a.Get("from_sec")), hi = Num(a.Get("to_sec"));
        string? needle = (Truthy(a.Get("contains")) ? Str(a.Get("contains")) : "").ToLowerInvariant() is { Length: > 0 } nn ? nn : null;
        bool srcIs(string s) => src is string x && x == s;
        if ((srcIs("processes") || srcIs("resources")) && (q is not null || pid is not null)) return ReadProcess(a);
        if (srcIs("processes") && needle is null)
        {
            Served++;
            return $"[raw{Served}] processes 표본은 한 번에 수만 자입니다. raw_process 로 프로세스를 정해 읽거나 contains 로 좁히세요.";
        }
        var rows = new List<object?>();
        foreach (var (e, s) in Rows())
        {
            if (src is not null && !PyEq(e.Get("source"), src)) continue;
            var p = e.Get("payload") as PyDict;
            if (ev is not null && !(p is not null && PyEq(p.Get("ev"), ev))) continue;
            if (!InWindow(s, lo, hi)) continue;
            if ((q is not null || pid is not null) && !(p is not null && Match(p, q, pid))) continue;
            if (needle is not null && !WritePy(e).ToLowerInvariant().Contains(needle, StringComparison.Ordinal)) continue;
            rows.Add(e);
        }
        string? span = lo is not null || hi is not null
            ? "@" + (lo is null ? "" : PyFormat.G(lo.Value)) + "~" + (hi is null ? "" : "@" + PyFormat.G(hi.Value)) + "초"
            : null;
        var parts = new[] { src is null ? "모든 출처" : Str(src), ev is null ? null : Str(ev), q is null ? null : $"프로세스 {q}", pid is null ? null : $"pid {pid}", span,
                            needle is null ? null : $"'{needle}' 포함" };
        string head = $"원본 이벤트({string.Join(" · ", parts.Where(x => !string.IsNullOrEmpty(x)))})";
        if (rows.Count == 0 && q is not null) head += "." + NoMatchHint(q);
        return Serve(head, rows);
    }

    private string ReadProcess(PyDict a)
    {
        string? q = Norm(a.Get("process")) is { Length: > 0 } qq ? qq : null;
        BigInteger? pid = Int(a.Get("pid"));
        double? lo = Num(a.Get("from_sec")), hi = Num(a.Get("to_sec"));
        if (q is null && pid is null)
        {
            Served++;
            return $"[raw{Served}] process(이름) 나 pid 를 주세요.";
        }
        var rows = new List<object?>();
        int loads = 0, nS = 0, nC = 0, nO = 0;
        foreach (var (e, s) in Rows())
        {
            if (!InWindow(s, lo, hi)) continue;
            if (e.Get("payload") is not PyDict p) continue;
            object? src = e.Get("source");
            if (src is string s1 && s1 == "processes")
            {
                var pr = (p.Get("processes") as List<object?> ?? []).Where(r => r is PyDict rd && Match(rd, q, pid)).ToList();
                var md = (p.Get("modules") as List<object?> ?? []).Where(r => r is PyDict rd && Match(rd, q, pid)).ToList();
                if (pr.Count > 0 || md.Count > 0)
                {
                    nS++;
                    var np = new PyDict();
                    np["processes"] = pr;
                    np["modules"] = md;
                    np["fgPid"] = p.Get("fgPid");
                    rows.Add(Event(e.Get("t"), "processes", np));
                }
            }
            else if (src is string s2 && s2 == "resources")
            {
                var tc = (p.Get("topCpu") as List<object?> ?? []).Where(r => r is PyDict rd && Match(rd, q, pid)).ToList();
                if (tc.Count > 0)
                {
                    nC++;
                    var np = new PyDict();
                    np["topCpu"] = tc;
                    np["cpuTotalPct"] = p.Get("cpuTotalPct");
                    rows.Add(Event(e.Get("t"), "resources", np));
                }
            }
            else if (Match(p, q, pid) && (Names(p).Count > 0 || pid is not null))
            {
                if (p.Get("ev") is string evn && evn == "imageLoad") loads++;
                else { nO++; rows.Add(e); }
            }
        }
        string who = string.Join(" · ", new[] { q, pid is null ? null : $"pid {pid}" }.Where(x => !string.IsNullOrEmpty(x)));
        string head = $"{who} 의 기록 — 프로세스 표본 {nS}개 · CPU 상위 표본 {nC}개 · 그 밖의 이벤트 {nO}개"
                      + $"(표본에서는 이 프로세스의 행만 남기고 다른 프로세스의 행은 뺐습니다. 값은 기록 그대로). DLL 로드 {loads}개는 raw_events(ev=imageLoad, process=…) 로 읽습니다";
        if (rows.Count == 0 && loads == 0 && q is not null) head += "." + NoMatchHint(q);
        return Serve(head, rows);
    }

    private static PyDict Event(object? t, string source, PyDict payload)
    {
        var d = new PyDict();
        d["t"] = t;
        d["source"] = source;
        d["payload"] = payload;
        return d;
    }

    private string ReadSnapshot(PyDict a)
    {
        string section = Truthy(a.Get("section")) ? Str(a.Get("section")) : "";
        string? q = Norm(a.Get("process")) is { Length: > 0 } qq ? qq : null;
        if (!_sn.ContainsKey(section))
        {
            Served++;
            return $"[raw{Served}] 상태 조회에 '{section}' 칸이 없습니다. 있는 칸: " + string.Join(", ", _sn.Keys);
        }
        object? piece = _sn[section];
        if (q is not null)
        {
            object? Filt(object? x)
            {
                if (x is List<object?> l)
                    return l.Count > 0 && l.All(i => i is PyDict) ? l.Where(i => Match((PyDict)i!, q, null)).ToList() : l;
                if (x is PyDict d)
                {
                    var o = new PyDict();
                    foreach (var k in d.Keys) o[k] = Filt(d[k]);
                    return o;
                }
                return x;
            }
            piece = Filt(piece);
        }
        string head = $"마킹 시점의 상태 조회 '{section}'" + (q is not null ? $"(프로세스 {q} 의 행만)" : "");
        var snap = new PyDict();
        snap[section] = piece;
        return Serve(head, [], snap);
    }

    /// <summary>AI 창에 보일 한 줄: 무엇을 읽었는지(도구 이름 대신 쉬운 말).</summary>
    public static string Describe(string tool, string inputJson)
    {
        PyDict a;
        try { a = Parse(string.IsNullOrWhiteSpace(inputJson) ? "{}" : inputJson) as PyDict ?? new PyDict(); }
        catch (System.Text.Json.JsonException) { a = new PyDict(); }
        string Part(string k, string label) => Truthy(a.Get(k)) ? $"{label} {Str(a.Get(k))}" : "";
        string span = Truthy(a.Get("from_sec")) || Truthy(a.Get("to_sec"))
            ? $"{(Truthy(a.Get("from_sec")) ? Str(a.Get("from_sec")) : "")}~{(Truthy(a.Get("to_sec")) ? Str(a.Get("to_sec")) : "")}초" : "";
        string J(params string[] xs) => string.Join(" · ", xs.Where(x => x.Length > 0));
        return tool switch
        {
            "raw_index" => "원본의 목차",
            "raw_events" => "이벤트(" + (J(Part("source", "출처"), Part("ev", "종류"), Part("process", "프로세스"), Part("pid", "pid"), span, Part("contains", "낱말")) is { Length: > 0 } s ? s : "전부") + ")",
            "raw_process" => "프로세스의 기록(" + J(Part("process", ""), Part("pid", "pid"), span).Trim() + ")",
            "raw_snapshot" => $"상태 조회 '{Str(a.Get("section"))}'" + (Truthy(a.Get("process")) ? $"(프로세스 {Str(a.Get("process"))})" : ""),
            _ => tool,
        };
    }
}

/// <summary>Python 의 수 표기: f"{x:.1f}"(정확한 이진 값에서 반올림 — 같으면 짝수 쪽), f"{x:g}".</summary>
internal static class PyFormat
{
    private static (BigInteger Man, int Exp) Parts(double a)
    {
        long bits = BitConverter.DoubleToInt64Bits(a);
        int exp = (int)((bits >> 52) & 0x7FF);
        long man = bits & 0xFFFFFFFFFFFFFL;
        if (exp == 0) exp = 1; else man |= 1L << 52;
        return (new BigInteger(man), exp - 1075);                     // a = man * 2^exp
    }

    /// <summary>num / den 을 가장 가까운 정수로, 딱 가운데면 짝수 쪽.</summary>
    private static BigInteger RoundHalfEven(BigInteger num, BigInteger den)
    {
        var q = BigInteger.DivRem(num, den, out var r);
        int c = (r * 2).CompareTo(den);
        return c > 0 || (c == 0 && !q.IsEven) ? q + 1 : q;
    }

    /// <summary>a * 10^k 를 반올림한 정수 (a ≥ 0).</summary>
    private static BigInteger Scaled(double a, int k)
    {
        var (man, exp) = Parts(a);
        BigInteger num = man, den = BigInteger.One;
        if (k >= 0) num *= BigInteger.Pow(10, k); else den *= BigInteger.Pow(10, -k);
        if (exp >= 0) num <<= exp; else den <<= -exp;
        return RoundHalfEven(num, den);
    }

    public static string Fixed(double x, int digits)
    {
        if (double.IsNaN(x)) return "nan";
        if (double.IsInfinity(x)) return x > 0 ? "inf" : "-inf";
        bool neg = double.IsNegative(x);
        string s = Scaled(Math.Abs(x), digits).ToString(CultureInfo.InvariantCulture).PadLeft(digits + 1, '0');
        string res = digits > 0 ? s[..^digits] + "." + s[^digits..] : s;
        return (neg ? "-" : "") + res;
    }

    public static string G(double x, int precision = 6)
    {
        if (double.IsNaN(x)) return "nan";
        if (double.IsInfinity(x)) return x > 0 ? "inf" : "-inf";
        bool neg = double.IsNegative(x);
        double a = Math.Abs(x);
        if (a == 0) return neg ? "-0" : "0";
        int e10 = (int)Math.Floor(Math.Log10(a));
        BigInteger q = Scaled(a, precision - 1 - e10);
        BigInteger lowB = BigInteger.Pow(10, precision - 1), highB = BigInteger.Pow(10, precision);
        while (q >= highB) { e10++; q = Scaled(a, precision - 1 - e10); }
        while (q < lowB) { e10--; q = Scaled(a, precision - 1 - e10); }
        string digits = q.ToString(CultureInfo.InvariantCulture);       // precision 자리, 첫 자리는 0 이 아니다
        string body;
        if (e10 >= -4 && e10 < precision)
        {
            if (e10 >= 0)
            {
                string intPart = digits[..(e10 + 1)], frac = digits[(e10 + 1)..].TrimEnd('0');
                body = frac.Length > 0 ? intPart + "." + frac : intPart;
            }
            else
            {
                string frac = (new string('0', -e10 - 1) + digits).TrimEnd('0');
                body = "0." + frac;
            }
        }
        else
        {
            string mant = digits[..1], rest = digits[1..].TrimEnd('0');
            body = (rest.Length > 0 ? mant + "." + rest : mant) + "e" + (e10 < 0 ? "-" : "+") + Math.Abs(e10).ToString("00", CultureInfo.InvariantCulture);
        }
        return (neg ? "-" : "") + body;
    }
}

/// <summary>Python 의 문자열 비교(코드 포인트 순).</summary>
internal sealed class CodePointComparer : IComparer<string>
{
    public static readonly CodePointComparer Instance = new();
    public int Compare(string? x, string? y)
    {
        if (x is null || y is null) return string.CompareOrdinal(x, y);
        var a = x.EnumerateRunes().GetEnumerator();
        var b = y.EnumerateRunes().GetEnumerator();
        while (true)
        {
            bool ha = a.MoveNext(), hb = b.MoveNext();
            if (!ha || !hb) return ha == hb ? 0 : (ha ? 1 : -1);
            int c = a.Current.Value.CompareTo(b.Current.Value);
            if (c != 0) return c;
        }
    }
}

/// <summary>Python difflib.get_close_matches 를 그대로 옮긴 것(비슷한 프로세스 이름을 알려 줄 때). 코드 포인트 단위.</summary>
internal static class PyDifflib
{
    public static List<string> GetCloseMatches(string word, IEnumerable<string> possibilities, int n = 5, double cutoff = 0.5)
    {
        var b = word.EnumerateRunes().Select(r => r.Value).ToArray();
        var sm = new SequenceMatcher(b);
        var result = new List<(double Score, string X)>();
        foreach (var x in possibilities)
        {
            sm.SetSeq1(x.EnumerateRunes().Select(r => r.Value).ToArray());
            if (sm.RealQuickRatio() >= cutoff && sm.QuickRatio() >= cutoff && sm.Ratio() >= cutoff) result.Add((sm.Ratio(), x));
        }
        return result.OrderByDescending(t => t.Score).ThenByDescending(t => t.X, CodePointComparer.Instance).Take(n).Select(t => t.X).ToList();
    }

    private sealed class SequenceMatcher
    {
        private int[] _a = [];
        private readonly int[] _b;
        private readonly Dictionary<int, List<int>> _b2j = [];
        private Dictionary<int, int>? _fullBCount;

        public SequenceMatcher(int[] b)
        {
            _b = b;
            for (int i = 0; i < b.Length; i++)
            {
                if (!_b2j.TryGetValue(b[i], out var l)) _b2j[b[i]] = l = [];
                l.Add(i);
            }
            int nb = b.Length;
            if (nb >= 200)                                            // autojunk: 자주 나오는 원소는 색인에서 뺀다
            {
                int ntest = nb / 100 + 1;
                foreach (var k in _b2j.Where(kv => kv.Value.Count > ntest).Select(kv => kv.Key).ToList()) _b2j.Remove(k);
            }
        }

        public void SetSeq1(int[] a) => _a = a;

        private (int I, int J, int K) FindLongestMatch(int alo, int ahi, int blo, int bhi)
        {
            int besti = alo, bestj = blo, bestsize = 0;
            var j2len = new Dictionary<int, int>();
            for (int i = alo; i < ahi; i++)
            {
                var newj2len = new Dictionary<int, int>();
                if (_b2j.TryGetValue(_a[i], out var js))
                    foreach (int j in js)
                    {
                        if (j < blo) continue;
                        if (j >= bhi) break;
                        int k = (j2len.TryGetValue(j - 1, out int v) ? v : 0) + 1;
                        newj2len[j] = k;
                        if (k > bestsize) { besti = i - k + 1; bestj = j - k + 1; bestsize = k; }
                    }
                j2len = newj2len;
            }
            while (besti > alo && bestj > blo && _a[besti - 1] == _b[bestj - 1]) { besti--; bestj--; bestsize++; }
            while (besti + bestsize < ahi && bestj + bestsize < bhi && _a[besti + bestsize] == _b[bestj + bestsize]) bestsize++;
            return (besti, bestj, bestsize);
        }

        private int Matches()
        {
            int total = 0;
            var queue = new Stack<(int, int, int, int)>();
            queue.Push((0, _a.Length, 0, _b.Length));
            while (queue.Count > 0)
            {
                var (alo, ahi, blo, bhi) = queue.Pop();
                var (i, j, k) = FindLongestMatch(alo, ahi, blo, bhi);
                if (k == 0) continue;
                total += k;
                if (alo < i && blo < j) queue.Push((alo, i, blo, j));
                if (i + k < ahi && j + k < bhi) queue.Push((i + k, ahi, j + k, bhi));
            }
            return total;
        }

        private double Calc(int matches) => _a.Length + _b.Length > 0 ? 2.0 * matches / (_a.Length + _b.Length) : 1.0;

        public double Ratio() => Calc(Matches());

        public double QuickRatio()
        {
            if (_fullBCount is null)
            {
                _fullBCount = [];
                foreach (int x in _b) _fullBCount[x] = (_fullBCount.TryGetValue(x, out int v) ? v : 0) + 1;
            }
            var avail = new Dictionary<int, int>();
            int matches = 0;
            foreach (int x in _a)
            {
                int numb = avail.TryGetValue(x, out int v) ? v : (_fullBCount.TryGetValue(x, out int f) ? f : 0);
                avail[x] = numb - 1;
                if (numb > 0) matches++;
            }
            return Calc(matches);
        }

        public double RealQuickRatio() => Calc(Math.Min(_a.Length, _b.Length));
    }
}
