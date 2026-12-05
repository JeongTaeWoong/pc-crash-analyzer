using System.Diagnostics;
using System.Globalization;
using System.Management;
using BlackBox.Core;
using BlackBox.Sources;
using Microsoft.Win32;

namespace BlackBox.Marking;

/// <summary>
/// 마킹 시점의 상태 스냅샷: 전체 프로세스 + 프로세스별 비시스템 DLL, 필터 드라이버, 센서 현재값, 최근 설치.
/// 전부 읽기 전용. 실패 항목은 unavailable로 기록하고 계속 진행한다.
/// </summary>
public sealed class StateSnapshotter
{
    private static readonly string WinDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static readonly string[] SystemRoots =
    {
        Path.Combine(WinDir, "System32"),
        Path.Combine(WinDir, "SysWOW64"),
        Path.Combine(WinDir, "WinSxS"),
    };

    private readonly SensorSource _sensorSource;
    private readonly bool _hardwareFacts;

    /// <param name="hardwareFacts">표시 순간의 하드웨어 사실(드라이버 변경 · 디스크 건강 · PCIe 링크 · 메모리 속도)도 모은다 — 2026-12-05 저녁, 콘솔판만.</param>
    public StateSnapshotter(SensorSource sensorSource, bool hardwareFacts = false)
    {
        _sensorSource = sensorSource;
        _hardwareFacts = hardwareFacts;
    }

    /// <param name="fgPidHint">단축키를 누른 순간의 전경 PID (참여자판: 증상 대화상자가 초점을 가져가기 전에 잡는다). 없으면 지금 전경.</param>
    public SnapshotResult Capture(int? fgPidHint = null)
    {
        var sw = Stopwatch.StartNew();
        var facts = new EngineFacts();
        int fgPid = fgPidHint is > 0 ? fgPidHint.Value : ProcessListSource.GetForegroundPid();
        // 항목별 소요 시간 — 중간발표 14쪽 "마킹 순간 1코어 ~10%" 원인 분석용(10/29)
        var timings = new Dictionary<string, long>();
        object Timed(string name, Func<object> f)
        {
            var t = Stopwatch.StartNew();
            var r = Guard(f);
            timings[name] = t.ElapsedMilliseconds;
            return r;
        }
        var snapshot = new Dictionary<string, object?>
        {
            ["capturedAt"] = DateTimeOffset.Now,
            ["fgPidAtMark"] = fgPid,
            ["processes"] = Timed("processModules", CaptureProcessModules),
            ["filterDrivers"] = Timed("filterDrivers", () => CaptureFilterDrivers(facts)),
            ["sensors"] = _sensorSource.Latest ?? new { status = "unavailable", reason = "센서 샘플 없음" },
            ["recentInstalls30d"] = Timed("recentInstalls", () => CaptureRecentInstalls(facts)),
            ["securityProducts"] = Timed("securityProducts", () => CaptureSecurityProducts(facts)),
            ["appCrashLogs"] = Timed("appCrashLogs", CaptureAppCrashLogs),
            ["wmiClients24h"] = Timed("wmiClients", CaptureWmiClients),
        };
        if (_hardwareFacts) snapshot["hardware"] = Timed("hardware", () => CaptureHardware(facts));
        snapshot["captureDurationMs"] = sw.ElapsedMilliseconds;
        snapshot["captureTimingsMs"] = timings;
        return new SnapshotResult(snapshot, facts, fgPid);
    }

    /// <summary>
    /// 앱 자체 크래시 로그의 "위치·크기·시각"만 기록한다 (docs/slowdown-mechanisms.md S6). 내용은 읽지 않는다 —
    /// Blender 애드온·Maya 스크립트처럼 DLL 이 아닌 플러그인은 모듈 목록에 안 뜨므로, 사용자가 UI 안내를 따라 직접 열어 볼 수 있게 경로를 남긴다.
    /// 10/29 확인: Unity Crashes 폴더의 crash.dmp 와 Application 1000 이 1:1 대응. 최근 30일, 폴더당 최대 10건.
    /// </summary>
    private static object CaptureAppCrashLogs()
    {
        var cutoff = DateTime.Now.AddDays(-30);
        string temp = Path.GetTempPath();
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var sources = new (string Name, string Dir, string Pattern, bool Recurse)[]
        {
            ("blender", temp, "*.crash.txt", false),                                              // Blender 매뉴얼: 임시 폴더의 <blend>.crash.txt
            ("unity", Path.Combine(temp, "Unity", "Editor", "Crashes"), "*", false),              // Unity 매뉴얼: %TMP%\Unity\Editor\Crashes
            ("wer-archive", Path.Combine(local, "Microsoft", "Windows", "WER", "ReportArchive"), "*", false),
            ("wer-queue", Path.Combine(local, "Microsoft", "Windows", "WER", "ReportQueue"), "*", false),
            ("maya", temp, "*.dmp", false),                                                       // Maya 크래시 리포트(.dmp)는 %TEMP% 에 생성(커뮤니티 확인)
        };

        var result = new List<object>();
        foreach (var (name, dir, pattern, _) in sources)
        {
            try
            {
                if (!Directory.Exists(dir)) { result.Add(new { app = name, status = "absent", dir }); continue; }
                var entries = new DirectoryInfo(dir).EnumerateFileSystemInfos(pattern)
                    .Where(e => e.LastWriteTime >= cutoff)
                    .OrderByDescending(e => e.LastWriteTime)
                    .Take(10)
                    .Select(e => new
                    {
                        path = e.FullName,
                        modified = new DateTimeOffset(e.LastWriteTime),
                        sizeBytes = e is FileInfo f ? f.Length : (long?)null,
                        isDir = e is DirectoryInfo,
                    }).ToList();
                result.Add(new { app = name, dir, recent30d = entries.Count, entries });
            }
            catch (Exception ex) { result.Add(new { app = name, status = "unavailable", reason = $"{ex.GetType().Name}: {ex.Message}" }); }
        }
        return result;
    }


    /// <summary>
    /// 최근 24시간 WMI 조회 오류(WMI-Activity/Operational 5858)를 보낸 클라이언트 프로세스 상위 5 — 느려짐 E 메커니즘(배경 상주물의 WMI 과다 조회).
    /// 10/29 발견: wmiprvse 가 상시 2.5% CPU 인데 수집기와 무관(A/B), 5858 724건 중 579건이 SKBSpeedMeter. 사용자 계정 필드는 기록하지 않는다. 읽기 전용.
    /// </summary>
    private static object CaptureWmiClients()
    {
        const long dayMs = 24L * 3600 * 1000;
        var q = new System.Diagnostics.Eventing.Reader.EventLogQuery("Microsoft-Windows-WMI-Activity/Operational",
            System.Diagnostics.Eventing.Reader.PathType.LogName, $"*[System[EventID=5858 and TimeCreated[timediff(@SystemTime) <= {dayMs}]]]");
        var counts = new Dictionary<int, (int Count, string? Operation)>();
        int total = 0;
        using (var reader = new System.Diagnostics.Eventing.Reader.EventLogReader(q))
        {
            for (var rec = reader.ReadEvent(); rec != null && total < 20000; rec = reader.ReadEvent())
            {
                using (rec)
                {
                    total++;
                    var xml = rec.ToXml();
                    // 5858 은 EventData 가 아니라 UserData/Operation_ClientFailure 아래 요소로 온다(10/29 XML 확인)
                    var m = System.Text.RegularExpressions.Regex.Match(xml, "<ClientProcessId>(\\d+)</ClientProcessId>");
                    if (!m.Success || !int.TryParse(m.Groups[1].Value, out int pid)) continue;
                    var op = System.Text.RegularExpressions.Regex.Match(xml, "<Operation>([^<]{0,160})");
                    counts[pid] = counts.TryGetValue(pid, out var c) ? (c.Count + 1, c.Operation) : (1, op.Success ? op.Groups[1].Value : null);
                }
            }
        }
        var top = counts.OrderByDescending(kv => kv.Value.Count).Take(5).Select(kv =>
        {
            string? name = null;
            try { using var p = Process.GetProcessById(kv.Key); name = p.ProcessName; } catch { /* 이미 종료 */ }
            return new { pid = kv.Key, name, errors = kv.Value.Count, sampleOperation = kv.Value.Operation };
        }).ToList();
        return new { errors5858 = total, topClients = top };
    }

    /// <summary>SecurityCenter2에 등록된 실시간 보안 제품 (스파이크에서 비관리자 검증됨).</summary>
    private static object CaptureSecurityProducts(EngineFacts facts)
    {
        using var searcher = new ManagementObjectSearcher(@"root\SecurityCenter2", "SELECT displayName FROM AntiVirusProduct");
        foreach (ManagementObject mo in searcher.Get())
        {
            using (mo)
            {
                if (mo["displayName"] is string name && !string.IsNullOrWhiteSpace(name) && !facts.SecurityProducts.Contains(name))
                    facts.SecurityProducts.Add(name);
            }
        }
        return new { antivirus = facts.SecurityProducts };
    }

    private static object Guard(Func<object> capture)
    {
        try { return capture(); }
        catch (Exception ex) { return new { status = "unavailable", reason = $"{ex.GetType().Name}: {ex.Message}" }; }
    }

    private static object CaptureProcessModules()
    {
        int total = 0, accessDenied = 0;
        var withNonSystem = new List<object>();
        foreach (var p in Process.GetProcesses())
        {
            total++;
            try
            {
                // Toolhelp32 (스파이크 J: .NET Process.Modules 대비 18배 빠름, 같은 모듈 집합) — 마킹 순간 CPU 급증의 97% 가 여기였다
                var all = ModuleEnumerator.ModulePaths(p.Id);
                if (all == null) { accessDenied++; continue; }
                var nonSystem = all.Where(file => !SystemRoots.Any(r => file.StartsWith(r, StringComparison.OrdinalIgnoreCase))).ToList();
                if (nonSystem.Count > 0)
                    withNonSystem.Add(new { pid = p.Id, name = p.ProcessName, count = nonSystem.Count, modules = nonSystem.Take(40).ToList() });
            }
            catch { accessDenied++; }
            finally { p.Dispose(); }
        }
        return new { total, accessDenied, method = "toolhelp32", withNonSystemModules = withNonSystem };
    }

    private static object CaptureFilterDrivers(EngineFacts facts)
    {
        var result = new Dictionary<string, object?>();

        // 키보드/마우스 UpperFilters
        var upper = new Dictionary<string, object?>();
        foreach (var (name, guid) in new[]
                 {
                     ("keyboard", "{4D36E96B-E325-11CE-BFC1-08002BE10318}"),
                     ("mouse", "{4D36E96F-E325-11CE-BFC1-08002BE10318}"),
                 })
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Control\Class\{guid}");
                var filters = key?.GetValue("UpperFilters") as string[];
                upper[name] = filters ?? (object?)"(값 없음)";
                if (filters != null)
                    (name == "keyboard" ? facts.KeyboardUpper : facts.MouseUpper).AddRange(filters);
            }
            catch (Exception ex) { upper[name] = $"unavailable: {ex.GetType().Name}"; }
        }
        result["upperFilters"] = upper;

        // fltmc 미니필터 — 비관리자는 보통 거부되고, 그 사실을 기록한다
        try
        {
            // CreateNoWindow: 참여자판(창 프로그램)은 콘솔이 없어서, 이 값이 없으면 기록할 때마다 fltmc 의 콘솔 창이 잠깐 떴다 사라진다.
            // 그 창이 전경을 가져가면 전체 화면 게임이 바탕화면으로 내려간다(11/20 참여자 제보). 콘솔판은 자기 콘솔을 물려줘서 드러나지 않았다.
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "fltmc.exe"), "filters")
            { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi)!;
            // 바이트로 받아 직접 읽는다: 한글 Windows 의 fltmc 는 CP949 로 쓰는데 이 프로세스의 콘솔 출력은 UTF-8 이라,
            // 글로 받으면 제목 줄이 깨져 필터 하나로 기록됐다(12/3, FltmcOutput.cs 머리말). 오류 글은 작아서 파이프가 막히지 않는다.
            using var outBytes = new MemoryStream();
            var errTask = Task.Run(() => { using var e = new MemoryStream(); p.StandardError.BaseStream.CopyTo(e); return e.ToArray(); });
            p.StandardOutput.BaseStream.CopyTo(outBytes);
            p.WaitForExit(5000);
            string stdout = FltmcOutput.Decode(outBytes.ToArray());
            string stderr = FltmcOutput.Decode(errTask.Wait(2000) ? errTask.Result : Array.Empty<byte>());
            if (p.ExitCode == 0)
            {
                // 제목은 모양으로 건너뛴다: 구분선(---) 다음 줄부터가 필터다
                var filters = FltmcOutput.ParseFilterNames(stdout);
                facts.Minifilters.AddRange(filters);
                result["minifilters"] = new { status = "ok", filters };
            }
            else
            {
                result["minifilters"] = new { status = "unavailable", exitCode = p.ExitCode, reason = (stdout + stderr).Trim().Replace("\r\n", " ") };
            }
        }
        catch (Exception ex) { result["minifilters"] = new { status = "unavailable", reason = $"{ex.GetType().Name}: {ex.Message}" }; }

        // 커널 드라이버 (Win32_SystemDriver)
        using var searcher = new ManagementObjectSearcher("SELECT Name, State, StartMode, PathName FROM Win32_SystemDriver");
        var drivers = searcher.Get().Cast<ManagementObject>()
            .Select(d => new
            {
                Name = d["Name"] as string ?? "",
                State = d["State"] as string ?? "",
                PathName = (d["PathName"] as string ?? "").ToLowerInvariant(),
            }).ToList();
        var running = drivers.Where(d => d.State == "Running").ToList();
        var nonStandard = running
            .Where(d => d.PathName.Length > 0
                        && !d.PathName.Contains(@"\system32\drivers\")
                        && !d.PathName.Contains(@"\system32\driverstore\"))
            .Select(d => new { name = d.Name, path = d.PathName }).Take(50).ToList();
        foreach (var d in nonStandard)
            facts.NonStandardDrivers.Add((d.name, d.path));
        result["kernelDrivers"] = new { total = drivers.Count, running = running.Count, nonStandardPathRunning = nonStandard };
        return result;
    }

    /// <summary>
    /// 표시 순간의 하드웨어 사실(HardwareFacts) — 원본 snapshot.json 에는 장치 인스턴스 id 까지 적는다(사람이 장치를 찾을 때 쓴다).
    /// 엔진 스냅샷에는 이름만 간다(EngineSnapshotBuilder — 인스턴스 id 에 USB 일련번호가 들어갈 수 있다).
    /// </summary>
    private static object CaptureHardware(EngineFacts facts)
    {
        var status = new Dictionary<string, object>();
        var hw = HardwareFacts.Collect(DateTimeOffset.Now, status);
        facts.Hardware = hw;
        return new
        {
            status,
            driverChanges30d = hw.DriverChanges.Select(c => new
            {
                at = c.Time, device = c.Device, instanceId = c.InstanceId, inf = c.Inf, version = c.Version, previousVersion = c.PreviousVersion,
                provider = c.Provider, deviceUpdated = c.DeviceUpdated,
            }).ToList(),
            disks = hw.Disks,
            pcie = hw.Pcie,
            memory = hw.Memory,
        };
    }

    private static object CaptureRecentInstalls(EngineFacts facts)
    {
        var cutoff = DateTime.Today.AddDays(-30);
        var entries = new List<(string Name, DateTime Date, string? Version, string Hive)>();
        int noDate = 0;

        void ScanKey(RegistryKey? root, string hive)
        {
            if (root == null) return;
            using (root)
            {
                foreach (var sub in root.GetSubKeyNames())
                {
                    using var k = root.OpenSubKey(sub);
                    if (k?.GetValue("DisplayName") is not string name || string.IsNullOrWhiteSpace(name)) continue;
                    var raw = k.GetValue("InstallDate") as string;
                    if (string.IsNullOrEmpty(raw) ||
                        !DateTime.TryParseExact(raw, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                    { noDate++; continue; }
                    if (date >= cutoff)
                        entries.Add((name, date, k.GetValue("DisplayVersion") as string, hive));
                }
            }
        }

        ScanKey(RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)
            .OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"), "HKLM64");
        ScanKey(RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32)
            .OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"), "HKLM32");
        ScanKey(Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"), "HKCU");

        foreach (var e in entries.OrderByDescending(x => x.Date))
            facts.RecentInstalls.Add((e.Name, e.Date.ToString("yyyy-MM-dd"), e.Version));

        return new
        {
            entries = entries.OrderByDescending(e => e.Date)
                .Select(e => new { name = e.Name, date = e.Date.ToString("yyyy-MM-dd"), version = e.Version, hive = e.Hive }).ToList(),
            entriesWithoutInstallDate = noDate,
        };
    }
}
