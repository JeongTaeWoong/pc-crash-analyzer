using System.Text.Json;
using BlackBox.Core;

namespace BlackBox.Marking;

/// <summary>
/// 덤프 창에서 끝난 프로세스의 종료 코드를 엔진 스냅샷용으로 간추린다 (확장 필드 process_exits, 11/15).
///
/// 왜: Windows 크래시 이벤트(Application 1000/1001) 없이 꺼지는 프로그램이 있다 — 자체 크래시 처리기가 예외를 잡고
/// 종료 코드만 남기는 경우. 11/14~15 실험실에서 Blender 5.1.0 이 종료 코드 11 로 꺼졌고 이벤트 로그에는 아무것도 없었다(3/3).
/// 원시 기록(etw-kernel processStop)에는 종료 코드가 있었지만 엔진 스냅샷에는 없었고, 꺼진 프로그램은 마킹 시점의
/// 프로세스 목록에도 없으므로 스냅샷만 보는 쪽은 그 프로그램이 있었다는 것조차 알 수 없었다.
///
/// 여기서는 적기만 한다. 0 이 아닌 코드가 크래시인지 평소 종료인지는 판단하지 않는다
/// (개발용 덤프 124개: 0 이 아닌 종료가 덤프당 중앙값 12건, 그중 대부분이 backgroundTaskHost.exe 의 1).
/// 그래서 이름·코드별로 묶어 횟수와 마지막 시각만 남긴다. 마킹 대상 프로그램은 코드가 0 이어도 적는다.
///
/// 12/6: 행마다 그 실행 파일의 제품 이름 · 판(product · version)을 덧붙인다 — 파일의 판 정보를 덤프할 때 읽기만 한다.
/// 왜: 알려진 버그의 "고친 판"을 찾으려면 설치된 판이 있어야 하는데, Windows 크래시 기록(1000) 없이 끝난 프로그램은
/// 판이 어디에도 없었다(실험실의 포터블 Node.js 23.3.0 — 경로만 남음). 경로는 모듈 적재(imageLoad) 기록에서 찾고, 경로는 적지 않는다.
/// 파일에 판 정보가 모자라면 있는 그대로 적는다(Blender 5.1.0 의 blender.exe 는 "5.1" 뿐 — 5.1.0 과 5.1.1 을 가르지 못한다).
/// </summary>
public static class ProcessExits
{
    public const int MaxRows = 25;

    private sealed class Group
    {
        public string Name = "";
        public uint Code;
        public int Count;
        public DateTimeOffset LastAt;
        public double? LivedSec;   // 마지막으로 끝난 인스턴스가 살아 있던 시간 — 시작이 버퍼 안에 있을 때만
        public bool IsTarget;
        public string? ExePath;    // 마지막으로 끝난 인스턴스의 실행 파일(모듈 적재 기록에서) — 판을 읽는 데만 쓰고 적지 않는다
    }

    /// <summary>실행 파일의 제품 이름과 판. 판은 제품 판(ProductVersion), 없으면 파일 판.</summary>
    public sealed record ExeVersion(string? Product, string? Version);

    /// <summary>파일의 판 정보를 읽는다(읽기만). 파일이 없거나 읽을 수 없으면 null.</summary>
    public static ExeVersion? ReadVersion(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var vi = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
            string? product = string.IsNullOrWhiteSpace(vi.ProductName) ? null : vi.ProductName.Trim();
            string? version = !string.IsNullOrWhiteSpace(vi.ProductVersion) ? vi.ProductVersion.Trim()
                            : !string.IsNullOrWhiteSpace(vi.FileVersion) ? vi.FileVersion.Trim() : null;
            return product is null && version is null ? null : new ExeVersion(product, version);
        }
        catch { return null; }
    }

    /// <returns>창 안에 프로세스 종료 기록이 하나도 없으면 null (ETW 소스가 없던 덤프 — 필드를 뺀다).</returns>
    /// <param name="versionOf">실행 파일 경로 → 판 정보. 기본은 <see cref="ReadVersion"/>(시험은 가짜를 넣는다).</param>
    public static object? Summarize(IReadOnlyList<SignalEvent> events, DateTimeOffset markTime, string? target = null, Func<string, ExeVersion?>? versionOf = null)
    {
        versionOf ??= ReadVersion;
        string wanted = StripExe(target ?? "");
        var starts = new Dictionary<int, DateTimeOffset>();           // pid → 마지막 시작 시각 (PID 재사용 대비: 종료를 보면 지운다)
        var exePaths = new Dictionary<int, string>();                 // pid → 실행 파일 경로 (그 pid 의 첫 .exe 모듈 적재)
        var groups = new Dictionary<(string, uint), Group>();
        int stops = 0, nonzero = 0;

        foreach (var e in events)
        {
            if (e.Source != "etw-kernel") continue;
            try
            {
                using var doc = JsonDocument.Parse(e.PayloadJson);
                var root = doc.RootElement;
                if (!root.TryGetProperty("ev", out var evp)) continue;
                string? ev = evp.GetString();
                if (ev == "processStart")
                {
                    int spid = root.GetProperty("pid").GetInt32();
                    starts[spid] = e.Timestamp;
                    exePaths.Remove(spid);
                    continue;
                }
                if (ev == "imageLoad")
                {
                    int ipid = root.TryGetProperty("pid", out var ip) && ip.ValueKind == JsonValueKind.Number ? ip.GetInt32() : -1;
                    string? path = root.TryGetProperty("path", out var pp) ? pp.GetString() : null;
                    if (ipid >= 0 && path != null && !exePaths.ContainsKey(ipid) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        exePaths[ipid] = path;
                    continue;
                }
                if (ev != "processStop") continue;

                stops++;
                int pid = root.GetProperty("pid").GetInt32();
                string name = root.TryGetProperty("name", out var nm) ? nm.GetString() ?? "?" : "?";
                // ExitStatus 는 부호 있는 32비트로 기록된다: 0xC0000005 는 -1073741819 로 들어 있다
                uint code = root.TryGetProperty("exit", out var ex) && ex.ValueKind == JsonValueKind.Number ? unchecked((uint)ex.GetInt64()) : 0;
                double? lived = starts.Remove(pid, out var startedAt) && startedAt <= e.Timestamp
                    ? Math.Round((e.Timestamp - startedAt).TotalSeconds, 1)
                    : null;
                exePaths.Remove(pid, out var exePath);
                if (exePath != null && !string.Equals(Path.GetFileNameWithoutExtension(exePath), StripExe(name), StringComparison.OrdinalIgnoreCase))
                    exePath = null;                                       // 첫 .exe 적재가 그 프로세스 자신이 아니면 쓰지 않는다

                bool isTarget = wanted.Length > 0 && string.Equals(StripExe(name), wanted, StringComparison.OrdinalIgnoreCase);
                if (code != 0) nonzero++;
                if (code == 0 && !isTarget) continue;

                var key = (name.ToLowerInvariant(), code);
                if (!groups.TryGetValue(key, out var g))
                    groups[key] = g = new Group { Name = name, Code = code, IsTarget = isTarget };
                g.Count++;
                if (e.Timestamp >= g.LastAt) { g.LastAt = e.Timestamp; g.LivedSec = lived; g.ExePath = exePath ?? g.ExePath; }
            }
            catch { /* 형식이 다른 이벤트는 건너뛴다 */ }
        }

        if (stops == 0) return null;

        // 마킹 대상 먼저, 그다음 마킹에 가까운 순
        var ordered = groups.Values.OrderByDescending(g => g.IsTarget).ThenByDescending(g => g.LastAt).ToList();
        var rows = new List<Dictionary<string, object>>();
        foreach (var g in ordered.Take(MaxRows))
        {
            var row = new Dictionary<string, object>
            {
                ["name"] = g.Name,
                ["exit_code"] = g.Code,
                ["exit_hex"] = $"0x{g.Code:X8}",
                ["count"] = g.Count,
                ["last_at"] = g.LastAt,
                ["sec_before_mark"] = Math.Round((markTime - g.LastAt).TotalSeconds, 1),   // 음수 = 마킹 뒤에 끝났다
            };
            if (g.LivedSec.HasValue) row["lived_sec"] = g.LivedSec.Value;
            if (g.IsTarget) row["is_target"] = true;
            if (g.ExePath != null && versionOf(g.ExePath) is { } v)
            {
                if (v.Product != null) row["product"] = v.Product;
                if (v.Version != null) row["version"] = v.Version;
            }
            rows.Add(row);
        }

        var result = new Dictionary<string, object>
        {
            ["window_stops"] = stops,        // 창 안에서 끝난 프로세스 전체
            ["nonzero_stops"] = nonzero,     // 그중 종료 코드가 0 이 아닌 것
            ["rows"] = rows,
        };
        if (ordered.Count > MaxRows) result["rows_omitted"] = ordered.Count - MaxRows;
        return result;
    }

    private static string StripExe(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
}
