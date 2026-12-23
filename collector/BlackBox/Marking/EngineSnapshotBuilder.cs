using System.Text.Json;
using BlackBox.Core;

namespace BlackBox.Marking;

/// <summary>
/// 덤프를 추론 엔진 입력 규격(engine/docs/snapshot_schema.md v1.1)으로 변환한다.
/// 스키마 약속: 수집 실패 항목은 빈 값 대신 필드 자체를 생략, 시각은 ISO-8601+오프셋,
/// 센서가 없으면 sensors를 아예 뺀다 (0을 넣지 않는다).
/// 변환은 포맷팅일 뿐 분석이 아니다 — 추론은 엔진의 몫.
/// 추가 필드(엔진 미지 필드는 무시됨을 2026-10-28 확인): significance — 제안서 docs/schema-extension-proposal.md.
/// </summary>
public static class EngineSnapshotBuilder
{
    public static object Build(
        DateTimeOffset markTime,
        string kind,
        EventLogTrigger? trigger,
        IReadOnlyList<SignalEvent> events,
        EngineFacts facts,
        List<string>? crashModulePaths,
        SignificanceResult? significance,
        object? resourceTrends = null,
        ManualMark? manual = null,
        IReadOnlyList<EventLogTrigger>? mergedTriggers = null,
        ProcessDetailLookup? processLookup = null)
    {
        // 증상·범위는 TriggerClassifier 결과를 그대로 쓴다. manual은 콘솔 `m slow blender` 또는 UI 증상 대화상자가 채운다.
        string symType = trigger?.Class.SymptomType ?? manual?.Symptom ?? "unknown";
        string symScope = trigger?.Class.Scope ?? (manual?.Target is { Length: > 0 } ? "single_app" : "unknown");
        string triggerKind = trigger is null
            ? "hotkey"
            : kind is "crash-1000" or "crash-1001" or "hang-1002" or "hang-1001" or BlackBox.Sources.BrowserCrashReportSource.TriggerKind or CrashExitCodes.TriggerKind ? "auto_app_crash" : "auto_system";

        // 버퍼 이벤트에서 엔진용 events / sensors.samples / processes 추출
        var engineEvents = new List<object>();
        var eventGroup = new List<string?>();   // 행마다 상한을 거는 묶음(공급자/id) — 하드웨어 계열만, 나머지는 null (12/5 저녁)
        var sensorSamples = new List<Dictionary<string, object>>();
        List<string> processes = new();
        foreach (var e in events)
        {
            try
            {
                using var doc = JsonDocument.Parse(e.PayloadJson);
                var root = doc.RootElement;
                switch (e.Source)
                {
                    case "eventlog":
                    {
                        var ev = new Dictionary<string, object> { ["time"] = e.Timestamp, ["id"] = root.GetProperty("id").GetInt32() };
                        if (root.TryGetProperty("provider", out var pv) && pv.GetString() is { } prov) ev["provider"] = prov;
                        if (root.TryGetProperty("subject", out var su) && su.GetString() is { } subj) ev["subject"] = subj;
                        if (root.TryGetProperty("faultingModule", out var fm) && fm.GetString() is { } mod) ev["faulting_module"] = mod;
                        // 12/4 06:45: Windows 오류 보고(1001)의 유형 이름 — 이미 이벤트 기록에 있던 값(werEventType)이다. 병합된 트리거 행에는 11/15 부터
                        // 같은 이름으로 넘겨 왔고 이벤트 행에만 빠져 있었다: 행만 보면 크래시 보고인지 응답 없음 보고인지 알 수 없었다
                        if (root.TryGetProperty("werEventType", out var wt) && wt.ValueKind == JsonValueKind.String && wt.GetString() is { Length: > 0 } wtype) ev["wer_event_type"] = wtype;
                        // 12/4: 응답 없음 보고서가 적은 '기다리던 상대', 그리고 '예전 보고서를 다시 보낸 것'이라는 표시 — 읽은 대로 넘기고 판단은 엔진이 한다
                        if (root.TryGetProperty("waitingOnProcess", out var wo) && wo.ValueKind == JsonValueKind.String && wo.GetString() is { Length: > 0 } waited) ev["waiting_on"] = waited;
                        if (root.TryGetProperty("staleReport", out var sr) && sr.ValueKind == JsonValueKind.True) ev["stale_report"] = true;
                        // 12/5 저녁: WHEA 오류의 부품(memory | cpu | pcie) — 엔진 signals::wheaComponent 가 이 칸을 먼저 본다
                        if (root.TryGetProperty("component", out var cp) && cp.ValueKind == JsonValueKind.String && cp.GetString() is { Length: > 0 } comp) ev["component"] = comp;
                        string? provName = ev.TryGetValue("provider", out var pn) ? pn as string : null;
                        engineEvents.Add(ev);
                        eventGroup.Add(HardwareEvents.IsCapped(provName) ? $"{provName}/{ev["id"]}" : null);
                        break;
                    }
                    case "sensors" when root.TryGetProperty("sensors", out var arr):
                    {
                        double? gpuTemp = null, gpuClock = null;
                        // 주 GPU(메모리 총량 최대, SensorSource 가 primaryGpu 로 기록). 없던 시절 덤프는 NVIDIA 로 폴백 — AMD 외장 GPU PC 에서도 동작하도록(10/29)
                        string gpuHw = root.TryGetProperty("primaryGpu", out var pg) && pg.GetString() is { Length: > 0 } pgName ? pgName : "NVIDIA";
                        foreach (var s in arr.EnumerateArray())
                        {
                            if (!(s.GetProperty("hw").GetString() ?? "").Contains(gpuHw, StringComparison.OrdinalIgnoreCase)) continue;
                            if (s.GetProperty("name").GetString() != "GPU Core") continue;
                            var t = s.GetProperty("type").GetString();
                            if (t == "Temperature") gpuTemp = s.GetProperty("value").GetDouble();
                            else if (t == "Clock") gpuClock = s.GetProperty("value").GetDouble();
                        }
                        // 12/5 저녁: 같은 GPU 의 클럭 사유 비트(NVML) — 엔진의 throttling · gpu_power_limit_reason 칸. 읽지 못했으면 칸을 뺀다
                        bool? throttling = null; string? limitReason = null;
                        if (root.TryGetProperty("gpuClockReasons", out var cr) && cr.ValueKind == JsonValueKind.Object
                            && cr.TryGetProperty("throttling", out var th) && th.ValueKind is JsonValueKind.True or JsonValueKind.False)
                        {
                            throttling = th.GetBoolean();
                            if (cr.TryGetProperty("limitReason", out var lr) && lr.GetString() is { Length: > 0 } why) limitReason = why;
                        }
                        if (gpuTemp.HasValue || gpuClock.HasValue || throttling.HasValue)
                        {
                            var sample = new Dictionary<string, object> { ["time"] = e.Timestamp };
                            if (gpuTemp.HasValue) sample["gpu_temp"] = gpuTemp.Value;
                            if (gpuClock.HasValue) sample["gpu_clock"] = gpuClock.Value;
                            if (throttling.HasValue) sample["throttling"] = throttling.Value;
                            if (limitReason != null) sample["gpu_power_limit_reason"] = limitReason;
                            sensorSamples.Add(sample);
                        }
                        break;
                    }
                    case "processes" when root.TryGetProperty("processes", out var procs):
                    {
                        var names = new List<string>();
                        foreach (var p in procs.EnumerateArray())
                            if (p.TryGetProperty("name", out var nm) && nm.GetString() is { } n) names.Add(n);
                        if (names.Count > 0) processes = names; // 가장 최신 스냅샷이 남는다
                        break;
                    }
                }
            }
            catch { /* 형식이 다른 이벤트는 건너뛴다 */ }
        }

        // 시스템 전체 사건(41·4101·라이브 덤프·WHEA·BSOD)의 ProcessName 은 "BugcheckCode 0" 같은 부가 정보라 대상 프로그램이 아니다(10/29 재생 덤프에서 발견)
        string targetProcess = trigger != null
            ? (trigger.Class.Scope == "single_app" ? trigger.ProcessName ?? "" : "")
            : manual?.Target ?? "";
        var snapshot = new Dictionary<string, object?>
        {
            ["schema_version"] = "1.1",
            ["snapshot_id"] = $"{markTime:yyyyMMdd-HHmmss}-{kind}",
            ["marked_at"] = markTime,
            ["trigger"] = trigger != null
                ? new { kind = triggerKind, event_id = trigger.EventId }
                : (object)new { kind = triggerKind },
            // logical_cpus (2026-12-03): 프로세스 CPU% 는 전체 코어 대비 값이라, 코어 수를 모르면 "코어 하나를 다 썼다"(멈춘 탭의
            // 끝나지 않는 스크립트: 2코어에서 42~49%)와 "조금 썼다"를 가릴 수 없다. 이 프로세스에 보이는 논리 프로세서 수.
            ["host"] = new { os = $"Windows {Environment.OSVersion.Version}", sensor_support = sensorSamples.Count > 0, logical_cpus = Environment.ProcessorCount },
            ["symptom"] = new
            {
                type = symType,
                target_process = targetProcess,
                scope = symScope,
                started_at = trigger?.EventTime ?? markTime,
                faulting_modules = trigger?.FaultingModule is { Length: > 0 } f ? new[] { f } : Array.Empty<string>(),
            },
        };

        if (significance != null)
            snapshot["significance"] = new { score = significance.Score, tier = significance.Tier, tags = significance.Tags };

        // 확장 필드(docs/schema-extension-proposal.md D): 60분 자원 추세 — 엔진의 slow 증상 판정 입력. 엔진은 미지 필드를 무시한다.
        if (resourceTrends != null)
            snapshot["resource_trends"] = resourceTrends;

        // 확장 필드(11/12): 덤프 창(마킹 전 5분~후 30초)의 자원 요약. 60분 추세는 프로세스가 10분 이상 살아야 채워지므로
        // 방금 켠 프로그램이 만든 느려짐은 여기에만 남는다. 요약 실패가 덤프를 잃게 하면 안 된다 — 실패하면 필드를 뺀다.
        try
        {
            if (RecentResources.Summarize(events, markTime, processLookup) is { } recent)
                snapshot["resource_recent"] = recent;
        }
        catch { /* 필드 생략 */ }

        // 확장 필드(12/4): 덤프 창에서 응답이 없던 창과 그 스레드의 대기 사슬. 멈춘 창이 없었으면 필드가 없다.
        try
        {
            if (HangWaits.Summarize(events, markTime) is { } hangs)
                snapshot["hang_waits"] = hangs;
        }
        catch { /* 필드 생략 */ }

        // 확장 필드(12/4): 덤프 창에서 화면 맨 앞에 있던 프로그램(이름과 측정 횟수뿐 — 창 제목은 읽지 않는다).
        try
        {
            if (ForegroundSeen.Summarize(events, markTime) is { } front)
                snapshot["foreground"] = front;
        }
        catch { /* 필드 생략 */ }

        // 확장 필드(11/15): 쿨다운(10초) 안에 뒤따라 와서 이 덤프에 병합된 다른 자동 트리거.
        // 덤프의 증상(symptom)은 먼저 온 트리거의 것이다. 11/14 실험실: GPU 복제본의 LiveKernelEvent 2~6초 뒤에 온 프로그램 크래시가
        // 병합돼, 스냅샷만 보면 "시스템 전체 멈춤"이고 크래시는 이벤트 목록에만 있었다(크래시 실행 9개 중 2개).
        // 여기서는 뒤따라 온 사건이 있었다는 사실만 적는다 — 어느 쪽이 사용자의 문제인지는 판단하지 않는다.
        if (mergedTriggers is { Count: > 0 })
            snapshot["merged_triggers"] = mergedTriggers.Select(m => new
            {
                kind = m.Kind,
                event_id = m.EventId,
                received_at = m.ReceivedAt,
                process = m.ProcessName,
                faulting_module = m.FaultingModule,
                exception_code = m.ExceptionCode,
                wer_event_type = m.WerEventType,
                waiting_on = m.WaitingOnProcess,
                symptom_type = m.Class.SymptomType,
            }).ToList();

        // 확장 필드(11/15): 덤프 창에서 끝난 프로세스의 종료 코드(이름·코드별 묶음). 크래시 이벤트 없이 꺼진 프로그램은
        // 여기에만 남는다 — 마킹 시점의 프로세스 목록에는 이미 없다. 적기만 하고 판단하지 않는다(ProcessExits 주석).
        try
        {
            if (ProcessExits.Summarize(events, markTime, targetProcess) is { } exits)
                snapshot["process_exits"] = exits;
        }
        catch { /* 필드 생략 */ }

        if (processes.Count > 0)
            snapshot["processes"] = processes.Take(300).ToList();

        if (crashModulePaths is { Count: > 0 } && targetProcess.Length > 0)
            snapshot["modules"] = crashModulePaths.Select(p =>
            {
                string? company = null, version = null;
                try
                {
                    var vi = System.Diagnostics.FileVersionInfo.GetVersionInfo(p);
                    company = string.IsNullOrWhiteSpace(vi.CompanyName) ? null : vi.CompanyName;
                    version = string.IsNullOrWhiteSpace(vi.FileVersion) ? null : vi.FileVersion;
                }
                catch { /* 파일 없음·접근 불가 — 필드 생략 */ }
                // 확장 필드(12/3 낮): 파일에 박힌 서명의 서명자 이름. 버전 정보가 없는 DLL(Edge 의 ffmpeg.dll)이 누구 것인지 알려 주는
                // 유일한 단서다. 이름만 적는다 — 서명 검증도, "같은 제조사인가"의 판단도 하지 않는다(ModuleSigner 주석).
                // microsoft_signed 는 예전처럼 제조사 이름이 있을 때만 적는다. 없으면 엔진이 signer 를 보고 정한다.
                string? signer = ModuleSigner.TryRead(p);
                var m = new Dictionary<string, object> { ["process"] = targetProcess, ["name"] = Path.GetFileName(p), ["path"] = p };
                if (company != null) { m["company"] = company; m["microsoft_signed"] = company.Contains("Microsoft", StringComparison.OrdinalIgnoreCase); }
                if (version != null) m["version"] = version;
                if (signer != null) m["signer"] = signer;
                return m;
            }).ToList();

        var drivers = new List<object>();
        foreach (var (name, _) in facts.NonStandardDrivers)
            drivers.Add(new { name });
        foreach (var mf in facts.Minifilters)
            drivers.Add(new { name = mf, type = "kernel_filter" });
        if (drivers.Count > 0)
            snapshot["drivers"] = drivers;

        if (facts.KeyboardUpper.Count > 0 || facts.MouseUpper.Count > 0)
            snapshot["device_filters"] = new { keyboard_upper = facts.KeyboardUpper, mouse_upper = facts.MouseUpper };

        if (facts.SecurityProducts.Count > 0)
            snapshot["security"] = new { realtime_av = facts.SecurityProducts };

        // 설치 이력 + (12/5 저녁) 장치 드라이버 변경. 행의 칸은 예전과 같다(time · kind · subject · version) — 드라이버 행은 kind 가 driver_update 이고,
        // subject 는 장치의 이름(실행기가 driver_rollback:{subject} 로 그 장치를 찾는다), version 은 "이전 → 지금"(이전을 모르면 지금만). 인스턴스 id 는 넣지 않는다.
        var changes = facts.RecentInstalls
            .Select(i => (object)new { time = $"{i.Date}T00:00:00{markTime:zzz}", kind = "install", subject = i.Name, version = i.Version })
            .ToList();
        if (facts.Hardware is { } hwf)
            changes.AddRange(hwf.DriverChanges.Select(c => (object)new
            {
                time = c.Time.ToOffset(markTime.Offset),
                kind = "driver_update",
                subject = c.Device,
                version = c.PreviousVersion is { } prev && prev != c.Version ? $"{prev} → {c.Version}" : c.Version,
            }));
        if (changes.Count > 0)
            snapshot["change_history"] = changes;

        // 12/5 저녁: 더 받기 시작한 하드웨어 계열(WHEA · 저장장치)은 (공급자, id) 묶음마다 가장 최근 HardwareEvents.RowsPerGroup 행만 넘긴다 —
        // 정정된 오류 · 불량 블록은 1분에 수십 건 몰린다(이 PC: disk 7 이 1분 안에 26건). 버린 수는 events_capped 에 적는다(엔진 · AI 묶음은 읽지 않는 칸).
        if (engineEvents.Count > 0)
        {
            var keep = new bool[engineEvents.Count];
            var capped = new Dictionary<string, int>();
            var seen = new Dictionary<string, int>();
            for (int i = engineEvents.Count - 1; i >= 0; i--)
            {
                if (eventGroup[i] is not { } g) { keep[i] = true; continue; }
                int n = seen.GetValueOrDefault(g) + 1;
                seen[g] = n;
                if (n <= HardwareEvents.RowsPerGroup) keep[i] = true;
                else capped[g] = capped.GetValueOrDefault(g) + 1;
            }
            snapshot["events"] = engineEvents.Where((_, i) => keep[i]).ToList();
            if (capped.Count > 0) snapshot["events_capped"] = capped;
        }

        // 12/5 저녁: 디스크 건강 → 엔진의 storage.disks[](name · health). 건강을 모르는 디스크는 health 칸을 뺀다(0 이나 good 을 지어내지 않는다)
        if (facts.Hardware is { Disks.Count: > 0 } hwd)
            snapshot["storage"] = new
            {
                disks = hwd.Disks.Select(d =>
                {
                    var row = new Dictionary<string, object> { ["name"] = d.Name };
                    if (d.Health != null) row["health"] = d.Health;
                    if (d.Media != null) row["media"] = d.Media;
                    if (d.Bus != null) row["bus"] = d.Bus;
                    return row;
                }).ToList(),
            };
        // 12/5 저녁: 엔진이 아직 읽지 않는 하드웨어 사실 — PCIe 링크(현재/최대 속도 · 폭), 메모리(정격 · 설정 속도). 판단하지 않고 적기만 한다
        if (facts.Hardware is { } hwx && (hwx.Pcie.Count > 0 || hwx.Memory.Count > 0))
            snapshot["hardware"] = new
            {
                pcie = hwx.Pcie.Select(x => new { name = x.Name, @class = x.Class, link_speed = x.Speed, link_width = x.Width, max_link_speed = x.MaxSpeed, max_link_width = x.MaxWidth }).ToList(),
                memory = hwx.Memory.Select(m => new { speed_mts = m.SpeedMts, configured_mts = m.ConfiguredMts, smbios_type = m.SmbiosType, capacity_mb = m.CapacityMB }).ToList(),
            };

        if (sensorSamples.Count > 0)
            snapshot["sensors"] = new { samples = sensorSamples };

        // 2026-12-09: 블루스크린 기록이면 Windows 의 미니덤프에서 블루스크린 코드와 원인 드라이버를 읽는다(KernelMinidump — 읽기만).
        // C:\Windows\Minidump 는 관리자만 읽을 수 있다 — 권한이 없으면 그 사실을 기록에 남긴다(원칙 4 · 5).
        if (kind is "bsod-41" or "bsod-1001")
            AddKernelMinidumps(snapshot, markTime);

        return snapshot;
    }

    /// <summary>표시 시각 앞 1시간 ~ 뒤 10분에 쓰인 미니덤프를 읽어 엔진의 minidumps[](kind "kernel")로 넣는다.</summary>
    public static void AddKernelMinidumps(Dictionary<string, object?> snapshot, DateTimeOffset markTime, string dir = @"C:\Windows\Minidump")
    {
        try
        {
            var files = new DirectoryInfo(dir).GetFiles("*.dmp")
                .Where(f => f.LastWriteTime >= markTime.LocalDateTime.AddHours(-1) && f.LastWriteTime <= markTime.LocalDateTime.AddMinutes(10))
                .OrderByDescending(f => f.LastWriteTime).Take(3).ToList();
            var rows = new List<Dictionary<string, object>>();
            var failed = new List<string>();   // 2026-12-09 점검(review 4.4, 원칙 4): 전에는 읽지 못한 까닭을 버리고 "미니덤프를 읽지 못함"만 남겼다
            foreach (var f in files)
            {
                var md = KernelMinidump.Read(f.FullName);
                if (md.Status != "ok") { failed.Add($"{f.Name}: {md.Why ?? md.Status}"); continue; }
                var row = new Dictionary<string, object> { ["time"] = new DateTimeOffset(f.LastWriteTime), ["kind"] = "kernel", ["process"] = "System", ["bugcheck"] = $"0x{md.BugCheck:X}" };
                if (md.Culprit != null) row["faulting_module"] = md.Culprit;
                if (md.Why != null) row["note"] = md.Why;
                rows.Add(row);
            }
            if (rows.Count > 0) snapshot["minidumps"] = rows;
            else snapshot["minidump_status"] = new { status = "unavailable", reason = files.Count == 0 ? "그 시각의 미니덤프 파일이 없음" : "미니덤프를 읽지 못함 — " + string.Join(" · ", failed) };
        }
        catch (UnauthorizedAccessException)
        {
            snapshot["minidump_status"] = new { status = "unavailable", reason = @"권한 필요: C:\Windows\Minidump 는 관리자만 읽을 수 있음 — 수집기를 관리자 권한으로 켜면 원인 드라이버를 읽는다" };
        }
        catch (Exception ex)
        {
            snapshot["minidump_status"] = new { status = "unavailable", reason = $"{ex.GetType().Name}: {ex.Message}" };
        }
    }
}
