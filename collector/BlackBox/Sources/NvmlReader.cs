using System.Runtime.InteropServices;
using System.Text;

namespace BlackBox.Sources;

/// <summary>
/// NVIDIA GPU 의 클럭을 낮춘 까닭(사유 비트)을 NVML 로 읽는다 (2026-12-05 저녁, docs/hardware-signals-research.md 2.2 · 6절 2번).
/// nvml.dll 은 NVIDIA 드라이버에 들어 있다 — 설치하는 것은 없다. 비관리자로 된다(12/5 스파이크 collector/spikes/HW-Probe: 초기화 14 ms, 한 번 읽기 0.25 ms).
/// 센서 폴링(2초)마다 한 번 부른다 — LHM 의 GPU 읽기는 그대로 두고 사유 비트만 더한다(부담은 호출 하나).
/// 사유 비트(NVML 문서 nvmlClocksEventReasons): 0x1 GpuIdle · 0x2 ApplicationsClocksSetting · 0x4 SwPowerCap · 0x8 HwSlowdown ·
///   0x20 SwThermalSlowdown · 0x40 HwThermalSlowdown · 0x80 HwPowerBrakeSlowdown. 판단은 엔진의 몫이고, 여기서는 엔진 스냅샷의 칸
///   (throttling · gpu_power_limit_reason)에 옮길 값만 정한다(ToEngine).
/// nvml.dll 이 없거나(AMD · Intel GPU, 드라이버 없음) 실패하면 그 까닭을 Status 에 적고 다시 부르지 않는다(원칙 4).
/// </summary>
public sealed class NvmlReader : IDisposable
{
    private const string Dll = "nvml.dll";
    [DllImport(Dll)] private static extern int nvmlInit_v2();
    [DllImport(Dll)] private static extern int nvmlShutdown();
    [DllImport(Dll)] private static extern int nvmlDeviceGetCount_v2(out uint count);
    [DllImport(Dll)] private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
    [DllImport(Dll)] private static extern int nvmlDeviceGetName(IntPtr device, byte[] name, uint length);
    [DllImport(Dll, EntryPoint = "nvmlDeviceGetCurrentClocksEventReasons")] private static extern int EventReasons(IntPtr device, out ulong reasons);
    [DllImport(Dll, EntryPoint = "nvmlDeviceGetCurrentClocksThrottleReasons")] private static extern int ThrottleReasons(IntPtr device, out ulong reasons);

    private bool _initTried, _ok, _useOldName;
    private readonly List<(IntPtr Handle, string Name)> _devices = new();

    /// <summary>"ok" 또는 unavailable 의 까닭.</summary>
    public string Status { get; private set; } = "아직 읽지 않음";

    private bool Init()
    {
        if (_initTried) return _ok;
        _initTried = true;
        try
        {
            int rc = nvmlInit_v2();
            if (rc != 0) { Status = $"nvmlInit_v2 {rc}"; return false; }
            if (nvmlDeviceGetCount_v2(out uint count) != 0 || count == 0) { Status = "NVIDIA GPU 없음"; return false; }
            for (uint i = 0; i < count; i++)
            {
                if (nvmlDeviceGetHandleByIndex_v2(i, out IntPtr d) != 0) continue;
                var buf = new byte[96];
                nvmlDeviceGetName(d, buf, (uint)buf.Length);
                _devices.Add((d, Encoding.ASCII.GetString(buf).TrimEnd('\0')));
            }
            _ok = _devices.Count > 0;
            Status = _ok ? "ok" : "GPU 핸들을 얻지 못함";
            return _ok;
        }
        catch (DllNotFoundException) { Status = "nvml.dll 없음(NVIDIA 드라이버가 없는 PC)"; return false; }
        catch (EntryPointNotFoundException e) { Status = "nvml.dll 이 오래됨: " + e.Message; return false; }
        catch (Exception e) { Status = $"{e.GetType().Name}: {e.Message}"; return false; }
    }

    /// <summary>이름이 맞는 GPU(없으면 첫 GPU)의 사유 비트. 읽지 못하면 null.</summary>
    public (string Gpu, ulong Reasons)? Read(string? preferredName)
    {
        if (!Init()) return null;
        var dev = _devices.FirstOrDefault(d => preferredName != null && string.Equals(d.Name, preferredName, StringComparison.OrdinalIgnoreCase));
        if (dev.Handle == IntPtr.Zero) dev = _devices[0];
        try
        {
            ulong reasons;
            int rc;
            if (!_useOldName)
            {
                try { rc = EventReasons(dev.Handle, out reasons); }
                catch (EntryPointNotFoundException) { _useOldName = true; rc = ThrottleReasons(dev.Handle, out reasons); }   // R535 전 드라이버
            }
            else rc = ThrottleReasons(dev.Handle, out reasons);
            if (rc != 0) { Status = $"사유 비트 읽기 {rc}"; return null; }
            Status = "ok";
            return (dev.Name, reasons);
        }
        catch (Exception e) { Status = $"{e.GetType().Name}: {e.Message}"; return null; }
    }

    /// <summary>
    /// 엔진 스냅샷의 칸으로: throttling = 하드웨어 감속 · 온도 감속(0x8 | 0x20 | 0x40) 중 하나라도,
    /// gpu_power_limit_reason = "thermal"(0x20 | 0x40) | "power"(0x4 | 0x80) | "none". SwPowerCap(0x4)은 고부하에서 흔한 정상 동작이라
    /// throttling 으로 치지 않는다(엔진은 throttling 이나 "thermal" 을 온도 근거로 쓴다 — signals.cpp throttlingSeen).
    /// </summary>
    public static (bool Throttling, string LimitReason) ToEngine(ulong reasons)
    {
        bool thermal = (reasons & (0x20 | 0x40)) != 0;
        bool power = (reasons & (0x4 | 0x80)) != 0;
        return ((reasons & (0x8 | 0x20 | 0x40)) != 0, thermal ? "thermal" : power ? "power" : "none");
    }

    /// <summary>사유 비트를 사람이 읽는 이름으로(덤프의 원본 기록용).</summary>
    public static List<string> Names(ulong reasons)
    {
        var n = new List<string>();
        foreach (var (bit, name) in new (ulong, string)[] { (0x1, "GpuIdle"), (0x2, "ApplicationsClocksSetting"), (0x4, "SwPowerCap"), (0x8, "HwSlowdown"),
                                                             (0x10, "SyncBoost"), (0x20, "SwThermalSlowdown"), (0x40, "HwThermalSlowdown"), (0x80, "HwPowerBrakeSlowdown"), (0x100, "DisplayClockSetting") })
            if ((reasons & bit) != 0) n.Add(name);
        return n;
    }

    public void Dispose()
    {
        if (_ok) try { nvmlShutdown(); } catch { }
        _ok = false;
    }
}
