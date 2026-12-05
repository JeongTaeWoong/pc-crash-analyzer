// 스파이크 HW-Probe (2026-12-05): 하드웨어 신호 세 가지가 이 PC 에서 비관리자로 값을 내는지 5초 확인. 읽기 전용.
// docs/hardware-signals-research.md 의 근거.
//   (1) NVML 직접 호출(nvml.dll, NVIDIA 드라이버에 포함) — 스로틀 사유 비트 · 온도 · 전력 · 클럭 · PCIe 세대/폭. nvidia-smi 를 매번 띄우는 것(~45 ms)보다 싼가.
//   (2) CM_Register_Notification — 장치 인터페이스 도착/제거(모니터 · USB 뽑힘)와 장치 인스턴스 시작/제거를 실시간으로 받는 등록이 비관리자로 되는가.
//       5초 동안 아무것도 꽂고 뽑지 않으면 0건이 정상이다(등록 성공이 확인 대상).
//   (3) CM_Get_DevNode_Property 로 PCIe 링크 속도 · 폭(DEVPKEY_PciDevice_*)을 빨리 읽는가 — Get-PnpDeviceProperty 는 클래스당 1.7~3.4초였다.
// 아무것도 설치 · 변경하지 않는다. 결과는 표준 출력에 JSON.
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

Console.OutputEncoding = Encoding.UTF8;
var result = new Dictionary<string, object?>();
object Unavailable(Exception ex) => new { status = "unavailable", reason = $"{ex.GetType().Name}: {ex.Message}" };

// ---------------- (1) NVML ----------------
result["nvml"] = Nvml.Probe();

// ---------------- (3) PCIe link via CM_Get_DevNode_Property ----------------
try
{
    var sw = Stopwatch.StartNew();
    var ids = new List<(string Id, string Name, string Cls)>();
    using (var s = new ManagementObjectSearcher("SELECT PNPDeviceID, Name, PNPClass FROM Win32_PnPEntity WHERE PNPDeviceID LIKE 'PCI\\\\%'"))
        foreach (ManagementBaseObject mo in s.Get())
            using (mo) { string? c = mo["PNPClass"] as string; if (c is "Display" or "SCSIAdapter" or "Net") ids.Add(((string)mo["PNPDeviceID"], (mo["Name"] as string) ?? "", c)); }
    long listMs = sw.ElapsedMilliseconds;
    sw.Restart();
    var rows = new List<object>();
    foreach (var d in ids)
    {
        var vals = new Dictionary<string, object?>();
        if (Cm.CM_Locate_DevNodeW(out uint dev, d.Id, 0) != 0) { rows.Add(new { d.Name, error = "CM_Locate_DevNode failed" }); continue; }
        for (uint pid = 9; pid <= 12; pid++) vals["pid" + pid] = Cm.ReadUInt32(dev, Cm.PciFmtid, pid);
        rows.Add(new { d.Name, d.Cls, props = vals });
    }
    result["pcie_link"] = new { devices = rows, wmi_list_ms = listMs, cm_read_ms = sw.ElapsedMilliseconds,
        note = "pid 9..12 = DEVPKEY_PciDevice_{CurrentLinkSpeed, CurrentLinkWidth, MaxLinkSpeed, MaxLinkWidth} (pciprop.h 순서로 기대 — NVMe 의 속도 3 · 폭 4 로 순서를 맞춰 본다)" };
}
catch (Exception ex) { result["pcie_link"] = Unavailable(ex); }

// ---------------- (2) CM_Register_Notification (5 s) ----------------
try
{
    var events = new List<string>();
    var cb = new Cm.NotifyCallback((h, ctx, action, data, size) =>
    {
        try
        {
            // CM_NOTIFY_EVENT_DATA: FilterType(4) Reserved(4) then union. 인터페이스: GUID(16) + SymbolicLink. 인스턴스: InstanceId.
            int type = Marshal.ReadInt32(data);
            string text = type == 0 ? Marshal.PtrToStringUni(data + 24) ?? "" : Marshal.PtrToStringUni(data + 8) ?? "";
            lock (events) events.Add($"t{type} a{action} {text}");
        }
        catch { }
        return 0;
    });
    uint crIf = Cm.Register(0 /*DEVICEINTERFACE*/, 0x1 /*ALL_INTERFACE_CLASSES*/, cb, out IntPtr hIf);
    uint crInst = Cm.Register(2 /*DEVICEINSTANCE*/, 0x2 /*ALL_DEVICE_INSTANCES*/, cb, out IntPtr hInst);
    Thread.Sleep(5000);
    if (hIf != IntPtr.Zero) Cm.CM_Unregister_Notification(hIf);
    if (hInst != IntPtr.Zero) Cm.CM_Unregister_Notification(hInst);
    GC.KeepAlive(cb);
    lock (events) result["device_notify"] = new { register_interface_cr = crIf, register_instance_cr = crInst, events_in_5s = events.Count, sample = events.Take(10).ToList() };
}
catch (Exception ex) { result["device_notify"] = Unavailable(ex); }

Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));

static class Nvml
{
    const string Dll = "nvml.dll";
    [DllImport(Dll)] static extern int nvmlInit_v2();
    [DllImport(Dll)] static extern int nvmlShutdown();
    [DllImport(Dll)] static extern int nvmlDeviceGetCount_v2(out uint count);
    [DllImport(Dll)] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
    [DllImport(Dll)] static extern int nvmlDeviceGetName(IntPtr device, byte[] name, uint length);
    [DllImport(Dll)] static extern int nvmlDeviceGetTemperature(IntPtr device, int sensor, out uint temp);
    [DllImport(Dll)] static extern int nvmlDeviceGetPowerUsage(IntPtr device, out uint milliwatts);
    [DllImport(Dll)] static extern int nvmlDeviceGetClockInfo(IntPtr device, int type, out uint mhz);
    [DllImport(Dll)] static extern int nvmlDeviceGetCurrPcieLinkGeneration(IntPtr device, out uint gen);
    [DllImport(Dll)] static extern int nvmlDeviceGetCurrPcieLinkWidth(IntPtr device, out uint width);
    [DllImport(Dll, EntryPoint = "nvmlDeviceGetCurrentClocksEventReasons")] static extern int EventReasons(IntPtr device, out ulong reasons);
    [DllImport(Dll, EntryPoint = "nvmlDeviceGetCurrentClocksThrottleReasons")] static extern int ThrottleReasons(IntPtr device, out ulong reasons);

    static readonly (ulong Bit, string Name)[] Bits =
    {
        (0x1, "GpuIdle"), (0x2, "ApplicationsClocksSetting"), (0x4, "SwPowerCap"), (0x8, "HwSlowdown"), (0x10, "SyncBoost"),
        (0x20, "SwThermalSlowdown"), (0x40, "HwThermalSlowdown"), (0x80, "HwPowerBrakeSlowdown"), (0x100, "DisplayClockSetting"),
    };

    public static object Probe()
    {
        try
        {
            var sw = Stopwatch.StartNew();
            int rc = nvmlInit_v2();
            long initMs = sw.ElapsedMilliseconds;
            if (rc != 0) return new { status = "unavailable", reason = $"nvmlInit_v2 returned {rc}" };
            try
            {
                nvmlDeviceGetCount_v2(out uint count);
                var devices = new List<object>();
                for (uint i = 0; i < count; i++)
                {
                    nvmlDeviceGetHandleByIndex_v2(i, out IntPtr d);
                    var nameBuf = new byte[96];
                    nvmlDeviceGetName(d, nameBuf, (uint)nameBuf.Length);
                    string name = Encoding.ASCII.GetString(nameBuf).TrimEnd('\0');
                    var samples = new List<object>();
                    var readMs = new List<double>();
                    for (int k = 0; k < 5; k++)
                    {
                        var t = Stopwatch.StartNew();
                        nvmlDeviceGetTemperature(d, 0, out uint temp);
                        nvmlDeviceGetPowerUsage(d, out uint mw);
                        nvmlDeviceGetClockInfo(d, 0, out uint gr);
                        int er = EventReasons(d, out ulong reasons);
                        string api = "EventReasons";
                        if (er != 0) { er = ThrottleReasons(d, out reasons); api = "ThrottleReasons"; }
                        nvmlDeviceGetCurrPcieLinkGeneration(d, out uint gen);
                        nvmlDeviceGetCurrPcieLinkWidth(d, out uint width);
                        readMs.Add(t.Elapsed.TotalMilliseconds);
                        samples.Add(new { temp_c = temp, power_w = mw / 1000.0, gr_mhz = gr, reasons_rc = er, api, reasons = $"0x{reasons:X}",
                            reason_names = Bits.Where(b => (reasons & b.Bit) != 0).Select(b => b.Name).ToArray(), pcie_gen = gen, pcie_width = width });
                        Thread.Sleep(200);
                    }
                    devices.Add(new { name, samples, read_ms_avg = Math.Round(readMs.Average(), 3) });
                }
                return new { init_ms = initMs, count, devices };
            }
            finally { nvmlShutdown(); }
        }
        catch (Exception ex) { return new { status = "unavailable", reason = $"{ex.GetType().Name}: {ex.Message}" }; }
    }
}

static class Cm
{
    public static readonly Guid PciFmtid = new("3AB22E31-8264-4b4e-9AF5-A8D2D8E33E62");

    [StructLayout(LayoutKind.Sequential)] public struct DEVPROPKEY { public Guid fmtid; public uint pid; }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] public static extern uint CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern uint CM_Get_DevNode_PropertyW(uint devInst, ref DEVPROPKEY key, out uint type, byte[]? buffer, ref uint size, uint flags);

    public static object? ReadUInt32(uint dev, Guid fmtid, uint pid)
    {
        var key = new DEVPROPKEY { fmtid = fmtid, pid = pid };
        uint size = 4; var buf = new byte[4];
        uint cr = CM_Get_DevNode_PropertyW(dev, ref key, out uint type, buf, ref size, 0);
        if (cr != 0) return $"cr={cr}";
        return type == 7 /*DEVPROP_TYPE_UINT32*/ ? BitConverter.ToUInt32(buf, 0) : $"type={type}";
    }

    public delegate uint NotifyCallback(IntPtr hNotify, IntPtr context, int action, IntPtr eventData, uint eventDataSize);

    [DllImport("cfgmgr32.dll")] static extern uint CM_Register_Notification(IntPtr filter, IntPtr context, NotifyCallback callback, out IntPtr handle);
    [DllImport("cfgmgr32.dll")] public static extern uint CM_Unregister_Notification(IntPtr handle);

    /// <summary>CM_NOTIFY_FILTER: cbSize(4) Flags(4) FilterType(4) Reserved(4) + union(인스턴스 ID 200 WCHAR = 400 바이트가 가장 크다) = 416.</summary>
    public static uint Register(int filterType, uint flags, NotifyCallback cb, out IntPtr handle)
    {
        const int size = 416;
        IntPtr f = Marshal.AllocHGlobal(size);
        try
        {
            for (int i = 0; i < size; i++) Marshal.WriteByte(f, i, 0);
            Marshal.WriteInt32(f, 0, size);
            Marshal.WriteInt32(f, 4, (int)flags);
            Marshal.WriteInt32(f, 8, filterType);
            return CM_Register_Notification(f, IntPtr.Zero, cb, out handle);
        }
        finally { Marshal.FreeHGlobal(f); }
    }
}
