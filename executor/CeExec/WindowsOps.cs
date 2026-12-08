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
        // 2026-12-06: 한 번의 조회로 부모 PID 까지 읽는다(브라우저는 프로세스가 수십 개다 — 하나씩 물으면 느리고, 덩어리로 묶으려면 부모를 알아야 한다)
        if (All() is { } all)
            return all.Where(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
        var list = new List<ProcInfo>();
        foreach (var p in Process.GetProcessesByName(name))
        {
            using (p) { if (Find(p.Id) is { } info) list.Add(info); }
        }
        return list;
    }

    /// <summary>실행 파일의 제품 이름 · 파일 설명이 그 이름인 프로세스. 경로를 읽지 못한 프로세스(다른 사용자 · 보호된 프로세스)는 견줄 수 없어 빠진다.</summary>
    public IReadOnlyList<ProcInfo> FindByProduct(string product)
    {
        product = product.Trim();
        if (product.Length == 0 || All() is not { } all) return Array.Empty<ProcInfo>();
        var names = new Dictionary<string, (string? Product, string? Description)>(StringComparer.OrdinalIgnoreCase);
        var list = new List<ProcInfo>();
        foreach (var p in all)
        {
            if (string.IsNullOrEmpty(p.Path)) continue;
            if (!names.TryGetValue(p.Path, out var v))
            {
                try { var fv = FileVersionInfo.GetVersionInfo(p.Path); v = (fv.ProductName?.Trim(), fv.FileDescription?.Trim()); }
                catch { v = (null, null); }
                names[p.Path] = v;
            }
            if (string.Equals(v.Product, product, StringComparison.OrdinalIgnoreCase) || string.Equals(v.Description, product, StringComparison.OrdinalIgnoreCase))
                list.Add(p with { Product = v.Product ?? v.Description });
        }
        return list;
    }

    /// <summary>지금 떠 있는 프로세스 전부(이름은 .exe 를 뗀 것). 조회에 실패하면 null.</summary>
    private static List<ProcInfo>? All()
    {
        try
        {
            var list = new List<ProcInfo>();
            using var s = new ManagementObjectSearcher(@"root\CIMV2", "SELECT ProcessId, ParentProcessId, Name, ExecutablePath, CommandLine, CreationDate FROM Win32_Process");
            s.Options.Timeout = TimeSpan.FromSeconds(10);
            foreach (ManagementBaseObject mo in s.Get())
            {
                using (mo)
                {
                    int pid = Convert.ToInt32(mo["ProcessId"]);
                    string name = Executor.StripExe(mo["Name"] as string ?? "");
                    if (pid <= 4 || name.Length == 0) continue;
                    DateTimeOffset? started = null;
                    try { if (mo["CreationDate"] is string cd && cd.Length > 0) started = ManagementDateTimeConverter.ToDateTime(cd); } catch { }
                    int? parent = null;
                    try { if (mo["ParentProcessId"] is { } pp) parent = Convert.ToInt32(pp); } catch { }
                    list.Add(new ProcInfo(pid, name, mo["ExecutablePath"] as string, mo["CommandLine"] as string, started, parent));
                }
            }
            return list;
        }
        catch { return null; }
    }

    /// <summary>
    /// PC 전체의 CPU 사용률(GetSystemTimes 의 두 시점 차이)과 메모리 사용률(GlobalMemoryStatusEx)을 잰다. 읽기만 한다.
    /// pids 의 CPU 시간 합으로 대상의 몫도 본다(읽지 못한 프로세스는 빠진다).
    /// </summary>
    public LoadSample? MeasureLoad(IReadOnlyCollection<int> pids, int ms)
    {
        try
        {
            static double CpuMs(IReadOnlyCollection<int> ids, out double privMb, out int read)
            {
                double total = 0; privMb = 0; read = 0;
                foreach (int id in ids)
                {
                    try { using var p = Process.GetProcessById(id); total += p.TotalProcessorTime.TotalMilliseconds; privMb += p.PrivateMemorySize64 / 1048576.0; read++; }
                    catch { }
                }
                return total;
            }
            if (!GetSystemTimes(out long idle0, out long kernel0, out long user0)) return null;
            double t0 = CpuMs(pids, out _, out int read0);
            var sw = Stopwatch.StartNew();
            Thread.Sleep(Math.Clamp(ms, 200, 30_000));
            if (!GetSystemTimes(out long idle1, out long kernel1, out long user1)) return null;
            double t1 = CpuMs(pids, out double privMb, out int read1);
            double elapsedMs = sw.Elapsed.TotalMilliseconds;
            long total = (kernel1 - kernel0) + (user1 - user0);            // 커널 시간에는 쉬는 시간이 들어 있다
            if (total <= 0) return null;
            double cpu = Math.Clamp(100.0 * (total - (idle1 - idle0)) / total, 0, 100);
            var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (!GlobalMemoryStatusEx(ref mem)) return null;
            double? targetCpu = pids.Count > 0 && read0 > 0 && read1 > 0
                ? Math.Clamp(100.0 * Math.Max(0, t1 - t0) / (elapsedMs * Environment.ProcessorCount), 0, 100) : null;
            return new LoadSample(Math.Round(cpu, 1), mem.dwMemoryLoad, Math.Round(mem.ullAvailPhys / 1048576.0, 0),
                                  targetCpu is { } tc ? Math.Round(tc, 1) : null, pids.Count > 0 && read1 > 0 ? Math.Round(privMb, 0) : null, GpuPct());
        }
        catch { return null; }
    }

    /// <summary>
    /// PC 전체 GPU 의 3D 엔진 사용률(%) — Windows 의 성능 카운터 "GPU Engine"(engtype_3D 인스턴스의 Utilization Percentage 합, 100 에서 자름)을
    /// WMI(Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine)로 읽는다. 읽기만 한다. 읽지 못하면 null (2026-12-09).
    /// </summary>
    public static double? GpuPct()
    {
        try
        {
            using var q = new System.Management.ManagementObjectSearcher("root\\CIMV2",
                "SELECT Name, UtilizationPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine");
            double sum = 0; int n = 0;
            foreach (System.Management.ManagementObject o in q.Get())
                using (o)
                {
                    if (o["Name"] is string name && name.Contains("engtype_3D", StringComparison.OrdinalIgnoreCase) && o["UtilizationPercentage"] is { } v)
                    { sum += Convert.ToDouble(v); n++; }
                }
            return n == 0 ? null : Math.Round(Math.Min(100, sum), 0);
        }
        catch { return null; }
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
            // 2026-12-06: 셸을 거쳐 켠다 — 다시 켠 프로그램이 실행기의 표준 출력(화면이 읽는 관)을 물려받으면, 그 프로그램이 떠 있는 동안
            // 화면이 실행기의 출력이 끝나기를 기다리며 멈춘다(브라우저처럼 오래 떠 있는 프로그램을 되돌릴 때).
            var psi = new ProcessStartInfo(path, arguments ?? "") { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path) ?? "" };
            using var p = Process.Start(psi);
            return p?.Id ?? 0;   // 셸이 이미 떠 있는 프로세스에 넘기면 새 프로세스 객체가 없을 수 있다 — 켜기는 요청됐다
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
            if (p.WaitForExit(Math.Max(0, waitMs))) return CloseResult.Closed;
            // 2026-12-06: 창은 닫혔는데 프로세스가 남았는가(브라우저의 "닫은 뒤에도 계속 실행", 트레이로 가는 프로그램) — 보이는 창이 하나도 없으면 그렇다.
            // 저장 확인 창이 떠 있으면 보이는 창이 남아 있으므로 NotClosed 다.
            return WindowHung(pid) is null ? CloseResult.WindowClosed : CloseResult.NotClosed;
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

    // FILETIME 은 100ns 단위의 64비트 값 — long 으로 그대로 받는다
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
}
