using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CrashAnalyzer.Ai;

/// <summary>
/// 원본 기록(events.json + snapshot.json)을 값을 하나도 빼지 않고 짧게 다시 적는다 (2026-12-04, 정태웅: "입력 토큰 초과는 프로그램 내에서
/// 압축이 필요해보임" → "보내기 전 크기 재기 + 무손실 표기 진행"). 평가 도구 eval/raw_compact.py 를 그대로 옮긴 것이고, 같은 입력에서 같은 글을
/// 낸다는 시험이 있다(CrashAnalyzer.Ai.Tests/golden-raw — eval/export_raw_golden.py 가 쓴다).
///
/// 적는 방식만 바꾼다: 표(키는 한 번) · 시각(마킹으로부터의 초) · 폴더 사전 · 프로세스 표본은 바뀐 것만 · 이벤트를 출처별로 묶고 한 프로세스의
/// 행은 그 프로세스 아래로. 무엇이 원인인지 고르거나 버리는 일은 하지 않는다(그것은 수집기의 요약과 엔진의 몫).
/// <see cref="Check"/> 가 짧게 적은 글을 되돌려 원본과 같은지 본다 — 같지 않으면 쓰지 않는다.
///
/// 시험용 66건(12/4): 토큰 1/3.6~1/4, 모델의 입력 한도(100만 토큰)를 넘던 6건이 0건으로. 다만 원본을 주는 쪽(짧게 적어도)은 요약 + 엔진의
/// 진단보다 덜 맞혔다(같은 모델에서 44 대 53/55) — 제품의 기본은 요약이고, 이것은 사용자가 원본까지 보내기로 고를 때 쓴다.
/// </summary>
public static class RawCompact
{
    public const string Missing = "~-";     // 표: 그 행에 그 칸이 없다
    public const string Gone = "~x";        // 표본: 앞 표본에 있던 칸이 없어졌다
    private static readonly string[] Sampled = ["processes"];

    /// <summary>모델에게 주는 읽는 법(평가의 방법 A2c 와 같은 글 — eval/cases.py A2C_GUIDE).</summary>
    // 줄 끝을 LF 로 맞춘다(2026-12-05): 이 PC 의 Git 은 꺼낼 때 CRLF 로 바꾼다(core.autocrlf). 원본 문자열 · 자원 파일이 그대로 실리면
    // AI 에 나가는 글이 평가 때 잰 글(LF)과 줄 끝만 달라진다 — 12/5 저녁 RawCompact 시험 하나가 그것으로 실패했다.
    public static readonly string Guide = """
        아래는 수집기가 마킹 전 5분~후 30초 동안 모은 원시 기록(events.json)과 마킹 시점의 상태 조회(snapshot.json)를, 값을 하나도 빼지 않고 짧게 다시 적은 것입니다. 읽는 법:
        - {"~cols":[열 이름…],"~rows":[[값…],…]} 은 표입니다. 각 행은 열 순서대로 값을 적었고, "~-" 는 그 행에 그 칸이 없다는 뜻입니다.
        - "@-35.2" 같은 시각은 마킹 시각(~mark)으로부터의 초입니다(음수 = 마킹 전).
        - "$3\파일.dll" 의 "$3" 은 ~folders 사전에 적힌 폴더입니다.
        - events 는 "출처:이벤트 이름" 별로 묶었습니다. "~flat" 은 그 묶음의 행들이고, "~flat_by":["pid","proc"] 와 "~sets":[[pid, 이름, 행들],…] 는 한 프로세스의 행들을 그 프로세스 아래에 모은 것입니다.
        - processes 출처의 둘째 표본부터는 "~delta" 로 바로 앞 표본에서 달라진 것만 적었습니다: "~same" = 그대로인 칸, "~changed" = 바뀐 행(pid 와 바뀐 칸만), "~new" = 새 프로세스, "~gone" = 사라진 pid, "~x" = 없어진 칸, "~order":"kept" = 순서 그대로, "~keys" = 그 표본의 칸 이름.
        """.ReplaceLineEndings("\n");

    public sealed record Result(string Text, bool Lossless, int RawChars, string? Note);

    /// <summary>덤프 폴더(engine-snapshot.json 옆의 events.json · snapshot.json)를 짧게 적고 되돌리기를 확인한다. 원본이 없으면 Note 에 까닭.</summary>
    public static Result FromDumpFolder(string dumpDir)
    {
        string ev = Path.Combine(dumpDir, "events.json"), sn = Path.Combine(dumpDir, "snapshot.json");
        if (!File.Exists(ev) || !File.Exists(sn)) return new Result("", false, 0, "이 기록에는 원본(events.json · snapshot.json)이 없습니다");
        string evText = File.ReadAllText(ev), snText = File.ReadAllText(sn);
        try
        {
            string text = Compact(evText, snText);
            bool ok = Check(evText, snText, text);
            return new Result(text, ok, evText.Length + snText.Length, ok ? null : "짧게 적은 글을 되돌려 보니 원본과 달랐습니다");
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or InvalidCastException or FormatException or KeyNotFoundException
                                      or ArgumentException or NullReferenceException or OverflowException)
        {
            return new Result("", false, evText.Length + snText.Length, "짧게 적지 못했습니다: " + e.GetType().Name);
        }
    }

    /// <summary>모델에게 보내는 원본 부분(읽는 법 + 짧게 적은 글).</summary>
    public static string UserSection(string compactText) =>
        "\n\n## 원본 기록 (값을 빼지 않고 짧게 다시 적음)\n" + Guide.TrimEnd('\n') + "\n\n" + compactText;

    public static string Compact(string eventsJson, string snapshotJson) => Write(Compact(Parse(eventsJson), Parse(snapshotJson)));

    /// <summary>짧게 적은 글을 되돌려 원본과 같은지(이벤트는 시각 순으로 맞춘 뒤, 숫자는 Python 의 같음).</summary>
    public static bool Check(string eventsJson, string snapshotJson, string compactText)
    {
        try { return CheckObjects((PyDict)Parse(eventsJson)!, Parse(snapshotJson), compactText); }
        catch (Exception e) when (e is JsonException or InvalidCastException) { return false; }
    }

    /// <summary>eval/raw_compact.py check() — 이미 읽은 원본과, 그것을 짧게 적은 글.</summary>
    internal static bool CheckObjects(PyDict events, object? snapshot, string compactText)
    {
        try
        {
            var (ev2, sn2) = Decode((PyDict)Parse(compactText)!);
            static string Canon(object? x) => CanonJson(x);
            var a = ((List<object?>)events["events"]!).Select(Canon).OrderBy(x => x, StringComparer.Ordinal).ToList();
            var b = ((List<object?>)ev2["events"]!).Select(Canon).OrderBy(x => x, StringComparer.Ordinal).ToList();
            return PyEq(sn2, snapshot) && PyEq(Head(ev2), Head(events)) && a.SequenceEqual(b);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or InvalidCastException or KeyNotFoundException or FormatException or NullReferenceException or ArgumentException)
        {
            return false;
        }
    }

    private static PyDict Head(PyDict ev)
    {
        var h = new PyDict();
        foreach (var k in ev.Keys) if (k != "events") h[k] = ev[k];
        return h;
    }

    // ================================================================ 값의 모양 (Python 의 json.loads 결과와 같은 것)
    // 객체 = PyDict(넣은 순서를 지킨다), 배열 = List<object?>, 문자열 = string, 정수 = BigInteger, 실수 = double, 참거짓 = bool, null.

    public sealed class PyDict
    {
        private readonly List<string> _keys = [];
        private readonly Dictionary<string, object?> _map = new(StringComparer.Ordinal);
        public IReadOnlyList<string> Keys => _keys;
        public int Count => _keys.Count;
        public bool ContainsKey(string k) => _map.ContainsKey(k);
        public bool TryGet(string k, out object? v) => _map.TryGetValue(k, out v);
        public object? Get(string k) => _map.TryGetValue(k, out var v) ? v : null;
        public object? this[string k]
        {
            get => _map[k];
            set { if (!_map.ContainsKey(k)) _keys.Add(k); _map[k] = value; }
        }
        public void Remove(string k) { if (_map.Remove(k)) _keys.Remove(k); }
        public IEnumerable<KeyValuePair<string, object?>> Items => _keys.Select(k => new KeyValuePair<string, object?>(k, _map[k]));
    }

    internal static object? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 512 });
        return FromElement(doc.RootElement);
    }

    private static object? FromElement(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Object => FromObject(e),
        JsonValueKind.Array => e.EnumerateArray().Select(FromElement).ToList(),
        JsonValueKind.String => e.GetString(),
        JsonValueKind.Number => Number(e.GetRawText()),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null,
    };

    private static PyDict FromObject(JsonElement e)
    {
        var d = new PyDict();
        foreach (var p in e.EnumerateObject()) d[p.Name] = FromElement(p.Value);   // 같은 키가 또 오면 자리는 그대로, 값은 뒤의 것(Python)
        return d;
    }

    private static object Number(string raw) =>
        raw.IndexOfAny(['.', 'e', 'E']) < 0 && BigInteger.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var big)
            ? big
            : double.Parse(raw, NumberStyles.Float, CultureInfo.InvariantCulture);

    // ---- Python 의 == (1 == 1.0, True == 1, 객체는 키 순서와 상관없이)
    internal static bool PyEq(object? a, object? b)
    {
        if (a is null || b is null) return a is null && b is null;
        if (IsNum(a) && IsNum(b)) return NumEq(a, b);
        if (a is string sa) return b is string sb && string.Equals(sa, sb, StringComparison.Ordinal);
        if (a is List<object?> la) return b is List<object?> lb && la.Count == lb.Count && la.Zip(lb).All(p => PyEq(p.First, p.Second));
        if (a is PyDict da) return b is PyDict db && da.Count == db.Count && da.Keys.All(k => db.TryGet(k, out var v) && PyEq(da[k], v));
        return false;
    }

    private static bool IsNum(object x) => x is BigInteger or double or bool;

    private static bool NumEq(object a, object b)
    {
        if (a is double da && b is double db) return da == db;
        if (a is double d) return IntegralEq(d, AsInt(b));
        if (b is double d2) return IntegralEq(d2, AsInt(a));
        return AsInt(a) == AsInt(b);
    }

    private static BigInteger AsInt(object x) => x is bool t ? (t ? BigInteger.One : BigInteger.Zero) : (BigInteger)x;
    private static bool IntegralEq(double d, BigInteger i) => !double.IsNaN(d) && !double.IsInfinity(d) && Math.Floor(d) == d && new BigInteger(d) == i;

    /// <summary>Python 의 해시 키(같다고 보는 값은 같은 키): pid 로 행을 묶을 때 쓴다.</summary>
    internal static string HashKey(object? x) => x switch
    {
        null => "n",
        string s => "s:" + s,
        bool b => "i:" + (b ? "1" : "0"),
        BigInteger i => "i:" + i.ToString(CultureInfo.InvariantCulture),
        double d when !double.IsNaN(d) && !double.IsInfinity(d) && Math.Floor(d) == d => "i:" + new BigInteger(d).ToString(CultureInfo.InvariantCulture),
        double d => "f:" + EvidenceBundle.PyRepr(d),
        List<object?> => throw new InvalidOperationException("unhashable list"),
        _ => throw new InvalidOperationException("unhashable value"),
    };

    // ================================================================ 2. 시각
    private static readonly Regex Iso = new(@"^(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)(\.\d{1,7})?([+-]\d\d:\d\d)$", RegexOptions.CultureInvariant);
    private static readonly Regex Rel = new(@"^@-?\d+(\.\d+)?$", RegexOptions.CultureInvariant);

    internal static (long Ticks, string Tz)? Ticks(object? s)
    {
        if (s is not string str) return null;
        var m = Iso.Match(str);
        if (!m.Success) return null;
        if (!DateTime.TryParseExact(m.Groups[1].Value, "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)) return null;
        string frac = m.Groups[2].Success ? m.Groups[2].Value[1..] : "";
        return (dt.Ticks + long.Parse(frac.PadRight(7, '0'), CultureInfo.InvariantCulture), m.Groups[3].Value);
    }

    private static string IsoOf(long ticks, string tz)
    {
        long sec = ticks / 10_000_000, rest = ticks % 10_000_000;
        string frac = rest.ToString("D7", CultureInfo.InvariantCulture).TrimEnd('0');
        return new DateTime(sec * 10_000_000).ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) + (frac.Length > 0 ? "." + frac : "") + tz;
    }

    private sealed class Times(object? mark)
    {
        private readonly long _mark = Ticks(mark) is { } t ? t.Ticks : 0;
        private readonly string _tz = Ticks(mark) is { } t2 ? t2.Tz : "";

        public string Enc(string s)
        {
            if (Ticks(s) is not { } t || _mark == 0 || t.Tz != _tz) return s;
            long diff = t.Ticks - _mark;
            long abs = Math.Abs(diff), whole = abs / 10_000_000, frac = abs % 10_000_000;
            string num = (diff < 0 ? "-" : "") + whole.ToString(CultureInfo.InvariantCulture)
                         + (frac != 0 ? "." + frac.ToString("D7", CultureInfo.InvariantCulture).TrimEnd('0') : "");
            string outS = "@" + num;
            return Dec(outS) == s ? outS : s;
        }

        public string Dec(string s)
        {
            if (_mark == 0 || s.Length < 2 || s[0] != '@' || !Rel.IsMatch(s)) return s;
            decimal v = decimal.Parse(s[1..], NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
            return IsoOf(_mark + (long)decimal.Truncate(v * 10_000_000m), _tz);
        }
    }

    // ================================================================ 문자열 훑기 · 바꾸기 (값만 — 키는 그대로)
    private static void AllStr(object? x, List<string> outList)
    {
        switch (x)
        {
            case string s: outList.Add(s); break;
            case PyDict d: foreach (var k in d.Keys) AllStr(d[k], outList); break;
            case List<object?> l: foreach (var v in l) AllStr(v, outList); break;
        }
    }

    private static object? WalkStr(object? x, Func<string, string> f) => x switch
    {
        string s => f(s),
        PyDict d => Map(d, v => WalkStr(v, f)),
        List<object?> l => l.Select(v => WalkStr(v, f)).ToList(),
        _ => x,
    };

    private static PyDict Map(PyDict d, Func<object?, object?> f)
    {
        var o = new PyDict();
        foreach (var k in d.Keys) o[k] = f(d[k]);
        return o;
    }

    internal static int CodePoints(string s) => s.EnumerateRunes().Count();

    // ================================================================ 3. 폴더
    private static PyDict FolderDict(List<string> strs, int minUses = 3, int minLen = 12)
    {
        var order = new List<string>();
        var count = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var s in strs)
        {
            int i = s.LastIndexOf('\\');
            if (i < 0) continue;
            string dir = s[..i];
            if (CodePoints(dir) < minLen) continue;
            if (count.TryGetValue(dir, out int n)) count[dir] = n + 1; else { count[dir] = 1; order.Add(dir); }
        }
        var fd = new PyDict();
        int no = 0;
        foreach (var dir in order.OrderByDescending(d => count[d]).Where(d => count[d] >= minUses))   // 안정 정렬 = most_common()
            fd["$" + (++no).ToString(CultureInfo.InvariantCulture)] = dir;
        return fd;
    }

    // ================================================================ 1. 표
    private static object? ToTables(object? x)
    {
        switch (x)
        {
            case PyDict d: return Map(d, ToTables);
            case List<object?> l:
                if (l.Count >= 3 && l.All(r => r is PyDict))
                {
                    var cols = new List<string>();
                    foreach (PyDict r in l.Cast<PyDict>())
                        foreach (var k in r.Keys) if (!cols.Contains(k)) cols.Add(k);
                    var t = new PyDict();
                    t["~cols"] = cols.Select(c => (object?)c).ToList();
                    t["~rows"] = l.Cast<PyDict>().Select(r => (object?)cols.Select(c => r.TryGet(c, out var v) ? ToTables(v) : Missing).ToList()).ToList();
                    return t;
                }
                return l.Select(ToTables).ToList();
            default: return x;
        }
    }

    private static object? FromTables(object? x)
    {
        switch (x)
        {
            case PyDict d when d.Count == 2 && d.ContainsKey("~cols") && d.ContainsKey("~rows"):
                var cols = ((List<object?>)d["~cols"]!).Cast<string>().ToList();
                return ((List<object?>)d["~rows"]!).Select(row =>
                {
                    var o = new PyDict();
                    foreach (var (k, v) in cols.Zip((List<object?>)row!)) if (!(v is string s && s == Missing)) o[k] = FromTables(v);
                    return (object?)o;
                }).ToList();
            case PyDict d: return Map(d, FromTables);
            case List<object?> l: return l.Select(FromTables).ToList();
            default: return x;
        }
    }

    // ================================================================ 4. 표본
    private static List<(string Key, object? Pid, PyDict Row)>? ByPid(object? rows)
    {
        if (rows is not List<object?> l || l.Count == 0 || !l.All(r => r is PyDict d && d.ContainsKey("pid"))) return null;
        var outList = new List<(string, object?, PyDict)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (PyDict r in l.Cast<PyDict>())
        {
            string k = HashKey(r["pid"]);
            if (!seen.Add(k)) return null;
            outList.Add((k, r["pid"], r));
        }
        return outList;
    }

    private static PyDict Delta(PyDict prev, PyDict cur)
    {
        var o = new PyDict();
        var same = cur.Keys.Where(k => prev.TryGet(k, out var pv) && PyEq(pv, cur[k])).ToList();
        o["~same"] = same.Select(k => (object?)k).ToList();
        foreach (var k in cur.Keys)
        {
            if (same.Contains(k)) continue;
            var v = cur[k];
            var a = ByPid(prev.Get(k));
            var b = ByPid(v);
            if (a is null || b is null) { o[k] = v; continue; }
            var aMap = a.ToDictionary(x => x.Key, x => x.Row, StringComparer.Ordinal);
            var bKeys = b.Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
            var changed = new List<object?>();
            foreach (var (key, pid, r) in b)
            {
                if (!aMap.TryGetValue(key, out var ar) || PyEq(r, ar)) continue;
                var d = new PyDict();
                d["pid"] = pid;
                foreach (var f in r.Keys) if (!ar.TryGet(f, out var av) || !PyEq(av, r[f])) d[f] = r[f];
                foreach (var f in ar.Keys) if (!r.ContainsKey(f)) d[f] = Gone;
                changed.Add(d);
            }
            var order = ((List<object?>)v!).Cast<PyDict>().Select(r => r["pid"]).ToList();
            var expected = a.Where(x => bKeys.Contains(x.Key)).Select(x => x.Pid).Concat(b.Where(x => !aMap.ContainsKey(x.Key)).Select(x => x.Pid)).ToList();
            var dd = new PyDict();
            dd["~rows"] = "delta";
            dd["~gone"] = a.Where(x => !bKeys.Contains(x.Key)).Select(x => x.Pid).ToList();
            dd["~changed"] = changed;
            dd["~new"] = b.Where(x => !aMap.ContainsKey(x.Key)).Select(x => (object?)x.Row).ToList();
            dd["~order"] = order.Count == expected.Count && order.Zip(expected).All(p => PyEq(p.First, p.Second)) ? "kept" : order;
            o[k] = dd;
        }
        o["~keys"] = cur.Keys.Select(k => (object?)k).ToList();
        return o;
    }

    private static PyDict Undelta(PyDict prev, PyDict d)
    {
        var o = new PyDict();
        var same = ((List<object?>)d["~same"]!).Cast<string>().ToHashSet(StringComparer.Ordinal);
        foreach (string k in ((List<object?>)d["~keys"]!).Cast<string>())
        {
            if (same.Contains(k)) { o[k] = prev[k]; continue; }
            var v = d[k];
            if (!(v is PyDict vd && vd.TryGet("~rows", out var tag) && tag is string ts && ts == "delta")) { o[k] = v; continue; }
            var prevRows = ((List<object?>)prev[k]!).Cast<PyDict>().ToList();
            var a = new Dictionary<string, PyDict>(StringComparer.Ordinal);
            var aOrder = new List<string>();
            foreach (var r in prevRows) { string hk = HashKey(r["pid"]); a[hk] = Copy(r); aOrder.Add(hk); }
            foreach (var p in (List<object?>)vd["~gone"]!) a.Remove(HashKey(p));
            foreach (PyDict c in ((List<object?>)vd["~changed"]!).Cast<PyDict>())
            {
                var r = a[HashKey(c["pid"])];
                foreach (var f in c.Keys)
                {
                    if (c[f] is string gs && gs == Gone) r.Remove(f);
                    else r[f] = c[f];
                }
            }
            var newRows = ((List<object?>)vd["~new"]!).Cast<PyDict>().ToList();
            List<string> order = vd["~order"] is string os && os == "kept"
                ? aOrder.Where(a.ContainsKey).Concat(newRows.Select(r => HashKey(r["pid"]))).ToList()
                : ((List<object?>)vd["~order"]!).Select(HashKey).ToList();
            foreach (var r in newRows) a[HashKey(r["pid"])] = r;
            o[k] = order.Select(hk => (object?)a[hk]).ToList();
        }
        return o;
    }

    private static PyDict Copy(PyDict r)
    {
        var c = new PyDict();
        foreach (var k in r.Keys) c[k] = r[k];
        return c;
    }

    // ================================================================ 6. 평평하게 · 프로세스 아래로 (이벤트만)
    private static object Flatten(string group, List<object?> rows)
    {
        if (Sampled.Contains(group.Split(':')[0])) return rows;
        if (!rows.All(r => r is PyDict d && d.Count == 2 && d.ContainsKey("t") && d.ContainsKey("payload") && d["payload"] is PyDict p && !p.ContainsKey("t")))
            return rows;
        var flat = rows.Cast<PyDict>().Select(r =>
        {
            var f = new PyDict();
            f["t"] = r["t"];
            var p = (PyDict)r["payload"]!;
            foreach (var k in p.Keys) f[k] = p[k];
            return f;
        }).ToList();
        var by = new List<string>();
        if (flat.Count >= 20 && flat.All(r => r.ContainsKey("pid")))
        {
            by.Add("pid");
            foreach (var k in new[] { "proc", "name" })
            {
                if (!flat.All(r => r.ContainsKey(k))) continue;
                var seen = new Dictionary<string, object?>(StringComparer.Ordinal);
                bool consistent = true;
                foreach (var r in flat)
                {
                    string pk = HashKey(r["pid"]);
                    if (!seen.TryGetValue(pk, out var first)) { seen[pk] = r[k]; first = r[k]; }
                    if (!PyEq(first, r[k])) { consistent = false; break; }
                }
                if (consistent) by.Add(k);
            }
            var distinct = flat.Select(r => string.Join("\u0001", by.Select(k => HashKey(r[k])))).Distinct(StringComparer.Ordinal).Count();
            if (distinct * 4 > flat.Count) by.Clear();
        }
        var res = new PyDict();
        if (by.Count == 0) { res["~flat"] = flat.Select(r => (object?)r).ToList(); return res; }
        var sets = new List<(string Key, List<object?> KeyVals, List<object?> Rows)>();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var r in flat)
        {
            string key = string.Join("\u0001", by.Select(k => HashKey(r[k])));
            if (!index.TryGetValue(key, out int i)) { i = sets.Count; index[key] = i; sets.Add((key, by.Select(k => r[k]).ToList(), [])); }
            var rest = new PyDict();
            foreach (var k in r.Keys) if (!by.Contains(k)) rest[k] = r[k];
            sets[i].Rows.Add(rest);
        }
        res["~flat_by"] = by.Select(k => (object?)k).ToList();
        res["~sets"] = sets.Select(s => (object?)s.KeyVals.Concat([s.Rows]).ToList()).ToList();
        return res;
    }

    private static List<object?> Unflatten(object? v)
    {
        List<PyDict> flat;
        if (v is PyDict d && d.ContainsKey("~flat")) flat = ((List<object?>)d["~flat"]!).Cast<PyDict>().ToList();
        else if (v is PyDict d2 && d2.ContainsKey("~flat_by"))
        {
            var by = ((List<object?>)d2["~flat_by"]!).Cast<string>().ToList();
            flat = [];
            foreach (List<object?> s in ((List<object?>)d2["~sets"]!).Cast<List<object?>>())
                foreach (PyDict r in ((List<object?>)s[by.Count]!).Cast<PyDict>())
                {
                    var f = new PyDict();
                    for (int i = 0; i < by.Count; i++) f[by[i]] = s[i];
                    foreach (var k in r.Keys) f[k] = r[k];
                    flat.Add(f);
                }
        }
        else return (List<object?>)v!;
        return flat.Select(r =>
        {
            var e = new PyDict();
            e["t"] = r["t"];
            var p = new PyDict();
            foreach (var k in r.Keys) if (k != "t") p[k] = r[k];
            e["payload"] = p;
            return (object?)e;
        }).ToList();
    }

    // ================================================================ 덤프 전체
    internal static string PyStr(object? x) => x switch
    {
        null => "None",
        string s => s,
        bool b => b ? "True" : "False",
        BigInteger i => i.ToString(CultureInfo.InvariantCulture),
        double d => EvidenceBundle.PyRepr(d),
        _ => throw new InvalidOperationException("source is not a plain value"),
    };

    internal static PyDict Compact(object? eventsObj, object? snapshot)
    {
        var events = (PyDict)eventsObj!;
        var groups = new PyDict();
        var prev = new Dictionary<string, PyDict>(StringComparer.Ordinal);
        foreach (PyDict e in ((List<object?>)events["events"]!).Cast<PyDict>())
        {
            object? src = e.Get("source");
            var p = e.Get("payload") as PyDict;
            string name = p is not null && p.Get("ev") is string ev ? ev : "";
            var row = new PyDict();
            foreach (var k in e.Keys) if (k != "source") row[k] = e[k];
            if (name.Length > 0)
            {
                var np = new PyDict();
                foreach (var k in p!.Keys) if (k != "ev") np[k] = p[k];
                row["payload"] = np;
            }
            if (src is string ss && Sampled.Contains(ss) && p is not null)
            {
                if (prev.TryGetValue(ss, out var pp))
                {
                    var dd = new PyDict();
                    dd["~delta"] = Delta(pp, p);
                    row["payload"] = dd;
                }
                prev[ss] = p;
            }
            string g = name.Length > 0 ? PyStr(src) + ":" + name : PyStr(src);
            if (!groups.ContainsKey(g)) groups[g] = new List<object?>();
            ((List<object?>)groups[g]!).Add(row);
        }
        var body = new PyDict();
        body["events_head"] = Head(events);
        var evGroups = new PyDict();
        foreach (var g in groups.Keys) evGroups[g] = Flatten(g, (List<object?>)groups[g]!);
        body["events"] = evGroups;
        body["snapshot"] = snapshot;

        var original = new List<string>();
        AllStr(events, original);
        AllStr(snapshot, original);
        if (original.Any(s => s == Missing || s == Gone)) throw new InvalidOperationException($"the dump contains the string {Missing} or {Gone}");
        var strs = new List<string>();
        AllStr(body, strs);
        object? mark = events.ContainsKey("markTime") ? events["markTime"] : "";
        if (strs.Any(s => Rel.IsMatch(s))) mark = "";
        var fd = strs.Any(s => Regex.IsMatch(s, @"^\$\d+\\", RegexOptions.CultureInvariant)) ? new PyDict() : FolderDict(strs);
        var times = new Times(mark);
        object? b = WalkStr(body, times.Enc);
        if (fd.Count > 0)
        {
            var longestFirst = fd.Keys.Select(k => (Key: k, Dir: (string)fd[k]!)).OrderByDescending(x => CodePoints(x.Dir)).ToList();
            b = WalkStr(b, s =>
            {
                foreach (var (key, dir) in longestFirst)
                    if (s.StartsWith(dir + "\\", StringComparison.Ordinal)) return key + s[dir.Length..];
                return s;
            });
        }
        var outD = new PyDict();
        outD["~mark"] = mark;
        outD["~folders"] = fd;
        var tabled = (PyDict)ToTables(b)!;
        foreach (var k in tabled.Keys) outD[k] = tabled[k];
        return outD;
    }

    internal static (PyDict Events, object? Snapshot) Decode(PyDict c)
    {
        var rest = new PyDict();
        foreach (var k in c.Keys) if (!k.StartsWith('~')) rest[k] = c[k];
        object? body = FromTables(rest);
        var fd = (PyDict)c["~folders"]!;
        if (fd.Count > 0)
            body = WalkStr(body, s =>
            {
                var m = Regex.Match(s, @"^(\$\d+)\\", RegexOptions.CultureInvariant);
                return m.Success && fd.TryGet(m.Groups[1].Value, out var dir) ? (string)dir! + s[m.Groups[1].Value.Length..] : s;
            });
        body = WalkStr(body, new Times(c["~mark"]).Dec);
        var bd = (PyDict)body!;
        var evs = new List<PyDict>();
        var groups = (PyDict)bd["events"]!;
        foreach (var g in groups.Keys)
        {
            int colon = g.IndexOf(':');
            string src = colon >= 0 ? g[..colon] : g, name = colon >= 0 ? g[(colon + 1)..] : "";
            foreach (PyDict row in Unflatten(groups[g]).Cast<PyDict>())
            {
                var e = new PyDict();
                e["t"] = row["t"];
                e["source"] = src;
                foreach (var k in row.Keys) if (k != "t") e[k] = row[k];
                if (name.Length > 0 && e.Get("payload") is PyDict p)
                {
                    var np = new PyDict();
                    np["ev"] = name;
                    foreach (var k in p.Keys) np[k] = p[k];
                    e["payload"] = np;
                }
                evs.Add(e);
            }
        }
        evs = evs.OrderBy(e => Ticks(e["t"]) is { } t ? t.Ticks : 0).ToList();   // 안정 정렬
        var prev = new Dictionary<string, PyDict>(StringComparer.Ordinal);
        foreach (var e in evs)
        {
            if (e["source"] is string s && Sampled.Contains(s) && e.Get("payload") is PyDict p)
            {
                if (p.ContainsKey("~delta")) e["payload"] = Undelta(prev[s], (PyDict)p["~delta"]!);
                prev[s] = (PyDict)e["payload"]!;
            }
        }
        var head = (PyDict)bd["events_head"]!;
        var outE = new PyDict();
        foreach (var k in head.Keys) outE[k] = head[k];
        outE["events"] = evs.Select(x => (object?)x).ToList();
        return (outE, bd["snapshot"]);
    }

    // ================================================================ 쓰기 — Python 의 json.dumps(ensure_ascii=False, separators=(",", ":"))
    internal static string Write(object? x)
    {
        var sb = new StringBuilder();
        WriteTo(sb, x, sortKeys: false);
        return sb.ToString();
    }

    /// <summary>Python 의 json.dumps(x, ensure_ascii=False) — 기본 구분자(", " · ": "). 원본 읽기 도구(RawTools)가 길이를 재고 낱말을 찾을 때.</summary>
    internal static string WritePy(object? x)
    {
        var sb = new StringBuilder();
        WriteTo(sb, x, sortKeys: false, item: ", ", kv: ": ");
        return sb.ToString();
    }

    private static string CanonJson(object? x)
    {
        var sb = new StringBuilder();
        WriteTo(sb, x, sortKeys: true);
        return sb.ToString();
    }

    private static void WriteTo(StringBuilder sb, object? x, bool sortKeys, string item = ",", string kv = ":")
    {
        switch (x)
        {
            case null: sb.Append("null"); break;
            case bool b: sb.Append(b ? "true" : "false"); break;
            case BigInteger i: sb.Append(i.ToString(CultureInfo.InvariantCulture)); break;
            case double d: sb.Append(EvidenceBundle.PyRepr(d)); break;
            case string s: WriteString(sb, s); break;
            case List<object?> l:
                sb.Append('[');
                for (int k = 0; k < l.Count; k++) { if (k > 0) sb.Append(item); WriteTo(sb, l[k], sortKeys, item, kv); }
                sb.Append(']');
                break;
            case PyDict d:
                sb.Append('{');
                var keys = sortKeys ? d.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList() : d.Keys.ToList();
                for (int k = 0; k < keys.Count; k++)
                {
                    if (k > 0) sb.Append(item);
                    WriteString(sb, keys[k]);
                    sb.Append(kv);
                    WriteTo(sb, d[keys[k]], sortKeys, item, kv);
                }
                sb.Append('}');
                break;
            default: throw new InvalidOperationException("not a JSON value: " + x.GetType().Name);
        }
    }

    private static void WriteString(StringBuilder sb, string s)
    {
        sb.Append('"');
        foreach (char ch in s)
        {
            switch (ch)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                default:
                    if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(ch);
                    break;
            }
        }
        sb.Append('"');
    }
}
