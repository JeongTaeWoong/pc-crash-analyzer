using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;

namespace CeExec;

/// <summary>ISystemOps 의 실제 구현. 프로세스 조회·종료·실행과 창의 응답 여부 확인뿐이다.</summary>
public sealed class WindowsOps : ISystemOps
{
    public DateTimeOffset Now => DateTimeOffset.Now;
    public int OwnPid => Environment.ProcessId;
    public void Sleep(int ms) => Thread.Sleep(ms);

    public IReadOnlyList<ProcInfo> FindByName(string name)
    {
        var list = new List<ProcInfo>();
        foreach (var p in Process.GetProcessesByName(name))
        {
            using (p) { if (Find(p.Id) is { } info) list.Add(info); }
        }
        return list;
    }

    public ProcInfo? Find(int pid)
    {
        string name;
        try { using var p = Process.GetProcessById(pid); name = p.ProcessName; }
        catch { return null; }
        string? path = null, cmd = null; DateTimeOffset? started = null;
        try
        {
            using var s = new ManagementObjectSearcher(@"root\CIMV2", $"SELECT ExecutablePath, CommandLine, CreationDate FROM Win32_Process WHERE ProcessId={pid}");
            s.Options.Timeout = TimeSpan.FromSeconds(5);
            foreach (ManagementBaseObject mo in s.Get())
            {
                using (mo)
                {
                    path = mo["ExecutablePath"] as string;
                    cmd = mo["CommandLine"] as string;
                    try { if (mo["CreationDate"] is string cd && cd.Length > 0) started = ManagementDateTimeConverter.ToDateTime(cd); } catch { }
                }
            }
        }
        catch { /* 경로를 못 읽으면 실행기가 원복 지점을 만들 수 없다고 거절한다 */ }
        return new ProcInfo(pid, name, path, cmd, started);
    }

    public bool Kill(int pid, out string? error)
    {
        error = null;
        try
        {
            using var p = Process.GetProcessById(pid);
            p.Kill();
            p.WaitForExit(5000);
            return true;
        }
        catch (ArgumentException) { return true; }   // 이미 없다
        catch (Exception ex) { error = $"{ex.GetType().Name}: {ex.Message}"; return false; }
    }

    public int? Start(string path, string? arguments, out string? error)
    {
        error = null;
        try
        {
            var psi = new ProcessStartInfo(path, arguments ?? "") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path) ?? "" };
            using var p = Process.Start(psi);
            return p?.Id;
        }
        catch (Exception ex) { error = $"{ex.GetType().Name}: {ex.Message}"; return null; }
    }

    public CloseResult RequestClose(int pid, int waitMs)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            IntPtr h = p.MainWindowHandle;                 // 보이는 맨 위 창 — 숨은 창만 있으면 0
            if (h == IntPtr.Zero) return CloseResult.NoWindow;
            if (IsHungAppWindow(h)) return CloseResult.NotClosed;   // 응답 없는 창은 닫기 요청을 처리하지 못한다 — 기다리지 않는다
            if (!p.CloseMainWindow()) return CloseResult.NotClosed; // 모달 창(이미 떠 있는 저장 확인 등)이 막고 있다
            return p.WaitForExit(Math.Max(0, waitMs)) ? CloseResult.Closed : CloseResult.NotClosed;
        }
        catch (ArgumentException) { return CloseResult.Closed; }    // 이미 없다
        catch (InvalidOperationException) { return CloseResult.Closed; }
    }

    public bool? WindowHung(int pid)
    {
        bool any = false, hung = false;
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            GetWindowThreadProcessId(h, out uint wp);
            if (wp != (uint)pid) return true;
            any = true;
            if (IsHungAppWindow(h)) hung = true;
            return true;
        }, IntPtr.Zero);
        return any ? hung : null;
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
}
