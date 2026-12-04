using System.Text.Json;

namespace BlackBox.Core;

/// <summary>
/// 덤프 창(마킹 전 5분 ~ 후 30초)에 든 resources·processes 이벤트를 엔진 입력용으로 간추린다 (engine-snapshot 의 resource_recent).
///
/// 왜 필요한가 (2026-11-12 첫 사례 세션): 60분 추세(resource_trends, MinuteRollup)는 프로세스당 1분 표본 10개 이상일 때만
/// 행을 만든다. 방금 켠 프로그램이 2분 동안 CPU·메모리·디스크를 차지해 느려진 경우, 범인은 원시 이벤트에만 있고
/// 엔진이 읽는 요약에는 없었다(13개 사례 전부 top_cpu_60·top_memory_growers 가 빈 배열). commit_pct_now 도 분 단위
/// 롤업의 마지막 값이라 최대 1분 늦었다(실제 96.4%, 요약 33.6%).
///
/// 이미 수집한 값을 정렬·평균해 옮겨 적을 뿐이다 — 어느 프로세스가 원인인지 판단하지 않는다(추론은 엔진의 몫).
/// 순수 함수: 버퍼 이벤트만 입력으로 받는다. 값이 없는 항목은 필드를 생략한다(0 을 넣지 않는다).
/// </summary>
public static class RecentResources
{
    private sealed class Proc
    {
        public int Pid; public string Name = "";
        public readonly List<double> Cpu = new();
        public readonly List<double> Io = new();
        public double PrivLast;
        public int LastMeasurement;   // 마지막으로 상위 목록에 잡힌 측정의 순번(1부터)
        public int PrevMeasurement;   // 그 바로 앞에 잡힌 측정의 순번(없으면 0)
    }

    private sealed record MemRow(int Pid, string Name, double Priv, double First, double Delta, int Seconds, int Samples, bool StartedInWindow);

    private sealed class Disk
    {
        public readonly List<double> Busy = new(), Queue = new(), Latency = new(), Iops = new(), Mbps = new();
    }

    /// <param name="markTime">마킹 시각. 주면 프로세스 행에 started_sec_before_mark(마킹 몇 초 전에 켜졌나)를 적는다.</param>
    /// <param name="live">창 안의 시작 기록에 없는 프로세스(창보다 먼저 켜진 것)를 덤프 시점에 묻는 함수. 없으면 묻지 않는다.</param>
    public static object? Summarize(IReadOnlyList<SignalEvent> events, DateTimeOffset? markTime = null, ProcessDetailLookup? live = null)
    {
        var memT = new List<DateTimeOffset>();
        var commit = new List<double>(); var avail = new List<double>(); var pages = new List<double>();
        double? commitLimit = null;
        var cpuTotals = new List<double>();
        int cpuMeasurements = 0;
        string? lastCpuKey = null;
        var procs = new Dictionary<(int, string), Proc>();
        var disks = new Dictionary<string, Disk>(StringComparer.Ordinal);

        // processes: (pid, 이름)별 처음·마지막 Private Bytes
        var firstPriv = new Dictionary<(int, string), (DateTimeOffset T, double Priv)>();
        List<(int Pid, string Name, double Priv)>? lastList = null;
        List<(int Pid, string Name, double Priv)>? firstList = null;
        DateTimeOffset lastListT = default;
        DateTimeOffset? firstListT = null;
        var sampleCount = new Dictionary<(int, string), int>();
        // 창 안에서 켜진 프로세스의 시작 기록 (etw-kernel processStart): pid → 가장 늦은 시작. 같은 pid 가 다시 쓰이면 뒤의 것이 남는다.
        var starts = new Dictionary<int, (DateTimeOffset T, string? Name, string? Role, int? Ppid)>();

        foreach (var e in events.OrderBy(x => x.Timestamp))
        {
            if (e.Source != "resources" && e.Source != "processes" && e.Source != "etw-kernel") continue;
            try
            {
                using var doc = JsonDocument.Parse(e.PayloadJson);
                var root = doc.RootElement;
                if (e.Source == "etw-kernel")
                {
                    if (!root.TryGetProperty("ev", out var evn) || evn.GetString() != "processStart" || Num(root, "pid") is not { } sp) continue;
                    string? sname = Str(root, "name");
                    // role 은 수집기 12/4 판부터 시작 기록에 실린다. 그 전 덤프는 남아 있는 명령줄 앞 200자에서 같은 방법으로 꺼낸다(재생용).
                    string? srole = Str(root, "role") ?? ProcessRole.FromCommandLine(sname, Str(root, "cmd"));
                    starts[(int)sp] = (e.Timestamp, sname, srole, Num(root, "ppid") is { } pp ? (int)pp : null);
                    continue;
                }
                if (e.Source == "resources")
                {
                    if (root.TryGetProperty("memory", out var m) && m.ValueKind == JsonValueKind.Object)
                    {
                        memT.Add(e.Timestamp);
                        if (Num(m, "committedPct") is { } cp) commit.Add(cp);
                        if (Num(m, "availMB") is { } av) avail.Add(av);
                        if (Num(m, "pagesPerSec") is { } pg) pages.Add(pg);
                        if (Num(m, "commitLimitMB") is { } cl) commitLimit = cl;
                    }

                    if (root.TryGetProperty("disk", out var dk) && dk.ValueKind == JsonValueKind.Object
                        && dk.TryGetProperty("disks", out var darr) && darr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var d in darr.EnumerateArray())
                        {
                            if (!d.TryGetProperty("name", out var dn) || dn.GetString() is not { Length: > 0 } name) continue;
                            if (!disks.TryGetValue(name, out var row)) disks[name] = row = new Disk();
                            if (Num(d, "busyPct") is { } b) row.Busy.Add(b);
                            if (Num(d, "queue") is { } q) row.Queue.Add(q);
                            if (Num(d, "latencyMs") is { } l) row.Latency.Add(l);
                            if (Num(d, "iops") is { } io) row.Iops.Add(io);
                            if (Num(d, "mbps") is { } mb) row.Mbps.Add(mb);
                        }
                    }

                    // CPU·프로세스 상위는 30초마다 재고 사이 샘플에는 같은 값을 다시 싣는다 — 한 번 잰 것은 한 번만 센다.
                    // 열쇠: cpuAt(잰 시각, v0.9.1~). 그 전 덤프는 topCpu 원문이 같으면 같은 측정으로 본다.
                    if (!root.TryGetProperty("topCpu", out var top) || top.ValueKind != JsonValueKind.Array || top.GetArrayLength() == 0) continue;
                    string key = root.TryGetProperty("cpuAt", out var ca) && ca.ValueKind == JsonValueKind.String
                        ? ca.GetString()!
                        : top.GetRawText();
                    if (key == lastCpuKey) continue;
                    lastCpuKey = key;
                    cpuMeasurements++;
                    if (Num(root, "cpuTotalPct") is { } tot) cpuTotals.Add(tot);
                    foreach (var p in top.EnumerateArray())
                    {
                        if (Num(p, "Pid") is not { } pidD || !p.TryGetProperty("Name", out var nm) || nm.GetString() is not { Length: > 0 } pname) continue;
                        var k = ((int)pidD, pname);
                        if (!procs.TryGetValue(k, out var pr)) procs[k] = pr = new Proc { Pid = (int)pidD, Name = pname };
                        pr.Cpu.Add(Num(p, "Cpu") ?? 0);
                        pr.Io.Add(Num(p, "io") ?? 0);
                        if (pr.LastMeasurement != cpuMeasurements) { pr.PrevMeasurement = pr.LastMeasurement; pr.LastMeasurement = cpuMeasurements; }
                        if (Num(p, "PrivMB") is { } pv) pr.PrivLast = pv;
                    }
                }
                else if (root.TryGetProperty("processes", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    var list = new List<(int, string, double)>();
                    foreach (var p in arr.EnumerateArray())
                    {
                        if (Num(p, "pid") is not { } pidD || !p.TryGetProperty("name", out var nm) || nm.GetString() is not { Length: > 0 } pname) continue;
                        if (Num(p, "privMB") is not { } priv) continue; // 접근 거부 등으로 값이 없는 프로세스
                        var k = ((int)pidD, pname);
                        if (!firstPriv.ContainsKey(k)) firstPriv[k] = (e.Timestamp, priv);
                        sampleCount[k] = sampleCount.GetValueOrDefault(k) + 1;
                        list.Add(((int)pidD, pname, priv));
                    }
                    if (list.Count > 0) { lastList = list; lastListT = e.Timestamp; firstListT ??= e.Timestamp; firstList ??= list; }
                }
            }
            catch { /* 형식이 다른 이벤트는 건너뛴다 */ }
        }

        if (memT.Count == 0 && lastList == null) return null;

        var r = new Dictionary<string, object?>();
        if (memT.Count > 0)
        {
            r["window_seconds"] = (int)Math.Round((memT[^1] - memT[0]).TotalSeconds);
            r["samples"] = memT.Count;
        }
        if (commit.Count > 0) { r["commit_pct_last"] = R1(commit[^1]); r["commit_pct_min"] = R1(commit.Min()); r["commit_pct_max"] = R1(commit.Max()); }
        if (commitLimit is { } lim) r["commit_limit_mb"] = Math.Round(lim);
        if (avail.Count > 0) { r["avail_mb_last"] = Math.Round(avail[^1]); r["avail_mb_min"] = Math.Round(avail.Min()); }
        if (pages.Count > 0) { r["pages_per_sec_avg"] = R1(pages.Average()); r["pages_per_sec_max"] = R1(pages.Max()); }

        r["cpu_measurements"] = cpuMeasurements;
        if (cpuTotals.Count > 0) { r["cpu_total_pct_avg"] = R1(cpuTotals.Average()); r["cpu_total_pct_max"] = R1(cpuTotals.Max()); }
        if (cpuMeasurements > 0)
        {
            // 평균(cpu_avg): 상위 목록에 안 든 측정은 0 으로 센다(상위 10 밖 = 그 10번째보다 낮음) — MinuteRollup.CpuAverage 와 같은 약속.
            // 잡힌 동안의 평균(cpu_avg_active, 2026-11-14): 그 프로세스가 상위 목록에 있던 측정만으로 낸 평균.
            //   마킹 100초 전에 켜져 전 코어를 쓴 프로그램이 5분 창 평균으로는 "28.5%, 측정 2회"로 묽게 보였다(11/13 시범: 요약만 받은
            //   모델이 근거 부족으로 읽음). 둘 다 싣는다 — 어느 쪽이 맞는 눈금인지는 읽는 쪽(엔진·모델)이 정한다.
            // 마지막 측정의 값(cpu_last·io_mbps_last, 2026-11-14): 창의 마지막 측정(마킹 무렵)에 상위 목록에 있었으면 그 값, 없었으면 null.
            //   "마킹하던 순간에도 돌고 있었나"를 요약만으로 알 수 있게 한다.
            // 그 바로 앞 측정의 값(cpu_prev, 2026-12-03): 마지막 측정과 그 앞 측정에 연달아 잡혔으면 앞 측정의 값, 아니면 null.
            //   오래 켜져 있던 프로세스가 마킹 1분 전부터 코어 하나를 쓰기 시작하면 cpu_avg_active 는 그 전의 조용한 측정에 묽어진다
            //   (실험실 Firefox 탭 멈춤 12/3 13:06: 0.4 · 22.2 · 48.5 · 48.9 → 평균 30.0). "방금 전에도 그랬나"는 평균이 아니라
            //   앞 측정 하나가 답한다. 값만 싣는다 — 무엇을 뜻하는지는 엔진이 정한다. AI 입력 묶음에는 넣지 않는다(eval/cases.py HELD_BACK).
            r["top_cpu"] = procs.Values
                .Select(p => new { p, avg = p.Cpu.Sum() / cpuMeasurements, max = p.Cpu.Max() })
                .Where(x => x.max >= 1.0)
                .OrderByDescending(x => x.avg).ThenByDescending(x => x.max).Take(5)
                .Select(x => new Dictionary<string, object?>
                {
                    ["pid"] = x.p.Pid, ["name"] = x.p.Name, ["cpu_avg"] = R1(x.avg), ["cpu_avg_active"] = R1(x.p.Cpu.Average()), ["cpu_max"] = R1(x.max),
                    ["cpu_last"] = x.p.LastMeasurement == cpuMeasurements ? R1(x.p.Cpu[^1]) : (double?)null,
                    ["cpu_prev"] = x.p.LastMeasurement == cpuMeasurements && x.p.PrevMeasurement == cpuMeasurements - 1 && x.p.Cpu.Count >= 2
                        ? R1(x.p.Cpu[^2]) : (double?)null,
                    ["measurements"] = x.p.Cpu.Count, ["priv_mb_last"] = R1(x.p.PrivLast),
                })
                .ToList();
            r["top_io"] = procs.Values
                .Select(p => new { p, avg = p.Io.Sum() / cpuMeasurements, max = p.Io.Max() })
                .Where(x => x.max >= 1.0)
                .OrderByDescending(x => x.avg).ThenByDescending(x => x.max).Take(3)
                .Select(x => new Dictionary<string, object?>
                {
                    ["pid"] = x.p.Pid, ["name"] = x.p.Name, ["io_mbps_avg"] = R2(x.avg), ["io_mbps_avg_active"] = R2(x.p.Io.Average()), ["io_mbps_max"] = R2(x.max),
                    ["io_mbps_last"] = x.p.LastMeasurement == cpuMeasurements ? R2(x.p.Io[^1]) : (double?)null,
                    ["measurements"] = x.p.Io.Count,
                })
                .ToList();
        }

        if (lastList != null)
        {
            var rows = lastList.Select(x =>
            {
                var (t0, p0) = firstPriv[(x.Pid, x.Name)];
                // started_in_window: 창의 첫 목록에는 없던 프로세스 — 창 안에서 새로 켜졌다(처음 값이 0 에서 시작한 셈)
                return new MemRow(x.Pid, x.Name, x.Priv, p0, x.Priv - p0, (int)Math.Round((lastListT - t0).TotalSeconds), sampleCount[(x.Pid, x.Name)], t0 > firstListT);
            }).ToList();
            static Dictionary<string, object?> Row(MemRow x) => new()
            {
                ["pid"] = x.Pid, ["name"] = x.Name, ["priv_mb_last"] = R1(x.Priv), ["priv_mb_first"] = R1(x.First), ["priv_mb_delta"] = R1(x.Delta),
                ["seconds"] = x.Seconds, ["samples"] = x.Samples, ["started_in_window"] = x.StartedInWindow,
            };
            r["top_memory"] = rows.OrderByDescending(x => x.Priv).Take(5).Select(Row).ToList();
            // 창 안에서 50MB 이상 늘어난 것만 — 그보다 작은 변화는 평소 흔들림
            r["top_memory_growth"] = rows.Where(x => x.Delta >= 50).OrderByDescending(x => x.Delta).Take(5).Select(Row).ToList();

            // 같은 이름의 프로세스를 더한 값 (2026-12-03). 브라우저처럼 프로세스 여럿으로 나뉜 프로그램은 프로세스별 상위 5개로는
            // 보이지 않는다. 12/3 웹 사례(탭 20개를 연 Chrome): 커밋 95.5% 인데 top_memory 에는 176MB 짜리 chrome 4개만 실렸고
            // 합계(약 3.5GB)는 기록 어디에도 없었다 — 엔진은 가장 큰 프로세스 하나(백신 326MB)만 볼 수 있었다.
            // 이미 수집한 값을 이름별로 더해 옮겨 적을 뿐이다(판단 없음). 프로세스가 2개 이상인 이름만 싣는다 — 1개짜리는
            // top_memory 와 같은 값이다. priv_mb_sum_first 는 창의 첫 목록에서 그 이름이 쓰던 합계(없었으면 0).
            var firstByName = (firstList ?? lastList).GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.Priv), StringComparer.OrdinalIgnoreCase);
            r["top_memory_by_name"] = rows.GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() >= 2)
                .Select(g => new { Name = g.First().Name, N = g.Count(), Sum = g.Sum(x => x.Priv), First = firstByName.GetValueOrDefault(g.Key), Largest = g.Max(x => x.Priv) })
                .OrderByDescending(x => x.Sum).Take(5)
                .Select(x => (object)new
                {
                    name = x.Name, processes = x.N, priv_mb_sum_last = R1(x.Sum), priv_mb_sum_first = R1(x.First),
                    priv_mb_sum_delta = R1(x.Sum - x.First), priv_mb_largest = R1(x.Largest),
                })
                .ToList();
        }

        AnnotateProcesses(r, starts, firstPriv, firstListT, lastList, markTime, live);

        if (disks.Count > 0)
        {
            r["disks"] = disks.Where(kv => kv.Value.Busy.Count > 0)
                .OrderByDescending(kv => kv.Value.Busy.Average())
                .Select(kv => (object)new
                {
                    name = kv.Key,
                    samples = kv.Value.Busy.Count,
                    busy_pct_avg = R1(kv.Value.Busy.Average()),
                    busy_pct_max = R1(kv.Value.Busy.Max()),
                    // 90% 이상 바빴던 표본 수(10초 표본, 2026-11-14). 창 평균은 마킹 직전 1분의 포화를 5분으로 나눠 44% 로 만든다
                    // (11/14 office2 disk-hog: 표본 24개 중 9개가 93~100%, 평균 44.1%).
                    busy_ge90_samples = kv.Value.Busy.Count(b => b >= 90.0),
                    // 창의 마지막 표본 6개(약 1분, 마킹 무렵)의 평균 — "마킹하던 순간의 디스크"(2026-11-14).
                    // 같은 사례에서 창 평균은 44%·11MB/s 였지만 마지막 1분은 포화였다: 요약만 읽은 모델이 "전송량이 적으니 디스크가 느린 것"으로 읽었다.
                    busy_pct_recent = R1(Recent(kv.Value.Busy)),
                    latency_ms_recent = R2(Recent(kv.Value.Latency)),
                    mbps_recent = R2(Recent(kv.Value.Mbps)),
                    queue_avg = R2(Avg(kv.Value.Queue)),
                    queue_max = R2(Max(kv.Value.Queue)),
                    latency_ms_avg = R2(Avg(kv.Value.Latency)),
                    latency_ms_max = R2(Max(kv.Value.Latency)),
                    iops_avg = R1(Avg(kv.Value.Iops)),
                    mbps_avg = R2(Avg(kv.Value.Mbps)),
                })
                .ToList();
        }
        return r;
    }

    /// <summary>
    /// 프로세스 행(top_cpu·top_io·top_memory·top_memory_growth)에 "이 프로세스는 무엇인가"를 덧붙인다 (2026-12-04):
    ///   role                     그 프로그램 안에서 맡은 일 (ProcessRole — 명령줄의 종류 표시만. 예: renderer+extension, gpu-process, service/WSearch)
    ///   parent                   이 프로세스를 띄운 프로세스의 이름
    ///   started_sec_before_mark  마킹 몇 초 전에 켜졌나 (마킹 시각을 받았을 때만)
    /// 출처는 둘이다: 창 안의 시작 기록(etw-kernel processStart), 그리고 거기 없는 프로세스는 덤프 시점의 조회(live).
    /// 모르는 칸은 적지 않는다. 얼마나 채웠는지는 process_detail 에 적는다 — 못 채운 것도 기록이다(CLAUDE.md 4).
    /// 값을 옮겨 적을 뿐이다. 12/4 실험실 사례: 확장 프로그램 프로세스가 2코어 PC 에서 44~48% 를 90초 동안 썼는데 기록에는
    /// "msedge (pid 10364)"뿐이라, 그것이 탭인지 확장인지 읽는 쪽(엔진·모델)이 알 수 없었다.
    /// </summary>
    private static void AnnotateProcesses(
        Dictionary<string, object?> r,
        Dictionary<int, (DateTimeOffset T, string? Name, string? Role, int? Ppid)> starts,
        Dictionary<(int, string), (DateTimeOffset T, double Priv)> firstPriv,
        DateTimeOffset? firstListT,
        List<(int Pid, string Name, double Priv)>? lastList,
        DateTimeOffset? markTime,
        ProcessDetailLookup? live)
    {
        var rows = new List<Dictionary<string, object?>>();
        foreach (var key in new[] { "top_cpu", "top_io", "top_memory", "top_memory_growth" })
            if (r.TryGetValue(key, out var v) && v is List<Dictionary<string, object?>> list) rows.AddRange(list);
        if (rows.Count == 0) return;

        var wanted = rows.Select(x => ((int)x["pid"]!, (string)x["name"]!)).Distinct().ToList();
        var details = new Dictionary<(int, string), ProcessDetail>();
        int fromStarts = 0, fromLive = 0;

        // (1) 창 안의 시작 기록. 부모 이름은 프로세스 목록에서 찾되, 부모가 자식보다 먼저 있었을 때만 믿는다(pid 재사용).
        foreach (var (pid, name) in wanted)
        {
            if (!starts.TryGetValue(pid, out var st) || !SameImage(st.Name, name)) continue;
            string? parent = null;
            if (st.Ppid is { } ppid)
            {
                if (starts.TryGetValue(ppid, out var ps) && ps.T <= st.T) parent = ps.Name;
                else if (lastList?.FirstOrDefault(x => x.Pid == ppid) is { Name: { Length: > 0 } pn } pl
                         && firstPriv.TryGetValue((pl.Pid, pl.Name), out var seen) && (seen.T <= st.T || seen.T == firstListT)) parent = pn;
            }
            details[(pid, name)] = new ProcessDetail(st.Name, st.Role, st.Ppid, parent, st.T);
            fromStarts++;
        }

        // (2) 나머지는 덤프 시점에 묻는다. 그사이 끝난 프로세스는 답이 없다. 이름이 다르면 다른 프로세스다(pid 재사용).
        string liveStatus = live == null ? "not_asked" : "ok";
        var missing = wanted.Where(k => !details.ContainsKey(k)).ToList();
        if (live != null && missing.Count > 0)
        {
            try
            {
                var got = live(missing.Select(k => k.Item1).Distinct().ToList());
                foreach (var k in missing)
                {
                    if (!got.TryGetValue(k.Item1, out var d) || !SameImage(d.Name, k.Item2)) continue;
                    details[k] = d;
                    fromLive++;
                }
            }
            catch (Exception ex)
            {
                liveStatus = $"unavailable: {ex.GetType().Name}: {ex.Message}";
            }
        }

        foreach (var row in rows)
        {
            if (!details.TryGetValue(((int)row["pid"]!, (string)row["name"]!), out var d)) continue;
            if (d.Role is { Length: > 0 }) row["role"] = d.Role;
            if (d.ParentName is { Length: > 0 }) row["parent"] = StripExe(d.ParentName);
            if (d.StartedAt is { } st && markTime is { } mt) row["started_sec_before_mark"] = (int)Math.Round((mt - st).TotalSeconds);
        }
        r["process_detail"] = new { processes = wanted.Count, from_start_events = fromStarts, from_live_lookup = fromLive, live_lookup = liveStatus };
    }

    private static string StripExe(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;

    private static bool SameImage(string? a, string? b) =>
        a is { Length: > 0 } && b is { Length: > 0 } && string.Equals(StripExe(a), StripExe(b), StringComparison.OrdinalIgnoreCase);

    private static string? Str(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static double? Num(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static double Avg(List<double> l) => l.Count > 0 ? l.Average() : 0;
    private static double Max(List<double> l) => l.Count > 0 ? l.Max() : 0;
    private static double Recent(List<double> l) => l.Count > 0 ? l.Skip(Math.Max(0, l.Count - 6)).Average() : 0;
    private static double R1(double v) => Math.Round(v, 1);
    private static double R2(double v) => Math.Round(v, 2);
}
