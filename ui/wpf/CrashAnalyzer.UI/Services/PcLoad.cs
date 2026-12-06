using System.Runtime.InteropServices;

namespace CrashAnalyzer.UI.Services;

/// <summary>
/// PC 전체의 CPU · 메모리 사용률을 읽는다 (2026-12-06, 반복 시연의 "지금 PC 상태" 표시). 읽기만 한다.
/// 실행기의 확인(executor/CeExec/WindowsOps.MeasureLoad)과 같은 방법이다 — 화면의 숫자와 실행기가 적는 "끝내기 전 · 끝낸 뒤" 숫자가 같은 뜻이 되게.
///   CPU = GetSystemTimes 의 두 시점 차이에서 (전체 - 쉬는 시간) / 전체. 커널 시간에는 쉬는 시간이 들어 있다.
///   메모리 = GlobalMemoryStatusEx 의 dwMemoryLoad(쓰는 물리 메모리 %).
/// </summary>
public sealed class PcLoad
{
    private long _idle, _kernel, _user;
    private bool _has;

    /// <summary>직전에 부른 때부터 지금까지의 평균. 처음 부를 때와 읽지 못할 때는 null.</summary>
    public (double CpuPct, double MemoryPct)? Sample()
    {
        try
        {
            if (!GetSystemTimes(out long idle, out long kernel, out long user)) return null;
            long total = (kernel - _kernel) + (user - _user), idleDelta = idle - _idle;
            bool had = _has;
            _idle = idle; _kernel = kernel; _user = user; _has = true;
            if (!had || total <= 0) return null;
            var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (!GlobalMemoryStatusEx(ref mem)) return null;
            return (Math.Clamp(100.0 * (total - idleDelta) / total, 0, 100), mem.dwMemoryLoad);
        }
        catch { return null; }
    }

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
