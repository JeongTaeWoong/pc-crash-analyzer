using System.Diagnostics;
using System.Runtime.InteropServices;
using BlackBox.Core;

namespace BlackBox.Sources;

/// <summary>
/// "응답 없음"이 된 창을 지켜보고, 그 창의 스레드가 무엇을 기다리는지(대기 사슬) 버퍼에 적는다 (2026-12-04, 읽기만).
///
/// 2초마다 보이는 최상위 창을 훑어 Windows 가 응답 없음으로 치는 창(IsHungAppWindow — 5초 넘게 메시지를 받지 않은 창)을 찾는다.
/// 창에는 아무것도 보내지 않는다(.NET 의 Process.Responding 은 창에 메시지를 보내 확인한다 — 쓰지 않는다).
/// 창 제목은 읽지 않는다: 문서 이름·주소가 들어 있다(CLAUDE.md 6).
/// 실측(12/4 이 PC, 보이는 창 약 30개): 훑기 1ms 미만, 사슬 읽기 창 하나에 5~17ms — 멈춘 창이 있을 때만 든다.
///
/// 적는 때: 처음 발견했을 때, 사슬이 바뀌었을 때, 멈춰 있는 동안 10초마다(덤프 창에 늘 최근 것이 하나 있게), 풀리거나 사라졌을 때.
/// 판단하지 않는다 — 어느 것이 원인인지는 엔진의 몫이다. 멈춘 창이 없으면 아무것도 적지 않는다.
/// </summary>
public sealed class HungWindowSource : ISignalSource
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan Repeat = TimeSpan.FromSeconds(10);

    private sealed class Seen
    {
        public int Pid; public string Name = ""; public int Tid;
        public DateTimeOffset First; public DateTimeOffset LastEmit; public string Signature = "";
    }

    private readonly Dictionary<int, Seen> _hung = new();   // 스레드 번호 → 지켜보는 창
    private WaitChainReader? _reader;
    private string? _readerError;
    private CancellationTokenSource? _cts;
    private Task? _loop;

    public string Name => "hung-windows";

    public event Action<SignalEvent>? OnSignal;

    public SourceStatus Start()
    {
        try
        {
            try { _reader = new WaitChainReader(); }
            catch (Exception ex) { _readerError = $"{ex.GetType().Name}: {ex.Message}"; }   // 창 감지는 사슬 없이도 한다
            int visible = Poll();
            _cts = new CancellationTokenSource();
            _loop = Task.Run(() => LoopAsync(_cts.Token));
            return SourceStatus.Ok(Name, $"interval={Interval.TotalSeconds:0}s, 보이는 창 {visible}개"
                + (_readerError == null ? ", 대기 사슬 읽기 가능" : $", 대기 사슬 읽기 불가({_readerError})"));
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
                try { Poll(); }
                catch (Exception ex) { Emit(new { status = "unavailable", reason = $"{ex.GetType().Name}: {ex.Message}" }); }
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>한 번 훑는다. 보이는 창의 수를 돌려준다.</summary>
    private int Poll()
    {
        var now = DateTimeOffset.Now;
        int visible = 0;
        var found = new Dictionary<int, int>();   // 스레드 → pid
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            visible++;
            if (!IsHungAppWindow(h)) return true;
            uint tid = GetWindowThreadProcessId(h, out uint pid);
            if (tid != 0) found[(int)tid] = (int)pid;
            return true;
        }, IntPtr.Zero);

        foreach (var (tid, pid) in found)
        {
            if (!_hung.TryGetValue(tid, out var s))
            {
                string name;
                try { using var p = Process.GetProcessById(pid); name = p.ProcessName; }
                catch { continue; }   // 그사이 끝났다
                // 응답 없는 창 대신 화면에 그려지는 '유령 창'은 dwm 의 것이다 — 멈춘 프로그램이 아니다
                if (name.Equals("dwm", StringComparison.OrdinalIgnoreCase)) continue;
                _hung[tid] = s = new Seen { Pid = pid, Name = name, Tid = tid, First = now, LastEmit = DateTimeOffset.MinValue };
            }

            IReadOnlyList<WaitNode>? nodes = null; bool cycle = false; string? error = _readerError;
            if (_reader != null) (nodes, cycle, error) = _reader.Read(tid);
            string signature = nodes == null ? "!" + error : string.Join(">", nodes.Select(n => $"{n.Kind}:{n.Status}:{n.Pid}:{n.Tid}:{n.Object}")) + (cycle ? "#cycle" : "");
            if (signature == s.Signature && now - s.LastEmit < Repeat) continue;
            s.Signature = signature;
            s.LastEmit = now;
            var payload = new Dictionary<string, object?>
            {
                ["ev"] = "hung", ["pid"] = s.Pid, ["name"] = s.Name, ["tid"] = s.Tid,
                ["hungSec"] = (int)Math.Round((now - s.First).TotalSeconds),
            };
            if (nodes != null) { payload["chain"] = nodes.Select(NodeJson).ToList(); payload["cycle"] = cycle; }
            else payload["chainStatus"] = "unavailable: " + error;
            // 그 스레드가 지금 실행 중인가, 서 있다면 어떤 이유로 서 있는가 (12/4). 대기 사슬은 잠금·메시지·프로세스 대기만 따라간다 —
            // 스스로 잠든 것(Sleep)이나 계산 중인 것은 사슬에 칸 하나로만 보여 서로 가릴 수 없었다. 값은 .NET 의 이름 그대로 적는다.
            var (threadState, waitReason) = ReadThread(s.Pid, tid);
            if (threadState != null) payload["threadState"] = threadState;
            if (waitReason != null) payload["waitReason"] = waitReason;
            Emit(payload);
        }

        foreach (var tid in _hung.Keys.Where(t => !found.ContainsKey(t)).ToList())
        {
            var s = _hung[tid];
            _hung.Remove(tid);
            bool alive;
            try { using var p = Process.GetProcessById(s.Pid); alive = !p.HasExited && p.ProcessName.Equals(s.Name, StringComparison.OrdinalIgnoreCase); }
            catch { alive = false; }
            Emit(new { ev = alive ? "recovered" : "gone", pid = s.Pid, name = s.Name, tid = s.Tid, hungSec = (int)Math.Round((now - s.First).TotalSeconds) });
        }
        return visible;
    }

    /// <summary>
    /// 스레드의 상태(ThreadState)와, 서 있을 때의 대기 이유(ThreadWaitReason) — .NET ProcessThread 가 주는 값의 이름 그대로.
    /// 실측(12/4 이 PC, 시험 프로그램): 창 스레드가 Sleep 중이면 Wait/ExecutionDelay, 다른 창의 답·프로세스 종료를 기다리면 Wait/UserRequest.
    /// 스레드 11개짜리 프로세스에서 14~17ms. 읽지 못하면 (null, null) — 그 칸만 빠진다.
    /// </summary>
    private static (string? State, string? Wait) ReadThread(int pid, int tid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            foreach (ProcessThread t in p.Threads)
            {
                if (t.Id != tid) continue;
                var state = t.ThreadState;
                string? wait = null;
                if (state == System.Diagnostics.ThreadState.Wait) { try { wait = t.WaitReason.ToString(); } catch { } }
                return (state.ToString(), wait);
            }
        }
        catch { }
        return (null, null);
    }

    private static Dictionary<string, object?> NodeJson(WaitNode n)
    {
        var d = new Dictionary<string, object?> { ["kind"] = n.Kind, ["status"] = n.Status };
        if (n.Pid is { } pid) d["pid"] = pid;
        if (n.Process is { Length: > 0 } pn) d["process"] = pn;
        if (n.Tid is { } tid) d["tid"] = tid;
        if (n.Object is { Length: > 0 } o) d["object"] = o;
        return d;
    }

    private void Emit(object payload) => OnSignal?.Invoke(SignalEvent.Create(Name, payload));

    public void Stop()
    {
        _cts?.Cancel();
        try { _loop?.Wait(2000); } catch { }
    }

    public void Dispose()
    {
        Stop();
        _reader?.Dispose();
        _reader = null;
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsHungAppWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
}
