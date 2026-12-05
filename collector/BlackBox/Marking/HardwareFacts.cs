using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;

namespace BlackBox.Marking;

/// <summary>PnP 설정 기록(Kernel-PnP/Configuration 400) 한 줄 — 어떤 장치에 어떤 드라이버가 붙었나.</summary>
public sealed record PnpDriverRecord(DateTimeOffset Time, string InstanceId, string? Inf, string? Version, string? Provider, bool Inbox, bool DeviceUpdated);

/// <summary>
/// 장치 드라이버 변경 하나. Time = 지금 드라이버가 그 장치에 처음 붙은 때(같은 드라이버를 다시 설정한 기록은 변경으로 치지 않는다),
/// PreviousVersion = 그 앞에 붙어 있던 판(기록에 없으면 null — 처음 연결된 장치이거나 기록이 밀려났다).
/// Device = 장치의 이름(FriendlyName, 없으면 DeviceDesc) — 실행기 ce-exec 가 장치를 찾는 이름과 같다(executor/CeExec/Changes.cs Resolve).
/// </summary>
public sealed record DriverChange(DateTimeOffset Time, string InstanceId, string Device, string? Inf, string? Version, string? PreviousVersion, string? Provider, bool DeviceUpdated);

public sealed record DiskHealthFact(string Name, string? Health, string? Media, string? Bus);
public sealed record PcieLinkFact(string Name, string? Class, uint? Speed, uint? Width, uint? MaxSpeed, uint? MaxWidth);
public sealed record MemoryModuleFact(uint? SpeedMts, uint? ConfiguredMts, uint? SmbiosType, long? CapacityMB);

/// <summary>
/// 표시 순간의 하드웨어 사실 (2026-12-05 저녁, 정태웅 "ㅊ. 넣기", docs/hardware-signals-research.md 6절 3번). 콘솔판만(CollectorHostOptions.HardwareSignals).
/// 전부 비관리자 · 읽기 전용 · 표시할 때 한 번이다(12/5 스파이크: 장치 속성 1 ms, 디스크 건강 18 ms, PnP 기록 되읽기는 아래 Collect 가 잰다).
///   · 장치 드라이버 변경 — PnP 설정 기록 400 의 최근 30일. Windows 기본 포함 드라이버(DriverInbox)는 뺀다(부팅마다 다시 설정되는 소프트웨어 장치가 많다).
///     엔진의 change_history 에 kind "driver_update" 로 넘긴다 — 엔진은 그 장치를 'other_driver' 후보로 올리고, 점검 단계 rollback_peripheral_driver 의
///     조치 driver_rollback:{장치 이름} 을 실행기가 그 이름으로 찾는다. 그래서 이름이 실행기의 이름과 같아야 한다.
///   · 디스크 건강(MSFT_PhysicalDisk.HealthStatus) → 엔진의 storage.disks[].health(good | warning | bad). 모델명만 — 시리얼은 읽지 않는다.
///   · PCIe 링크의 현재/최대 속도 · 폭, 메모리의 정격/설정 속도 → 엔진이 아직 읽지 않는 칸이라 엔진 스냅샷의 hardware 칸에만(판단은 하지 않는다).
/// 개인정보: 장치 인스턴스 id 에는 USB 장치의 일련번호가 들어갈 수 있어 엔진 스냅샷에 넣지 않는다(원본 snapshot.json 에만, 이름과 함께).
/// </summary>
public sealed class HardwareFacts
{
    public List<DriverChange> DriverChanges { get; } = new();
    public List<DiskHealthFact> Disks { get; } = new();
    public List<PcieLinkFact> Pcie { get; } = new();
    public List<MemoryModuleFact> Memory { get; } = new();

    public const int DriverDays = 30;
    public const int MaxDriverRows = 20;

    /// <summary>
    /// PnP 400 기록들 → 장치별 드라이버 변경(가장 최근 것부터, 많아야 maxRows). 판단 없이 기록을 묶기만 한다:
    /// 장치마다 마지막 기록의 드라이버(INF · 판)가 지금 드라이버이고, 그 드라이버가 처음 붙은 기록의 시각을 쓴다. Windows 기본 포함 드라이버 ·
    /// 드라이버 이름이 없는 기록(드라이버 없이 설정된 장치)은 뺀다. 표시 시각 뒤의 기록은 쓰지 않는다.
    /// </summary>
    public static List<DriverChange> DriverChangesFrom(IEnumerable<PnpDriverRecord> records, Func<string, string?> nameOf, DateTimeOffset markTime, int maxRows = MaxDriverRows)
    {
        var list = new List<DriverChange>();
        foreach (var g in records.Where(r => r.Time <= markTime).GroupBy(r => r.InstanceId, StringComparer.OrdinalIgnoreCase))
        {
            var ordered = g.OrderBy(r => r.Time).ToList();
            var last = ordered[^1];
            if (last.Inbox || string.IsNullOrEmpty(last.Inf) || string.IsNullOrEmpty(last.Version)) continue;
            static bool Same(PnpDriverRecord a, PnpDriverRecord b) =>
                string.Equals(a.Inf, b.Inf, StringComparison.OrdinalIgnoreCase) && string.Equals(a.Version, b.Version, StringComparison.OrdinalIgnoreCase);
            int first = ordered.Count - 1;
            while (first > 0 && Same(ordered[first - 1], last)) first--;
            string? prev = first > 0 ? ordered[first - 1].Version : null;
            var since = ordered[first];
            list.Add(new DriverChange(since.Time, g.Key, nameOf(g.Key) ?? g.Key, last.Inf, last.Version, prev, last.Provider,
                                      ordered.Skip(first).Any(r => r.DeviceUpdated)));
        }
        return list.OrderByDescending(c => c.Time).Take(maxRows).ToList();
    }

    /// <summary>엔진의 storage.disks[].health 값: 0 Healthy → good, 1 Warning → warning, 2 Unhealthy → bad, 그 밖(5 Unknown 등) → null(칸을 뺀다).</summary>
    public static string? HealthWord(int? healthStatus) => healthStatus switch { 0 => "good", 1 => "warning", 2 => "bad", _ => null };

    /// <summary>표시 순간에 모은다. status 에 부분마다 결과 · 걸린 시간 · 실패 까닭을 적는다(실패해도 나머지는 계속 — 원칙 4).</summary>
    public static HardwareFacts Collect(DateTimeOffset markTime, Dictionary<string, object> status)
    {
        var facts = new HardwareFacts();
        void Part(string name, Func<int> f)
        {
            var sw = Stopwatch.StartNew();
            try { int n = f(); status[name] = new { status = "ok", count = n, ms = sw.ElapsedMilliseconds }; }
            catch (Exception e) { status[name] = new { status = "unavailable", reason = $"{e.GetType().Name}: {e.Message}", ms = sw.ElapsedMilliseconds }; }
        }
        Part("driverChanges", () =>
        {
            var recs = ReadPnp400(DriverDays);
            facts.DriverChanges.AddRange(DriverChangesFrom(recs, Cm.DeviceName, markTime));
            return facts.DriverChanges.Count;
        });
        Part("disks", () => { facts.Disks.AddRange(ReadDisks()); return facts.Disks.Count; });
        Part("pcie", () => { facts.Pcie.AddRange(ReadPcie()); return facts.Pcie.Count; });
        Part("memory", () => { facts.Memory.AddRange(ReadMemory()); return facts.Memory.Count; });
        return facts;
    }

    private static readonly XNamespace Ev = "http://schemas.microsoft.com/win/2004/08/events/event";

    /// <summary>PnP 설정 기록 400 의 최근 days 일. 칸은 이름으로 읽는다(DeviceInstanceId · DriverName · DriverVersion · DriverProvider · DriverInbox · DeviceUpdated — 12/5 이 PC 의 XML 로 확인).</summary>
    public static List<PnpDriverRecord> ReadPnp400(int days)
    {
        var list = new List<PnpDriverRecord>();
        long ms = (long)TimeSpan.FromDays(days).TotalMilliseconds;
        var q = new EventLogQuery("Microsoft-Windows-Kernel-PnP/Configuration", PathType.LogName, $"*[System[EventID=400 and TimeCreated[timediff(@SystemTime) <= {ms}]]]");
        using var reader = new EventLogReader(q);
        for (EventRecord? rec = reader.ReadEvent(); rec != null; rec = reader.ReadEvent())
        {
            using (rec)
            {
                if (rec.TimeCreated is not { } t) continue;
                var data = XDocument.Parse(rec.ToXml()).Descendants(Ev + "Data")
                    .Where(d => d.Attribute("Name") != null)
                    .GroupBy(d => (string)d.Attribute("Name")!).ToDictionary(x => x.Key, x => x.First().Value);
                string? V(string k) => data.TryGetValue(k, out var v) && v.Length > 0 && !string.Equals(v, "null", StringComparison.OrdinalIgnoreCase) ? v : null;
                if (V("DeviceInstanceId") is not { } id) continue;
                list.Add(new PnpDriverRecord(new DateTimeOffset(t), id, V("DriverName"), V("DriverVersion"), V("DriverProvider"),
                    string.Equals(V("DriverInbox"), "true", StringComparison.OrdinalIgnoreCase), string.Equals(V("DeviceUpdated"), "true", StringComparison.OrdinalIgnoreCase)));
            }
        }
        return list;
    }

    private static List<DiskHealthFact> ReadDisks()
    {
        var list = new List<DiskHealthFact>();
        var scope = new ManagementScope(@"root\Microsoft\Windows\Storage");
        using var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT FriendlyName, HealthStatus, MediaType, BusType FROM MSFT_PhysicalDisk"));
        s.Options.Timeout = TimeSpan.FromSeconds(10);
        foreach (ManagementBaseObject mo in s.Get())
            using (mo)
            {
                string name = (mo["FriendlyName"] as string)?.Trim() is { Length: > 0 } n ? n : "(이름 없음)";
                int? health = mo["HealthStatus"] is { } h ? Convert.ToInt32(h) : null;
                int? media = mo["MediaType"] is { } m ? Convert.ToInt32(m) : null;
                int? bus = mo["BusType"] is { } b ? Convert.ToInt32(b) : null;
                list.Add(new DiskHealthFact(name, HealthWord(health),
                    media switch { 3 => "HDD", 4 => "SSD", 5 => "SCM", null => null, _ => media.ToString() },
                    bus switch { 17 => "NVMe", 11 => "SATA", 7 => "USB", 8 => "RAID", 10 => "SAS", 3 => "ATA", 1 => "SCSI", null => null, _ => bus.ToString() }));
            }
        return list;
    }

    private static List<MemoryModuleFact> ReadMemory()
    {
        var list = new List<MemoryModuleFact>();
        using var s = new ManagementObjectSearcher("SELECT Speed, ConfiguredClockSpeed, SMBIOSMemoryType, Capacity FROM Win32_PhysicalMemory");
        s.Options.Timeout = TimeSpan.FromSeconds(10);
        foreach (ManagementBaseObject mo in s.Get())
            using (mo)
            {
                static uint? U(object? o) => o == null ? null : Convert.ToUInt32(o);
                long? cap = mo["Capacity"] is { } c ? (long)(Convert.ToUInt64(c) / (1024 * 1024)) : null;
                list.Add(new MemoryModuleFact(U(mo["Speed"]), U(mo["ConfiguredClockSpeed"]), U(mo["SMBIOSMemoryType"]), cap));
            }
        return list;
    }

    /// <summary>PCI 장치 가운데 그래픽 · 저장장치 제어기 · 네트워크의 링크 속도 · 폭(현재 / 최대). 속성이 없는 장치(브리지 등)는 뺀다.</summary>
    private static List<PcieLinkFact> ReadPcie()
    {
        var list = new List<PcieLinkFact>();
        foreach (var (id, name, cls) in Cm.PresentDevices("PCI"))
        {
            if (cls is not ("Display" or "SCSIAdapter" or "HDC" or "Net")) continue;
            if (Cm.CM_Locate_DevNodeW(out uint dev, id, 0) != 0) continue;
            uint? width = Cm.ReadUInt32(dev, Cm.PciFmtid, 10);
            if (width is null) continue;
            list.Add(new PcieLinkFact(name, cls, Cm.ReadUInt32(dev, Cm.PciFmtid, 9), width, Cm.ReadUInt32(dev, Cm.PciFmtid, 11), Cm.ReadUInt32(dev, Cm.PciFmtid, 12)));
        }
        return list;
    }

    /// <summary>
    /// 구성 관리자(cfgmgr32) · SetupAPI 읽기. DEVPKEY 값: Device_FriendlyName = {a45c254e-…}, 14 · Device_DeviceDesc = 2,
    /// PciDevice_CurrentLinkSpeed/Width · MaxLinkSpeed/Width = {3ab22e31-8264-4b4e-9af5-a8d2d8e33e62}, 9 · 10 · 11 · 12(12/5 스파이크 HW-Probe 로 순서 확인).
    /// </summary>
    internal static class Cm
    {
        public static readonly Guid PciFmtid = new("3AB22E31-8264-4b4e-9AF5-A8D2D8E33E62");
        private static readonly Guid DeviceFmtid = new("a45c254e-df1c-4efd-8020-67d146a850e0");

        [StructLayout(LayoutKind.Sequential)] private struct DEVPROPKEY { public Guid fmtid; public uint pid; }
        [StructLayout(LayoutKind.Sequential)] private struct SP_DEVINFO_DATA { public int cbSize; public Guid ClassGuid; public int DevInst; public IntPtr Reserved; }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] public static extern uint CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern uint CM_Get_DevNode_PropertyW(uint devInst, ref DEVPROPKEY key, out uint type, byte[]? buffer, ref uint size, uint flags);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr SetupDiGetClassDevsW(IntPtr cls, string? enumerator, IntPtr hwnd, int flags);
        [DllImport("setupapi.dll", SetLastError = true)] private static extern bool SetupDiEnumDeviceInfo(IntPtr set, int index, ref SP_DEVINFO_DATA data);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool SetupDiGetDeviceInstanceIdW(IntPtr set, ref SP_DEVINFO_DATA data, StringBuilder id, int size, out int need);
        [DllImport("setupapi.dll", SetLastError = true)] private static extern bool SetupDiGetDeviceRegistryPropertyW(IntPtr set, ref SP_DEVINFO_DATA data, int prop, out int type, byte[] buf, int size, out int need);
        [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        public static uint? ReadUInt32(uint dev, Guid fmtid, uint pid)
        {
            var key = new DEVPROPKEY { fmtid = fmtid, pid = pid };
            uint size = 4; var buf = new byte[4];
            uint cr = CM_Get_DevNode_PropertyW(dev, ref key, out uint type, buf, ref size, 0);
            return cr == 0 && type == 7 /* DEVPROP_TYPE_UINT32 */ ? BitConverter.ToUInt32(buf, 0) : null;
        }

        private static string? ReadString(uint dev, Guid fmtid, uint pid)
        {
            var key = new DEVPROPKEY { fmtid = fmtid, pid = pid };
            uint size = 0;
            CM_Get_DevNode_PropertyW(dev, ref key, out _, null, ref size, 0);
            if (size == 0 || size > 4096) return null;
            var buf = new byte[size];
            if (CM_Get_DevNode_PropertyW(dev, ref key, out uint type, buf, ref size, 0) != 0 || type != 0x12 /* DEVPROP_TYPE_STRING */) return null;
            var s = Encoding.Unicode.GetString(buf, 0, (int)size).TrimEnd('\0');
            return s.Length > 0 ? s : null;
        }

        /// <summary>장치 인스턴스 id → 이름(FriendlyName, 없으면 DeviceDesc). 지금 꽂혀 있지 않은 장치도 찾는다(CM_LOCATE_DEVNODE_PHANTOM). 못 찾으면 null.</summary>
        public static string? DeviceName(string instanceId)
        {
            if (CM_Locate_DevNodeW(out uint dev, instanceId, 0x1 /* PHANTOM */) != 0) return null;
            return ReadString(dev, DeviceFmtid, 14) ?? ReadString(dev, DeviceFmtid, 2);
        }

        public static List<(string Id, string Name, string? Class)> PresentDevices(string enumerator)
        {
            var list = new List<(string, string, string?)>();
            IntPtr set = SetupDiGetClassDevsW(IntPtr.Zero, enumerator, IntPtr.Zero, 0x2 | 0x4 /* PRESENT | ALLCLASSES */);
            if (set == new IntPtr(-1)) return list;
            try
            {
                for (int i = 0; ; i++)
                {
                    var d = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>() };
                    if (!SetupDiEnumDeviceInfo(set, i, ref d)) break;
                    var id = new StringBuilder(512);
                    if (!SetupDiGetDeviceInstanceIdW(set, ref d, id, id.Capacity, out _)) continue;
                    string? Prop(int p)
                    {
                        var buf = new byte[1024];
                        if (!SetupDiGetDeviceRegistryPropertyW(set, ref d, p, out _, buf, buf.Length, out int need)) return null;
                        var v = Encoding.Unicode.GetString(buf, 0, Math.Min(need, buf.Length)).TrimEnd('\0');
                        return v.Length > 0 ? v : null;
                    }
                    list.Add((id.ToString(), Prop(0xC) ?? Prop(0) ?? id.ToString(), Prop(7)));
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return list;
        }
    }
}
