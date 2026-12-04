using System.Management;
using BlackBox.Core;

namespace BlackBox.Marking;

/// <summary>
/// 덤프 시점에 살아 있는 프로세스 몇 개(자원 요약에 실릴 PID, 많아야 십여 개)의 명령줄·부모·시작 시각을 WMI 로 읽는다 (읽기만).
/// 버퍼의 시작 기록은 덤프 창(5분) 안에 켜진 프로세스만 담는다 — 몇 시간 켜 둔 브라우저의 탭은 여기서만 알 수 있다.
/// 명령줄은 ProcessRole 이 종류 표시만 꺼내고 버린다. 원문은 어디에도 남기지 않는다(CLAUDE.md 6).
/// 실측(12/4, 이 PC, 프로세스 416개): PID 10개 조회 56~63ms. 관리자가 아니면 다른 세션·서비스 프로세스의 명령줄은 비어 온다
/// (그때는 Role 만 null 이고 부모·시작 시각은 온다).
/// </summary>
public static class LiveProcessDetails
{
    public static IReadOnlyDictionary<int, ProcessDetail> Query(IReadOnlyCollection<int> pids)
    {
        var result = new Dictionary<int, ProcessDetail>();
        if (pids.Count == 0) return result;

        var rows = Read(pids, "ProcessId, ParentProcessId, Name, CommandLine, CreationDate");
        // 부모의 이름: 부모가 이미 끝났거나 그 PID 를 다른 프로세스가 다시 쓰고 있을 수 있다 — 부모가 자식보다 먼저 켜졌을 때만 믿는다.
        var parentPids = rows.Values.Select(r => r.ParentPid).Where(p => p > 0 && !rows.ContainsKey(p)).Distinct().ToList();
        var parents = parentPids.Count > 0 ? Read(parentPids, "ProcessId, Name, CreationDate") : new Dictionary<int, Row>();

        foreach (var (pid, r) in rows)
        {
            string? parentName = null;
            if (r.ParentPid > 0 && (rows.TryGetValue(r.ParentPid, out var p) || parents.TryGetValue(r.ParentPid, out p)))
            {
                if (p.Started is { } ps && r.Started is { } cs && ps <= cs) parentName = p.Name;
            }
            result[pid] = new ProcessDetail(r.Name, ProcessRole.FromCommandLine(r.Name, r.CommandLine), r.ParentPid > 0 ? r.ParentPid : null, parentName, r.Started);
        }
        return result;
    }

    private sealed record Row(string? Name, int ParentPid, string? CommandLine, DateTimeOffset? Started);

    private static Dictionary<int, Row> Read(IReadOnlyCollection<int> pids, string columns)
    {
        var rows = new Dictionary<int, Row>();
        var where = string.Join(" OR ", pids.Select(p => $"ProcessId={p}"));
        using var searcher = new ManagementObjectSearcher(@"root\CIMV2", $"SELECT {columns} FROM Win32_Process WHERE {where}");
        searcher.Options.Timeout = TimeSpan.FromSeconds(5);   // 덤프를 붙잡아 두지 않는다
        foreach (ManagementBaseObject mo in searcher.Get())
        {
            using (mo)
            {
                int pid = Convert.ToInt32(mo["ProcessId"]);
                DateTimeOffset? started = null;
                try { if (mo["CreationDate"] is string cd && cd.Length > 0) started = ManagementDateTimeConverter.ToDateTime(cd); } catch { }
                rows[pid] = new Row(
                    mo["Name"] as string,
                    HasProperty(mo, "ParentProcessId") && mo["ParentProcessId"] != null ? Convert.ToInt32(mo["ParentProcessId"]) : 0,
                    HasProperty(mo, "CommandLine") ? mo["CommandLine"] as string : null,
                    started);
            }
        }
        return rows;
    }

    private static bool HasProperty(ManagementBaseObject mo, string name)
    {
        foreach (PropertyData p in mo.Properties) if (p.Name == name) return true;
        return false;
    }
}
