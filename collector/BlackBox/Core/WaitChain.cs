using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BlackBox.Core;

/// <summary>대기 사슬의 한 칸. kind = thread 이면 Pid·Process·Tid 가, 그 밖(잠금·대기 대상)이면 Object 가 있을 수 있다.</summary>
public sealed record WaitNode(string Kind, string Status, int? Pid = null, string? Process = null, int? Tid = null, string? Object = null);

/// <summary>
/// 스레드 하나가 무엇을 기다리고 있는지 읽는다 — Windows 의 Wait Chain Traversal (advapi32, 읽기만, 2026-12-04).
///
/// 왜 필요한가: "응답 없음"이 된 프로그램은 둘 중 하나다 — 계산을 하다 멈췄거나(CPU 기록에 보인다), 무언가를 기다리며 서 있다.
/// 뒤쪽은 CPU·메모리·디스크 어디에도 흔적이 없어, 기록에는 "멈췄다"만 남고 "무엇을 기다렸나"가 없었다(개발용 멈춤 27건 중
/// 기다리는 멈춤 11건: 엔진의 1순위 근거가 전부 "그 자리에 있었다"뿐). 그 답은 프로그램이 멈춰 있는 동안에만 읽을 수 있고,
/// 사용자가 창을 닫으면 사라진다 — 블랙박스가 미리 적어 둬야 하는 종류의 기록이다.
///
/// 스파이크(collector/experiments/WaitChainSpike, 12/4 이 PC): 네이티브 대기는 사슬이 그대로 나온다 —
///   뮤텍스: [스레드] → [mutex, 이름] → [그것을 쥔 스레드] · 프로세스 종료 대기: [스레드] → [process-wait] → [그 PID]
///   다른 창에 메시지를 보내고 대기: [스레드] → [send-message] → [상대 프로세스의 스레드]. PID·스레드 번호가 실제와 일치.
///   .NET 의 WaitOne·WaitForExit 는 여러 개를 함께 기다리는 방식이라 대상이 나오지 않는다(칸 1개: 스레드 blocked).
///   한 번 읽는 데 5~17ms. WaitTime 칸은 지속 시간이 아니라 시각 값으로 보여 쓰지 않는다(미확인).
/// 권한: 다른 권한 수준의 프로세스는 거부된다(오류 5) — 그 사실을 적는다. COM 호출 대기(WCT_OUT_OF_PROC_COM_FLAG)는
/// 콜백 등록이 따로 필요해 켜지 않았다(미지원).
/// </summary>
public sealed class WaitChainReader : IDisposable
{
    private const int NodeSize = 280;     // wct.h WAITCHAIN_NODE_INFO, x64
    private const int MaxNodes = 16;      // WCT_MAX_NODE_COUNT
    private const uint Flags = 0x1 | 0x4 | 0x8;   // 다른 프로세스까지 · 다른 프로세스의 임계 구역 · 네트워크 입출력

    private IntPtr _session;
    private readonly IntPtr _buffer;

    public WaitChainReader()
    {
        _session = OpenThreadWaitChainSession(0, IntPtr.Zero);   // 0 = 동기 세션
        if (_session == IntPtr.Zero) throw new InvalidOperationException($"OpenThreadWaitChainSession 실패: 오류 {Marshal.GetLastWin32Error()}");
        _buffer = Marshal.AllocHGlobal(NodeSize * MaxNodes);
    }

    /// <summary>사슬을 읽는다. 실패하면 null 과 이유.</summary>
    public (IReadOnlyList<WaitNode>? Nodes, bool Cycle, string? Error) Read(int threadId)
    {
        if (_session == IntPtr.Zero) return (null, false, "세션이 닫혔습니다");
        int count = MaxNodes;
        if (!GetThreadWaitChain(_session, IntPtr.Zero, Flags, (uint)threadId, ref count, _buffer, out int cycle))
            return (null, false, $"오류 {Marshal.GetLastWin32Error()}");

        var nodes = new List<WaitNode>(count);
        var names = new Dictionary<int, string?>();
        for (int i = 0; i < Math.Min(count, MaxNodes); i++)
        {
            IntPtr nd = _buffer + i * NodeSize;
            int type = Marshal.ReadInt32(nd, 0), status = Marshal.ReadInt32(nd, 4);
            if (type == 8)
            {
                int pid = Marshal.ReadInt32(nd, 8), tid = Marshal.ReadInt32(nd, 12);
                if (!names.TryGetValue(pid, out var pname)) names[pid] = pname = ProcessName(pid);
                nodes.Add(new WaitNode("thread", StatusName(status), pid, pname, tid == 0 ? null : tid));
            }
            else
            {
                string name = Marshal.PtrToStringUni(nd + 8, 128) ?? "";
                int z = name.IndexOf('\0');
                if (z >= 0) name = name[..z];
                nodes.Add(new WaitNode(KindName(type), StatusName(status), Object: name.Length > 0 ? name : null));
            }
        }
        return (nodes, cycle != 0, null);
    }

    public static string KindName(int type) => type switch
    {
        1 => "critical-section", 2 => "send-message", 3 => "mutex", 4 => "alpc", 5 => "com", 6 => "thread-wait", 7 => "process-wait",
        8 => "thread", 9 => "com-activation", 10 => "unknown", 11 => "socket-io", 12 => "smb-io", _ => "type-" + type,
    };

    public static string StatusName(int status) => status switch
    {
        1 => "no-access", 2 => "running", 3 => "blocked", 4 => "pid-only", 5 => "pid-only-rpcss", 6 => "owned", 7 => "not-owned",
        8 => "abandoned", 9 => "unknown", 10 => "error", _ => "status-" + status,
    };

    private static string? ProcessName(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.ProcessName; }
        catch { return null; }
    }

    public void Dispose()
    {
        if (_session != IntPtr.Zero) { CloseThreadWaitChainSession(_session); _session = IntPtr.Zero; }
        Marshal.FreeHGlobal(_buffer);
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern IntPtr OpenThreadWaitChainSession(uint flags, IntPtr callback);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern void CloseThreadWaitChainSession(IntPtr session);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetThreadWaitChain(IntPtr session, IntPtr context, uint flags, uint threadId, ref int nodeCount, IntPtr nodes, out int isCycle);
}
