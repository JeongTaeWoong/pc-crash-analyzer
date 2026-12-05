using System.Text.Json;
using BlackBox.Core;
using BlackBox.Marking;
using BlackBox.Sources;
using Xunit;

namespace BlackBox.Tests;

/// <summary>
/// 하드웨어 신호 (2026-12-05 저녁, 정태웅 "ㅊ. 넣기" — docs/hardware-signals-research.md 6절):
/// WHEA 전부 · 저장장치 오류(버퍼만) · NVML 클럭 사유 비트 · 표시 순간의 드라이버 변경 · 디스크 건강 · PCIe · 메모리.
/// </summary>
public class HardwareSignalsTests
{
    private static readonly DateTimeOffset Mark = new(2026, 12, 5, 17, 0, 0, TimeSpan.FromHours(9));

    // ───────── 이벤트 구독 · 분류 ─────────

    [Theory]
    [InlineData(17, "pcie")]
    [InlineData(18, "cpu")]
    [InlineData(19, "cpu")]
    [InlineData(20, "cpu")]
    [InlineData(46, "memory")]
    [InlineData(47, "memory")]
    [InlineData(1, null)]
    [InlineData(3, null)]
    public void The_WHEA_component_follows_the_event_definition(int id, string? expected) =>
        Assert.Equal(expected, HardwareEvents.WheaComponent(id));

    [Fact]
    public void The_wider_condition_adds_all_WHEA_and_only_errors_and_warnings_of_the_storage_providers()
    {
        string c = HardwareEvents.SubscriptionCondition;
        Assert.Contains("Provider[@Name='Microsoft-Windows-WHEA-Logger']", c);
        foreach (var p in new[] { "disk", "Ntfs", "Microsoft-Windows-Ntfs", "stornvme", "storahci", "volmgr" }) Assert.Contains($"@Name='{p}'", c);
        Assert.Contains("Level=1 or Level=2 or Level=3", c);                       // Ntfs 98(정보) 같은 것은 받지 않는다
        // 참여자판(하드웨어 신호 끔)의 구독은 예전 그대로
        Assert.DoesNotContain("disk", EventLogSource.SystemCondition(false));
        Assert.Contains(c, EventLogSource.SystemCondition(true));
    }

    [Theory]
    [InlineData(47, "Microsoft-Windows-WHEA-Logger")]
    [InlineData(1, "Microsoft-Windows-WHEA-Logger")]
    [InlineData(7, "disk")]
    [InlineData(51, "disk")]
    [InlineData(55, "Microsoft-Windows-Ntfs")]
    [InlineData(11, "stornvme")]
    public void Corrected_errors_and_storage_errors_are_kept_in_the_buffer_and_never_mark(int id, string provider)
    {
        var c = TriggerClassifier.Classify("System", id, provider, null);
        Assert.False(c.IsTrigger);
    }

    [Fact]
    public void WHEA_17_to_20_still_mark_as_before() =>
        Assert.True(TriggerClassifier.Classify("System", 19, "Microsoft-Windows-WHEA-Logger", null).IsTrigger);

    // ───────── NVML ─────────

    [Theory]
    [InlineData(0x1UL, false, "none")]        // GpuIdle
    [InlineData(0x4UL, false, "power")]       // SwPowerCap — 고부하에서 흔한 정상 동작이라 throttling 아님
    [InlineData(0x80UL, false, "power")]      // HwPowerBrakeSlowdown
    [InlineData(0x8UL, true, "none")]         // HwSlowdown
    [InlineData(0x20UL, true, "thermal")]     // SwThermalSlowdown
    [InlineData(0x44UL, true, "thermal")]     // HwThermalSlowdown + SwPowerCap
    public void Clock_reasons_map_to_the_engine_fields(ulong reasons, bool throttling, string limit)
    {
        var (t, l) = NvmlReader.ToEngine(reasons);
        Assert.Equal(throttling, t);
        Assert.Equal(limit, l);
    }

    [Fact]
    public void Clock_reason_names_are_the_documented_bits() =>
        Assert.Equal(new[] { "GpuIdle", "SwPowerCap", "HwThermalSlowdown" }, NvmlReader.Names(0x45));

    // ───────── PnP 400 → 드라이버 변경 ─────────

    private static PnpDriverRecord R(int daysBefore, string id, string? inf, string? ver, bool inbox = false, bool updated = true) =>
        new(Mark.AddDays(-daysBefore), id, inf, ver, "Vendor", inbox, updated);

    [Fact]
    public void A_driver_change_is_dated_when_the_current_driver_first_came_and_names_the_previous_version()
    {
        var recs = new[]
        {
            R(20, @"DISPLAY\GSM7756\1", "monitor.inf", "10.0.26100.9278", inbox: true),
            R(2, @"DISPLAY\GSM7756\1", "oem13.inf", "1.1.2024.1203"),
            R(1, @"DISPLAY\GSM7756\1", "oem13.inf", "1.1.2024.1203", updated: false),   // 같은 드라이버를 다시 설정 — 변경이 아니다
        };
        var c = Assert.Single(HardwareFacts.DriverChangesFrom(recs, _ => "Generic Monitor (LG HDR WQHD)", Mark));
        Assert.Equal(Mark.AddDays(-2), c.Time);
        Assert.Equal("10.0.26100.9278", c.PreviousVersion);
        Assert.Equal("1.1.2024.1203", c.Version);
        Assert.Equal("Generic Monitor (LG HDR WQHD)", c.Device);
    }

    [Fact]
    public void Inbox_drivers_devices_without_a_driver_and_records_after_the_mark_are_left_out()
    {
        var recs = new[]
        {
            R(1, @"SWD\X\1", "c_swdevice.inf", "10.0.1", inbox: true),
            R(1, @"USB\VID_18D1\2", null, null),
            new PnpDriverRecord(Mark.AddMinutes(5), @"ROOT\SYSTEM\0001", "oem3.inf", "2.0.0.0", "PCA Lab", false, true),
        };
        Assert.Empty(HardwareFacts.DriverChangesFrom(recs, _ => null, Mark));
    }

    [Fact]
    public void The_device_name_falls_back_to_the_instance_id_and_the_newest_rows_are_kept()
    {
        var recs = Enumerable.Range(1, 30).Select(i => R(i, $@"ROOT\SYSTEM\{i:0000}", $"oem{i}.inf", "1.0")).ToList();
        var list = HardwareFacts.DriverChangesFrom(recs, _ => null, Mark, maxRows: 5);
        Assert.Equal(5, list.Count);
        Assert.Equal(@"ROOT\SYSTEM\0001", list[0].Device);          // 가장 최근 것부터
        Assert.Null(list[0].PreviousVersion);
    }

    [Theory]
    [InlineData(0, "good")]
    [InlineData(1, "warning")]
    [InlineData(2, "bad")]
    [InlineData(5, null)]
    public void Disk_health_words_are_the_engine_values(int status, string? word) => Assert.Equal(word, HardwareFacts.HealthWord(status));

    // ───────── 엔진 스냅샷 ─────────

    private static SignalEvent Ev(int secBeforeMark, string provider, int id, string? component = null)
    {
        var payload = new Dictionary<string, object?> { ["log"] = "System", ["id"] = id, ["provider"] = provider, ["subject"] = null };
        if (component != null) payload["component"] = component;
        return new SignalEvent(Mark.AddSeconds(-secBeforeMark), "eventlog", Json.Serialize(payload));
    }

    private static JsonElement Build(IReadOnlyList<SignalEvent> events, EngineFacts facts) =>
        JsonDocument.Parse(Json.Serialize(EngineSnapshotBuilder.Build(Mark, "manual", null, events, facts, null, null, null, new ManualMark("freeze", null)))).RootElement;

    [Fact]
    public void A_WHEA_row_carries_its_component_and_other_rows_do_not()
    {
        var s = Build(new[] { Ev(10, "Microsoft-Windows-WHEA-Logger", 47, "memory"), Ev(5, "disk", 7) }, new EngineFacts());
        var evs = s.GetProperty("events").EnumerateArray().ToList();
        Assert.Equal("memory", evs[0].GetProperty("component").GetString());
        Assert.False(evs[1].TryGetProperty("component", out _));
    }

    [Fact]
    public void A_burst_of_storage_errors_is_cut_to_the_newest_rows_and_the_cut_is_counted_but_app_crashes_are_not_cut()
    {
        var events = new List<SignalEvent>();
        for (int i = 0; i < 26; i++) events.Add(Ev(100 - i, "disk", 7));                       // 이 PC 의 11/16 처럼 1분 안에 26건
        for (int i = 0; i < 25; i++) events.Add(new SignalEvent(Mark.AddSeconds(-60 + i), "eventlog",
            Json.Serialize(new { log = "Application", id = 1000, provider = "Application Error", subject = "game.exe" })));
        var s = Build(events, new EngineFacts());
        var evs = s.GetProperty("events").EnumerateArray().ToList();
        Assert.Equal(HardwareEvents.RowsPerGroup, evs.Count(e => e.GetProperty("provider").GetString() == "disk"));
        Assert.Equal(25, evs.Count(e => e.GetProperty("id").GetInt32() == 1000));
        Assert.Equal(6, s.GetProperty("events_capped").GetProperty("disk/7").GetInt32());
        // 남은 것은 가장 최근 20건
        Assert.Equal(Mark.AddSeconds(-94), evs.First(e => e.GetProperty("provider").GetString() == "disk").GetProperty("time").GetDateTimeOffset());
    }

    private static SignalEvent Sensors(int secBeforeMark, object? clockReasons)
    {
        var sensors = new[] { new { hw = "NVIDIA GeForce RTX 4070 Ti SUPER", type = "Temperature", name = "GPU Core", value = 84.0 } };
        object payload = clockReasons == null
            ? new { primaryGpu = "NVIDIA GeForce RTX 4070 Ti SUPER", sensors }
            : new { primaryGpu = "NVIDIA GeForce RTX 4070 Ti SUPER", sensors, gpuClockReasons = clockReasons };
        return new SignalEvent(Mark.AddSeconds(-secBeforeMark), "sensors", Json.Serialize(payload));
    }

    [Fact]
    public void Clock_reasons_become_the_engine_sample_fields_and_are_left_out_when_not_read()
    {
        var s = Build(new[]
        {
            Sensors(10, new { gpu = "NVIDIA GeForce RTX 4070 Ti SUPER", reasons = "0x40", throttling = true, limitReason = "thermal" }),
            Sensors(8, new { status = "unavailable", reason = "nvml.dll 없음" }),
            Sensors(6, null),
        }, new EngineFacts());
        var samples = s.GetProperty("sensors").GetProperty("samples").EnumerateArray().ToList();
        Assert.True(samples[0].GetProperty("throttling").GetBoolean());
        Assert.Equal("thermal", samples[0].GetProperty("gpu_power_limit_reason").GetString());
        Assert.False(samples[1].TryGetProperty("throttling", out _));                 // 읽지 못했으면 칸을 뺀다(false 를 지어내지 않는다)
        Assert.False(samples[2].TryGetProperty("gpu_power_limit_reason", out _));
        Assert.Equal(84, samples[2].GetProperty("gpu_temp").GetDouble());
    }

    [Fact]
    public void Driver_changes_disks_and_links_go_into_the_engine_snapshot_without_instance_ids()
    {
        var hw = new HardwareFacts();
        hw.DriverChanges.Add(new DriverChange(Mark.AddMinutes(-20), @"USB\VID_056A&PID_0314\SERIAL123", "Wacom Tablet", "oem56.inf", "3.8.10.49", "10.0.26100.9711", "Wacom", true));
        hw.DriverChanges.Add(new DriverChange(Mark.AddDays(-3), @"ROOT\SYSTEM\0001", "PCA Test Device", "oem2.inf", "1.0.0.0", null, "PCA Lab", false));
        hw.Disks.Add(new DiskHealthFact("SanDisk Ultra 3D NVMe", "good", "SSD", "NVMe"));
        hw.Disks.Add(new DiskHealthFact("Old Disk", null, "HDD", "SATA"));
        hw.Pcie.Add(new PcieLinkFact("NVIDIA GeForce RTX 4070 Ti SUPER", "Display", 4, 8, 4, 16));
        hw.Memory.Add(new MemoryModuleFact(4800, 6000, 34, 32768));
        var facts = new EngineFacts { Hardware = hw };
        facts.RecentInstalls.Add(("Notepad++", "2026-12-01", "8.6.7"));

        var s = Build(Array.Empty<SignalEvent>(), facts);
        var ch = s.GetProperty("change_history").EnumerateArray().ToList();
        Assert.Equal("install", ch[0].GetProperty("kind").GetString());
        var tablet = ch[1];
        Assert.Equal("driver_update", tablet.GetProperty("kind").GetString());
        Assert.Equal("Wacom Tablet", tablet.GetProperty("subject").GetString());
        Assert.Equal("10.0.26100.9711 → 3.8.10.49", tablet.GetProperty("version").GetString());
        Assert.Equal(new[] { "time", "kind", "subject", "version" }, tablet.EnumerateObject().Select(p => p.Name).ToArray());   // 칸은 예전 행과 같다
        Assert.Equal("1.0.0.0", ch[2].GetProperty("version").GetString());
        Assert.DoesNotContain("SERIAL123", s.GetRawText());                         // 인스턴스 id(USB 일련번호)는 엔진 스냅샷에 없다

        var disks = s.GetProperty("storage").GetProperty("disks").EnumerateArray().ToList();
        Assert.Equal("good", disks[0].GetProperty("health").GetString());
        Assert.False(disks[1].TryGetProperty("health", out _));
        var link = s.GetProperty("hardware").GetProperty("pcie")[0];
        Assert.Equal(8, link.GetProperty("link_width").GetInt32());
        Assert.Equal(16, link.GetProperty("max_link_width").GetInt32());
        Assert.Equal(6000, s.GetProperty("hardware").GetProperty("memory")[0].GetProperty("configured_mts").GetInt32());
    }

    [Fact]
    public void Without_hardware_facts_the_snapshot_looks_as_before()
    {
        var facts = new EngineFacts();
        facts.RecentInstalls.Add(("Notepad++", "2026-12-01", "8.6.7"));
        var s = Build(new[] { Ev(5, "Application Error", 1000) }, facts);
        Assert.False(s.TryGetProperty("storage", out _));
        Assert.False(s.TryGetProperty("hardware", out _));
        Assert.False(s.TryGetProperty("events_capped", out _));
        Assert.Single(s.GetProperty("change_history").EnumerateArray());
    }
}
