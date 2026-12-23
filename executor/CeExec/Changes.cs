using System.Security.Cryptography;
using System.Text.Json;

namespace CeExec;

// 수준 2(설정 변경) · 수준 3(시스템 변경) — 2026-12-05 (정태웅: "조치는 3단계까지 가능하게, Lv4는 안내만").
// 규칙은 docs/evaluation-design-v3.md 6.1절(11/12 결정) 그대로다:
//   · 수준 3은 건마다 사용자의 명시적 승인이 있어야 실행된다 — 승인 기록이 없거나 다른 조치 · 다른 진단의 것이면 실행기가 거부한다(코드로).
//   · 실행 전 위험 판정은 실행기가 한다(AI 가 아니다): 부팅 시작 드라이버 · 저장장치 · Windows 에 포함된 드라이버 · 화면을 그리는 유일한 디스플레이
//     드라이버 · 기관이 관리하는 보안 프로그램 · 판정에 필요한 정보를 읽지 못한 경우는 실행하지 않고(Lv4 안내) 이유를 돌려준다. "모르면 실행하지 않는다".
//   · 원복 지점을 만들지 못하면 실행하지 않는다. 실행 뒤 확인하고, 나빠졌으면 스스로 원복한다. 모든 일을 로그에 남긴다.
// 시험에서는 IChangeOps 를 가짜로 바꿔 끼운다 — PC 를 바꾸는 일은 WindowsChangeOps 에만 있다.

public sealed record ServiceInfo(string Name, string? DisplayName, int StartType, bool Running, string? ImagePath, bool IsKernelDriver);

public sealed record DeviceInfo(
    string InstanceId, string Name, IReadOnlyList<string> HardwareIds, string? Service, string? ClassName,
    string? DriverInf, string? DriverVersion, string? DriverProvider, string? DriverDate, int ProblemCode, int? ServiceStart);

public sealed record ProgramInfo(
    string Key, string DisplayName, string? Publisher, string? Version, string? UninstallString, string? QuietUninstallString,
    string? MsiProductCode, bool SystemComponent, string? LocalPackage, string? InstallSource);

/// <summary>원복 지점 하나 — 무엇을 바꾸기 전에 어떤 상태였는지. restore-change.json 에 실행 전에 적는다.</summary>
public sealed class ChangeRestore
{
    public string Kind { get; set; } = "";              // service_stop | service_start_type | firewall_rule | defender_exclusion | driver | program
    public string Target { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public string? Service { get; set; }
    public int? StartType { get; set; }
    public bool? WasRunning { get; set; }
    public string? RuleName { get; set; }
    public string? Process { get; set; }
    public string? DeviceInstance { get; set; }
    public string? HardwareId { get; set; }
    public string? DriverInf { get; set; }
    public string? DriverVersion { get; set; }
    public string? ExportedInf { get; set; }            // 바꾸기 전의 드라이버 꾸러미를 내보낸 사본
    public string? ProgramName { get; set; }
    public string? MsiProductCode { get; set; }
    public string? MsiBackup { get; set; }               // 지우기 전에 떠 둔 MSI 사본
    public long? SystemRestoreSequence { get; set; }     // Windows 시스템 복원 지점(되돌리려면 재부팅)

    /// <summary>
    /// ce-exec restore 가 이 원복 지점을 써도 되는가 — 안 되면 까닭, 되면 null (2026-12-09 점검 docs/review-2026-12-09.md 4.4).
    /// restore 는 수준 · 승인을 다시 묻지 않는다(도중에 꺼진 PC 를 되돌리는 길이라 막으면 안 된다). 대신 되붙이는 드라이버 꾸러미 · MSI 는
    /// 실행기가 실행 전에 그 기록 폴더 안에 떠 둔 사본이어야 한다 — 손으로 만든 원복 파일로 승인 없이 아무 드라이버나 설치하는 길을 막는다.
    /// </summary>
    public static string? RestoreProblem(ChangeRestore cp, string outDir)
    {
        string root = Path.GetFullPath(outDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        bool Inside(string? p) => p is not null && Path.GetFullPath(p).StartsWith(root, StringComparison.OrdinalIgnoreCase);
        switch (cp.Kind)
        {
            case "service_stop" or "service_start_type" or "firewall_rule" or "defender_exclusion":
                return null;
            case "driver":
                return Inside(cp.ExportedInf) ? null : "원복 지점의 드라이버 꾸러미가 이 기록 폴더 안의 사본이 아닙니다 — 실행기가 만든 원복 지점이 아니라 되돌리지 않습니다.";
            case "program":
                return cp.MsiBackup is null || Inside(cp.MsiBackup) ? null : "원복 지점의 설치 꾸러미가 이 기록 폴더 안의 사본이 아닙니다 — 실행기가 만든 원복 지점이 아니라 되돌리지 않습니다.";
            default:
                return "모르는 원복 지점입니다: " + cp.Kind;
        }
    }
}

/// <summary>
/// 수준 3 조치에 대한 사용자의 승인. 화면이 사용자가 확인 창에서 동의한 직후에 만든다. 실행기는 조치 · 점검 id · 진단 파일의 해시가
/// 모두 같고 30분 안의 것일 때만 받는다 — 다른 조치나 다른 진단으로 옮겨 쓸 수 없다.
/// </summary>
public sealed record Approval(string Automation, string? CheckId, string DiagnosisSha256, DateTimeOffset ApprovedAt, string ApprovedBy, string Statement)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);

    /// <summary>이 승인으로 이 조치를 실행할 수 없는 까닭. 실행할 수 있으면 null.</summary>
    public static string? Problem(Approval? a, ActionRequest req, string? diagnosisSha256, DateTimeOffset now)
    {
        if (a is null) return "Lv3 조치는 건마다 사용자의 명시적 승인이 있어야 합니다 — 화면의 승인 창에서 동의해야 실행됩니다.";
        if (!string.Equals(a.ApprovedBy, "user", StringComparison.Ordinal)) return "사용자가 한 승인이 아닙니다.";
        if (!string.Equals(a.Automation, req.Automation, StringComparison.Ordinal)) return "승인한 조치와 실행하려는 조치가 다릅니다.";
        if (!string.Equals(a.CheckId ?? "", req.CheckId ?? "", StringComparison.Ordinal)) return "승인한 점검 단계와 실행하려는 단계가 다릅니다.";
        if (string.IsNullOrEmpty(diagnosisSha256) || !string.Equals(a.DiagnosisSha256, diagnosisSha256, StringComparison.OrdinalIgnoreCase))
            return "다른 진단에 대한 승인입니다 — 이 진단으로 다시 승인해야 합니다.";
        if (a.ApprovedAt > now.AddMinutes(2) || now - a.ApprovedAt > Lifetime) return "승인한 지 30분이 지났습니다 — 다시 승인해야 합니다.";
        return null;
    }

    public static string Sha256OfFile(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
}

public sealed class ExecOptions
{
    public bool PlanOnly { get; init; }
    public Approval? Approval { get; init; }
    public string? DiagnosisSha256 { get; init; }
    /// <summary>드라이버 꾸러미 사본 · MSI 사본을 둘 곳(실행 기록 폴더).</summary>
    public string? OutDir { get; init; }
    /// <summary>재현 확인: 실행 뒤 이 프로그램을 돌려 0 으로 끝나면 괜찮은 것, 아니면 나빠진 것.</summary>
    public string? VerifyCommand { get; init; }
    public string? VerifyArgs { get; init; }
    /// <summary>실행 뒤 새 오류(대상 프로그램의 강제 종료 · 응답 없음, 화면 드라이버 복구, 하드웨어 오류)를 지켜보는 시간.</summary>
    public int WatchSeconds { get; init; } = 20;
    /// <summary>프로그램 끝내기(Lv1): 정상 종료를 요청한 뒤 기다리는 시간 (2026-12-06).</summary>
    public int CloseWaitMs { get; init; } = 8000;
    /// <summary>프로그램 끝내기(Lv1): 정상 종료를 건너뛰고 바로 강제로 끝낸다 — 사용자가 needs_force 를 보고 다시 골랐을 때만(--force-kill).</summary>
    public bool ForceKill { get; init; }
    /// <summary>
    /// 프로그램 끝내기(Lv1): 부른 쪽이 건 한계(--only-roots pid,pid). 실행기가 고른 대상(프로그램의 뿌리)이 이 목록 밖에 하나라도 있으면
    /// 실행하지 않는다(refused). 좁히기만 한다 — 목록에 있다고 대상이 되지는 않는다. 반복 시연이 "시연이 켠 창만"을 코드로 지키려고 쓴다 (2026-12-06).
    /// </summary>
    public IReadOnlyCollection<int>? OnlyRoots { get; init; }
}

/// <summary>시스템을 바꾸는 일 전부. 여기 없는 일은 실행기가 할 수 없다.</summary>
public interface IChangeOps
{
    bool IsElevated { get; }
    bool IsOrgManaged { get; }
    ServiceInfo? GetService(string nameOrDisplay);
    bool IsClassFilter(string service);
    bool StopService(string name, out string? error);
    bool StartService(string name, out string? error);
    bool SetStartType(string name, int startType, out string? error);
    bool FirewallRuleExists(string rule);
    bool AddFirewallAllow(string rule, string program, out string? error);
    bool DeleteFirewallRule(string rule, out string? error);
    bool? DefenderHasExclusion(string process);
    bool DefenderAddExclusion(string process, out string? error);
    bool DefenderRemoveExclusion(string process, out string? error);
    IReadOnlyList<DeviceInfo> Devices();
    bool ExportDriver(string oemInf, string toDir, out string? exportedInf, out string? error);
    bool InstallDriver(string hardwareId, string infPath, out bool reboot, out string? error);
    bool RollbackDriver(string instanceId, out bool reboot, out string? error);
    IReadOnlyList<ProgramInfo> Programs();
    bool BackupMsi(ProgramInfo p, string toDir, out string? path, out string? error);
    bool InstallMsi(string msiPath, int timeoutSec, out string? error);
    bool CreateSystemRestorePoint(string description, out long? sequence, out string? error);
    bool RunUninstall(ProgramInfo p, int timeoutSec, out string? error);
    /// <summary>since 뒤에 생긴 오류 기록. process 가 있으면 그 프로그램의 강제 종료(1000) · 응답 없음(1002)도 센다.</summary>
    IReadOnlyList<string> NewErrors(DateTimeOffset since, string? process);
    bool FileExists(string path);
    /// <summary>프로그램을 돌려 종료 코드를 돌려준다. 시간 안에 끝나지 않으면 null.</summary>
    int? RunCheck(string exe, string? args, int timeoutSec, out string? error);
}

/// <summary>
/// 수준 2 · 3 조치를 실행한다. Executor.Run 이 수준 · 허용 목록 · 승인 · 약한 진단 · 관리자 권한을 확인한 뒤에 부른다.
/// 순서는 늘 같다: 대상 찾기 → 위험 판정(Lv4 면 거부) → 원복 지점(못 만들면 거부) → 실행 → 결과 확인(안 바뀌었으면 실패) → 효과 확인(나빠졌으면 원복).
/// </summary>
public sealed class ChangeRunner
{
    /// <summary>멈추거나 시작 유형을 바꾸면 Windows · 보안이 망가지는 서비스. 이름이 Windows 폴더 안의 실행 파일인 서비스도 막는다(아래 IsWindowsService).</summary>
    public static readonly IReadOnlySet<string> ProtectedServices = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "WinDefend", "WdNisSvc", "Sense", "SecurityHealthService", "wscsvc", "mpssvc", "BFE", "EventLog", "RpcSs", "RpcEptMapper", "DcomLaunch",
        "LSM", "Schedule", "Winmgmt", "CryptSvc", "Dhcp", "Dnscache", "nsi", "Power", "PlugPlay", "ProfSvc", "SamSs", "Themes", "UserManager",
        "AudioSrv", "AudioEndpointBuilder", "TrustedInstaller", "msiserver", "wuauserv", "BITS", "VaultSvc", "KeyIso", "gpsvc", "LanmanWorkstation",
    };

    /// <summary>되돌리기 · 교체를 하지 않는 장치 종류 — 저장장치 · 볼륨 · 파일 시스템 계열(잘못되면 부팅이 안 된다), 프로세서 · 컴퓨터.</summary>
    public static readonly IReadOnlySet<string> ProtectedDeviceClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "DiskDrive", "SCSIAdapter", "HDC", "Volume", "VolumeSnapshot", "FDC", "FloppyDisk", "Processor", "Computer", "SecurityDevices", "Firmware",
    };

    /// <summary>국내 금융 · 공공 보안 모듈과 백신의 제조사 이름(일부) — 기관이 관리하는 PC 에서는 지우지 않는다(Lv4).</summary>
    public static readonly string[] SecurityPublishers =
    {
        "AhnLab", "안랩", "INCA", "잉카", "nProtect", "RaonSecure", "라온", "Interezen", "인터리젠", "Wizvera", "위즈베라", "MarkAny", "마크애니",
        "SoftCamp", "소프트캠프", "Dreamsecurity", "드림시큐리티", "CrossCert", "한국전자인증", "KICA", "Kings", "킹스", "Yessign", "금융결제원",
        "ESTsoft", "이스트", "Hauri", "하우리", "Symantec", "McAfee", "Trend Micro", "Kaspersky", "ESET", "Sophos", "CrowdStrike", "SentinelOne",
    };

    private readonly IChangeOps _c;
    private readonly ISystemOps _ops;
    private readonly Action<string, object?> _log;
    private readonly Func<ChangeRestore, bool> _saveRestore;
    private readonly ExecOptions _opt;

    public ChangeRunner(IChangeOps changes, ISystemOps ops, Action<string, object?> log, Func<ChangeRestore, bool> saveRestore, ExecOptions opt)
    {
        _c = changes; _ops = ops; _log = log; _saveRestore = saveRestore; _opt = opt;
    }

    public ExecResult Run(string verb, string rest, ActionRequest a, ExecContext ctx, ExecResult r, Func<string, string, ExecResult> end)
    {
        return verb switch
        {
            "stop_service" => StopService(Before(rest), ctx, r, end),
            "service_start_type" => StartType(Before(rest), After(rest), r, end),
            "firewall_allow" => FirewallAllow(Before(rest), ctx, r, end),
            "av_exclude" => AvExclude(Before(rest), After(rest), ctx, r, end),
            "driver_rollback" => Driver(rollback: true, subject: Before(rest), inf: null, ctx, r, end),
            "driver_update" => Driver(rollback: false, subject: Before(rest), inf: After(rest), ctx, r, end),
            "uninstall" => Uninstall(rest.Trim(), ctx, r, end),
            _ => end("not_implemented", $"이 실행기는 '{verb}' 를 실행할 줄 모릅니다 — 절차만 안내합니다."),
        };
    }

    private static string Before(string rest) { int i = rest.IndexOf(':'); return (i < 0 ? rest : rest[..i]).Trim(); }
    private static string After(string rest) { int i = rest.IndexOf(':'); return i < 0 ? "" : rest[(i + 1)..].Trim(); }

    /// <summary>계획만(--plan): 위험 판정까지 하고, 무엇을 바꾸고 어떻게 되돌리는지 말한다. 아무것도 바꾸지 않는다.</summary>
    private ExecResult Planned(ExecResult r, Func<string, string, ExecResult> end, string what, string restore)
    {
        r.Changes.Add(what);
        r.RestoreHint = restore;
        return end(r.RequiredLevel >= 3 && _opt.Approval is null ? "needs_approval" : "would_execute",
            $"실행하면: {what}. 되돌리기: {restore}" + (r.RiskNote is null ? "" : $". 주의: {r.RiskNote}") + (r.RequiredLevel >= 3 ? " (Lv3 — 실행하려면 건마다 승인이 필요합니다)" : ""));
    }

    // ───────────────────────── 서비스 (Lv2) ─────────────────────────

    private string? ServiceRisk(ServiceInfo s)
    {
        if (ProtectedServices.Contains(s.Name)) return $"{s.Name} 은(는) Windows · 보안에 꼭 필요한 서비스입니다";
        if (IsWindowsService(s)) return $"{s.Name} 은(는) Windows 에 포함된 서비스입니다";
        if (s.StartType == 0) return $"{s.Name} 은(는) 부팅할 때 시작되는 드라이버입니다 — 바꾸면 부팅이 안 될 수 있습니다";
        if (_c.IsClassFilter(s.Name)) return $"{s.Name} 은(는) 장치 종류(키보드 · 마우스 · 디스크 등)의 필터로 등록된 드라이버입니다 — 끄면 그 장치가 멈춥니다. 제조사 제거 프로그램을 쓰세요";
        if (s.Name.StartsWith("BlackBox", StringComparison.OrdinalIgnoreCase) || s.Name.StartsWith("PcBlackBox", StringComparison.OrdinalIgnoreCase)) return "수집기 자신입니다";
        return null;
    }

    public static bool IsWindowsService(ServiceInfo s)
    {
        string p = (s.ImagePath ?? "").Trim().Trim('"').Replace('/', '\\');
        if (p.Length == 0) return true;                              // 실행 파일을 모르면 Windows 것으로 본다(모르면 하지 않는다)
        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');
        return p.Contains("svchost.exe", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith(win + "\\", StringComparison.OrdinalIgnoreCase) && !p.Contains("\\DriverStore\\", StringComparison.OrdinalIgnoreCase) && !s.IsKernelDriver
            || p.StartsWith("%SystemRoot%", StringComparison.OrdinalIgnoreCase) && !s.IsKernelDriver
            || s.IsKernelDriver && (p.StartsWith("\\SystemRoot\\System32\\drivers\\", StringComparison.OrdinalIgnoreCase) || p.StartsWith("System32\\drivers\\", StringComparison.OrdinalIgnoreCase)) && IsInboxDriverName(s.Name);
    }

    /// <summary>커널 드라이버는 대부분 System32\drivers 에 있다 — 제3자 것도 그렇다. 그래서 커널 드라이버는 이름이 Windows 기본 목록에 있을 때만 Windows 것으로 본다.</summary>
    private static bool IsInboxDriverName(string name) => name.ToLowerInvariant() is "disk" or "partmgr" or "volmgr" or "volsnap" or "ntfs" or "fltmgr" or "kbdclass"
        or "mouclass" or "i8042prt" or "kbdhid" or "mouhid" or "hidusb" or "usbhub3" or "usbxhci" or "storahci" or "stornvme" or "acpi" or "pci" or "tcpip"
        or "ndis" or "afd" or "netbt" or "basicdisplay" or "wdfilter" or "wdboot" or "wdnisdrv" or "mpsdrv" or "cng" or "ksecdd" or "fvevol" or "iorate";

    private ExecResult StopService(string name, ExecContext ctx, ExecResult r, Func<string, string, ExecResult> end)
    {
        var s = _c.GetService(Executor.StripExe(StripSys(name)));
        if (s is null) return end("target_not_found", $"'{name}' 서비스를 찾지 못했습니다.");
        if (ServiceRisk(s) is { } risk) { r.RiskVerdict = "lv4"; return end("refused", "Lv4 — 실행기가 하지 않습니다: " + risk + "."); }
        r.RiskVerdict = "ok";
        if (!s.Running) return end("nothing_to_fix", $"{s.Name} 은(는) 이미 멈춰 있습니다.");
        if (_opt.PlanOnly) return Planned(r, end, $"서비스 {s.Name} 멈추기(시작 유형은 그대로)", "서비스를 다시 시작합니다");
        var rp = new ChangeRestore { Kind = "service_stop", Target = s.Name, Service = s.Name, WasRunning = true, StartType = s.StartType, CreatedAt = _ops.Now };
        if (!SaveRestore(rp)) return end("refused", "원복 지점을 기록하지 못했습니다 — 실행하지 않습니다.");
        var t0 = _ops.Now;
        if (!_c.StopService(s.Name, out var err)) return Failed(r, end, rp, $"서비스 {s.Name} 를 멈추지 못했습니다: {err}");
        r.Changes.Add($"서비스 {s.Name} 멈춤");
        _log("changed", new { service = s.Name, stopped = true });
        return VerifyAndMaybeRestore(r, end, rp, ctx, t0, device: null);
    }

    private ExecResult StartType(string name, string word, ExecResult r, Func<string, string, ExecResult> end)
    {
        int type = word.ToLowerInvariant() switch { "manual" or "demand" => 3, "disabled" => 4, "auto" or "automatic" => 2, _ => -1 };
        if (type < 0) return end("refused", $"모르는 시작 유형입니다: {word}");
        var s = _c.GetService(Executor.StripExe(StripSys(name)));
        if (s is null) return end("target_not_found", $"'{name}' 서비스를 찾지 못했습니다.");
        if (ServiceRisk(s) is { } risk) { r.RiskVerdict = "lv4"; return end("refused", "Lv4 — 실행기가 하지 않습니다: " + risk + "."); }
        r.RiskVerdict = "ok";
        if (s.StartType == type) return end("nothing_to_fix", $"{s.Name} 의 시작 유형은 이미 {StartName(type)} 입니다.");
        if (_opt.PlanOnly) return Planned(r, end, $"서비스 {s.Name} 의 시작 유형 {StartName(s.StartType)} → {StartName(type)}(다시 시작한 뒤부터 적용)", $"시작 유형을 {StartName(s.StartType)} 으로 돌립니다");
        var rp = new ChangeRestore { Kind = "service_start_type", Target = s.Name, Service = s.Name, StartType = s.StartType, CreatedAt = _ops.Now };
        if (!SaveRestore(rp)) return end("refused", "원복 지점을 기록하지 못했습니다 — 실행하지 않습니다.");
        if (!_c.SetStartType(s.Name, type, out var err)) return Failed(r, end, rp, $"시작 유형을 바꾸지 못했습니다: {err}");
        var now = _c.GetService(s.Name);
        if (now?.StartType != type) return Failed(r, end, rp, "시작 유형이 바뀌지 않았습니다");
        r.Changes.Add($"서비스 {s.Name} 시작 유형 {StartName(s.StartType)} → {StartName(type)}");
        r.RebootNeeded = true;
        r.Verification = "needs_reboot";
        r.EngineResult = "skipped";
        return end("executed", $"{s.Name} 의 시작 유형을 {StartName(type)} 으로 바꿨습니다. 효과는 PC 를 다시 시작한 뒤에 확인할 수 있습니다 — 나빠지면 [되돌리기].");
    }

    private static string StripSys(string s) => s.EndsWith(".sys", StringComparison.OrdinalIgnoreCase) ? s[..^4] : s;
    public static string StartName(int t) => t switch { 0 => "부팅", 1 => "시스템", 2 => "자동", 3 => "수동", 4 => "사용 안 함", _ => t.ToString() };

    // ───────────────────────── 방화벽 · Defender 예외 (Lv2) ─────────────────────────

    private string? ProgramPath(string process, out string why)
    {
        why = "";
        var found = _ops.FindByName(Executor.StripExe(process)).Where(p => !string.IsNullOrEmpty(p.Path)).Select(p => p.Path!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (found.Count == 0) { why = $"{process} 의 실행 파일 위치를 모릅니다 — 그 프로그램을 켠 상태에서 다시 하세요."; return null; }
        if (found.Count > 1) { why = $"{process} 라는 프로그램이 여러 곳에 있습니다 — 하나로 가릴 수 없습니다."; return null; }
        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
        if (found[0].StartsWith(win, StringComparison.OrdinalIgnoreCase)) { why = $"{found[0]} 은(는) Windows 의 프로그램입니다 — 예외로 두지 않습니다."; return null; }
        return found[0];
    }

    private ExecResult FirewallAllow(string process, ExecContext ctx, ExecResult r, Func<string, string, ExecResult> end)
    {
        string? path = ProgramPath(process, out var why);
        if (path is null) { r.RiskVerdict = "unknown"; return end("refused", why); }
        r.RiskVerdict = "ok";
        string rule = "PCA allow " + Path.GetFileNameWithoutExtension(path);
        if (_c.FirewallRuleExists(rule)) return end("nothing_to_fix", $"허용 규칙 '{rule}' 이 이미 있습니다.");
        if (_opt.PlanOnly) return Planned(r, end, $"Windows 방화벽에 '{rule}'({path}) 허용 규칙 추가", "그 규칙을 지웁니다");
        var rp = new ChangeRestore { Kind = "firewall_rule", Target = path, RuleName = rule, CreatedAt = _ops.Now };
        if (!SaveRestore(rp)) return end("refused", "원복 지점을 기록하지 못했습니다 — 실행하지 않습니다.");
        var t0 = _ops.Now;
        if (!_c.AddFirewallAllow(rule, path, out var err) || !_c.FirewallRuleExists(rule)) return Failed(r, end, rp, $"허용 규칙을 넣지 못했습니다: {err}");
        r.Changes.Add($"방화벽 허용 규칙 '{rule}' 추가");
        return VerifyAndMaybeRestore(r, end, rp, ctx, t0, device: null);
    }

    private ExecResult AvExclude(string product, string process, ExecContext ctx, ExecResult r, Func<string, string, ExecResult> end)
    {
        if (!(product.Contains("Defender", StringComparison.OrdinalIgnoreCase) || product.Contains("디펜더")))
            return end("not_implemented", $"{product} 의 예외 등록은 제품마다 방법이 달라 실행기가 하지 않습니다 — 그 제품의 설정에서 직접 등록하세요.");
        string? path = ProgramPath(process, out var why);
        if (path is null) { r.RiskVerdict = "unknown"; return end("refused", why); }
        r.RiskVerdict = "ok";
        bool? has = _c.DefenderHasExclusion(path);
        if (has is null) return end("refused", "Defender 의 예외 목록을 읽지 못했습니다 — 실행하지 않습니다.");
        if (has == true) return end("nothing_to_fix", $"{path} 은(는) 이미 Defender 예외에 있습니다.");
        if (_opt.PlanOnly) return Planned(r, end, $"Microsoft Defender 예외(프로세스)에 {path} 등록", "그 예외를 지웁니다");
        var rp = new ChangeRestore { Kind = "defender_exclusion", Target = path, Process = path, CreatedAt = _ops.Now };
        if (!SaveRestore(rp)) return end("refused", "원복 지점을 기록하지 못했습니다 — 실행하지 않습니다.");
        var t0 = _ops.Now;
        if (!_c.DefenderAddExclusion(path, out var err) || _c.DefenderHasExclusion(path) != true) return Failed(r, end, rp, $"예외를 넣지 못했습니다: {err}");
        r.Changes.Add($"Defender 예외에 {path} 추가");
        return VerifyAndMaybeRestore(r, end, rp, ctx, t0, device: null);
    }

    // ───────────────────────── 드라이버 (Lv3) ─────────────────────────

    /// <summary>대상 장치: 이름 · 인스턴스 id · 하드웨어 id · 서비스 · INF(oemN.inf) 가운데 하나가 정확히 같은 장치. 같은 하드웨어 id 의 장치가 여럿이면 그 묶음.</summary>
    public static List<DeviceInfo> Resolve(IReadOnlyList<DeviceInfo> all, string subject)
    {
        string s = subject.Trim();
        var hit = all.Where(d => Eq(d.Name, s) || Eq(d.InstanceId, s) || Eq(d.Service, StripSys(s)) || Eq(d.DriverInf, s) || d.HardwareIds.Any(h => Eq(h, s))).ToList();
        return hit;
        static bool Eq(string? a, string b) => a is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>6.1절의 판정. 실행하면 안 되는 까닭(Lv4 안내), 해도 되면 null.</summary>
    public static string? DriverRisk(DeviceInfo d, IReadOnlyList<DeviceInfo> all)
    {
        if (string.IsNullOrEmpty(d.ClassName) || string.IsNullOrEmpty(d.DriverInf) || string.IsNullOrEmpty(d.DriverVersion))
            return "장치의 종류나 드라이버 정보를 읽지 못했습니다 — 모르면 바꾸지 않습니다";
        if (ProtectedDeviceClasses.Contains(d.ClassName)) return $"저장장치 · 볼륨 · 프로세서 계열({d.ClassName})의 드라이버입니다 — 잘못되면 부팅이 안 될 수 있어 바꾸지 않습니다";
        if (!d.DriverInf.StartsWith("oem", StringComparison.OrdinalIgnoreCase)) return $"Windows 에 포함된 드라이버({d.DriverInf})입니다 — Windows 업데이트로 고칩니다";
        if (d.ServiceStart == 0) return $"부팅할 때 시작되는 드라이버({d.Service})입니다 — 바꾸면 부팅이 안 될 수 있습니다";
        return null;
    }

    /// <summary>
    /// 실행은 하되 승인 창에 크게 알릴 것. 12/5 저녁 정태웅("업그레이드, 되돌리기를 시연에 쓸 것임. 안내하고 유저가 수락하면 조치 진행"):
    /// 화면을 그리는 유일한 그래픽 드라이버는 6.1절의 Lv4(안내만)에서 "안내 + 승인하면 실행"으로 바꿨다. 실행기의 다른 규칙(원복 꾸러미를 먼저 내보냄 ·
    /// 실행 뒤 장치 오류 · 화면 드라이버 복구(4101)를 지켜봄 · 나빠지면 스스로 되돌림)은 그대로 지난다.
    /// </summary>
    public static string? DriverCaution(DeviceInfo d, IReadOnlyList<DeviceInfo> all)
    {
        if (string.Equals(d.ClassName, "Display", StringComparison.OrdinalIgnoreCase)
            && all.Count(x => string.Equals(x.ClassName, "Display", StringComparison.OrdinalIgnoreCase) && x.ProblemCode == 0) <= 1)
            return "지금 화면을 그리는 유일한 그래픽 드라이버입니다 — 바꾸는 동안 화면이 몇 초 꺼졌다 켜지고, 해상도가 잠깐 바뀔 수 있습니다. 실행 중에는 다른 작업을 하지 마세요. 화면이 돌아오지 않으면 실행기가 이전 드라이버를 다시 붙입니다";
        if (string.Equals(d.ClassName, "Display", StringComparison.OrdinalIgnoreCase))
            return "그래픽 드라이버입니다 — 바꾸는 동안 그 그래픽 장치에 연결된 화면이 잠깐 깜빡일 수 있습니다";
        if (string.Equals(d.ClassName, "Net", StringComparison.OrdinalIgnoreCase))
            return "네트워크 어댑터입니다 — 바꾸는 동안 인터넷이 잠깐 끊깁니다";
        return null;
    }

    private ExecResult Driver(bool rollback, string subject, string? inf, ExecContext ctx, ExecResult r, Func<string, string, ExecResult> end)
    {
        var all = _c.Devices();
        var hit = Resolve(all, subject);
        if (hit.Count == 0) return end("target_not_found", $"'{subject}' 장치를 찾지 못했습니다.");
        if (hit.Select(d => (d.HardwareIds.FirstOrDefault() ?? "") + "|" + d.DriverInf).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
        { r.RiskVerdict = "unknown"; return end("refused", $"'{subject}' 에 해당하는 장치가 여럿이고 드라이버가 서로 다릅니다 — 하나로 가릴 수 없습니다."); }
        var dev = hit[0];
        r.Target = $"{dev.Name} ({dev.InstanceId})";
        if (DriverRisk(dev, all) is { } risk) { r.RiskVerdict = "lv4"; return end("refused", "Lv4 — 실행기가 하지 않습니다: " + risk + "."); }
        if (!rollback)
        {
            if (string.IsNullOrEmpty(inf) || !inf.EndsWith(".inf", StringComparison.OrdinalIgnoreCase) || !_c.FileExists(inf))
                return end("refused", "새 드라이버 꾸러미(.inf)를 찾지 못했습니다 — 제조사에서 받은 꾸러미의 .inf 를 고르세요.");
        }
        r.RiskNote = DriverCaution(dev, all);
        r.RiskVerdict = r.RiskNote is null ? "ok" : "caution";
        string what = rollback ? $"{dev.Name} 의 드라이버 {dev.DriverVersion} 를 이전 버전으로 되돌리기(장치 관리자의 '드라이버 롤백')"
                               : $"{dev.Name} 의 드라이버 {dev.DriverVersion} 를 {Path.GetFileName(inf)} 로 바꾸기";
        if (_opt.PlanOnly) return Planned(r, end, what, $"지금 드라이버({dev.DriverInf} {dev.DriverVersion})를 실행 전에 내보내 두고, 나빠지면 그것을 다시 붙입니다");
        if (string.IsNullOrEmpty(_opt.OutDir)) return end("refused", "원복 지점을 둘 폴더가 없습니다 — 실행하지 않습니다.");

        // 원복 지점: 지금 드라이버 꾸러미를 기록 폴더로 내보낸다(드라이버 저장소에도 남지만, 지워져도 되붙일 수 있게)
        string backup = Path.Combine(_opt.OutDir, "driver-backup");
        if (!_c.ExportDriver(dev.DriverInf!, backup, out var exported, out var exErr) || exported is null)
            return end("refused", $"원복 지점(지금 드라이버 꾸러미의 사본)을 만들지 못했습니다 — 실행하지 않습니다. {exErr}".Trim());
        var rp = new ChangeRestore
        {
            Kind = "driver", Target = dev.Name, DeviceInstance = dev.InstanceId, HardwareId = dev.HardwareIds.FirstOrDefault(),
            DriverInf = dev.DriverInf, DriverVersion = dev.DriverVersion, ExportedInf = exported, CreatedAt = _ops.Now,
        };
        if (!SaveRestore(rp)) return end("refused", "원복 지점을 기록하지 못했습니다 — 실행하지 않습니다.");

        var t0 = _ops.Now;
        bool ok; bool reboot; string? err;
        if (rollback) ok = _c.RollbackDriver(dev.InstanceId, out reboot, out err);
        else ok = _c.InstallDriver(rp.HardwareId ?? "", inf!, out reboot, out err);
        var after = Resolve(_c.Devices(), dev.InstanceId).FirstOrDefault();
        _log("changed", new { device = dev.InstanceId, before = dev.DriverVersion, after = after?.DriverVersion, after_inf = after?.DriverInf, ok, reboot, error = err });
        if (after is null) return Failed(r, end, rp, "바꾼 뒤 장치가 보이지 않습니다");
        if (string.Equals(after.DriverInf, dev.DriverInf, StringComparison.OrdinalIgnoreCase) && string.Equals(after.DriverVersion, dev.DriverVersion, StringComparison.Ordinal))
        {
            r.Verification = "not_verified";
            return end(ok ? "nothing_to_fix" : "failed", rollback
                ? $"되돌릴 이전 드라이버가 없습니다(Windows 에 이전 버전 기록이 없음){(err is null ? "" : " — " + err)}. 제조사 사이트의 이전 버전 꾸러미로 [드라이버 바꾸기]를 하세요."
                : $"드라이버가 바뀌지 않았습니다{(err is null ? "" : " — " + err)}. 꾸러미가 이 장치에 맞는지 확인하세요.");
        }
        r.Changes.Add($"{dev.Name} 드라이버 {dev.DriverVersion} → {after.DriverVersion} ({dev.DriverInf} → {after.DriverInf})");
        if (reboot) r.RebootNeeded = true;
        return VerifyAndMaybeRestore(r, end, rp, ctx, t0, device: after);
    }

    // ───────────────────────── 프로그램 제거 (Lv3) ─────────────────────────

    public string? ProgramRisk(ProgramInfo p)
    {
        if (p.SystemComponent) return "Windows 구성 요소로 등록된 항목입니다";
        if ((p.Publisher ?? "").Contains("Microsoft", StringComparison.OrdinalIgnoreCase)) return "Microsoft 의 구성 요소입니다 — Windows 설정에서 직접 하세요";
        if (p.DisplayName.Contains("PC Crash Analyzer", StringComparison.OrdinalIgnoreCase) || p.DisplayName.Contains("PC 블랙박스") || p.DisplayName.Contains("PcBlackBox", StringComparison.OrdinalIgnoreCase))
            return "이 도구 자신입니다";
        if (_c.IsOrgManaged && SecurityPublishers.Any(v => (p.Publisher ?? "").Contains(v, StringComparison.OrdinalIgnoreCase) || p.DisplayName.Contains(v, StringComparison.OrdinalIgnoreCase)))
            return "기관(회사 · 학교)이 관리하는 PC 의 보안 프로그램입니다 — 관리 부서에 요청하세요";
        if (string.IsNullOrEmpty(p.MsiProductCode) && string.IsNullOrEmpty(p.QuietUninstallString) && string.IsNullOrEmpty(p.UninstallString))
            return "제거 방법이 등록되어 있지 않습니다";
        return null;
    }

    private ExecResult Uninstall(string subject, ExecContext ctx, ExecResult r, Func<string, string, ExecResult> end)
    {
        var hit = _c.Programs().Where(p => string.Equals(p.DisplayName, subject, StringComparison.OrdinalIgnoreCase)).ToList();
        if (hit.Count == 0) return end("target_not_found", $"'{subject}' 이(가) 설치된 프로그램 목록에 없습니다.");
        if (hit.Count > 1) { r.RiskVerdict = "unknown"; return end("refused", $"'{subject}' 이(가) 설치 목록에 {hit.Count}개 있습니다 — 하나로 가릴 수 없습니다."); }
        var p = hit[0];
        r.Target = p.DisplayName + (p.Version is null ? "" : " " + p.Version);
        if (ProgramRisk(p) is { } risk) { r.RiskVerdict = "lv4"; return end("refused", "Lv4 — 실행기가 하지 않습니다: " + risk + "."); }
        r.RiskVerdict = "ok";
        bool msi = !string.IsNullOrEmpty(p.MsiProductCode);
        if (_opt.PlanOnly)
            return Planned(r, end, $"{r.Target} 제거({(msi ? "Windows Installer" : string.IsNullOrEmpty(p.QuietUninstallString) ? "제조사 제거 프로그램 — 창이 뜰 수 있음" : "제조사 제거 프로그램, 조용히")})",
                msi ? "지우기 전에 설치 꾸러미(MSI) 사본을 떠 두고 그것으로 다시 설치합니다. Windows 시스템 복원 지점도 함께 만듭니다"
                    : "Windows 시스템 복원 지점을 만들고, 되돌릴 때는 그 지점으로 복원합니다(재부팅 필요)");
        if (string.IsNullOrEmpty(_opt.OutDir)) return end("refused", "원복 지점을 둘 폴더가 없습니다 — 실행하지 않습니다.");

        // 원복 지점: MSI 면 설치 꾸러미 사본, 그리고 Windows 시스템 복원 지점. 둘 다 못 만들면 실행하지 않는다.
        var rp = new ChangeRestore { Kind = "program", Target = p.DisplayName, ProgramName = p.DisplayName, MsiProductCode = p.MsiProductCode, CreatedAt = _ops.Now };
        if (msi)
        {
            if (_c.BackupMsi(p, Path.Combine(_opt.OutDir, "program-backup"), out var copy, out var bErr)) rp.MsiBackup = copy;
            else _log("msi_backup_failed", new { p.DisplayName, error = bErr });
        }
        if (_c.CreateSystemRestorePoint("PC Crash Analyzer: " + p.DisplayName + " 제거 전", out var seq, out var srErr)) rp.SystemRestoreSequence = seq;
        else _log("system_restore_point_failed", new { error = srErr });
        if (rp.MsiBackup is null && rp.SystemRestoreSequence is null)
            return end("refused", $"원복 지점을 만들지 못했습니다(설치 꾸러미 사본도, 시스템 복원 지점도 — {srErr}) — 실행하지 않습니다. 시스템 보호를 켜면 다시 할 수 있습니다.");
        if (!SaveRestore(rp)) return end("refused", "원복 지점을 기록하지 못했습니다 — 실행하지 않습니다.");

        var t0 = _ops.Now;
        bool ok = _c.RunUninstall(p, 900, out var err);
        bool gone = !_c.Programs().Any(x => string.Equals(x.Key, p.Key, StringComparison.OrdinalIgnoreCase));
        _log("changed", new { program = p.DisplayName, ok, gone, error = err });
        if (!gone) { r.Verification = "not_verified"; return end("failed", $"제거되지 않았습니다{(err is null ? "" : " — " + err)}. 바뀐 것이 없으면 원복할 것도 없습니다."); }
        r.Changes.Add($"{r.Target} 제거");
        return VerifyAndMaybeRestore(r, end, rp, ctx, t0, device: null);
    }

    // ───────────────────────── 확인 · 원복 ─────────────────────────

    private bool SaveRestore(ChangeRestore rp)
    {
        if (!_saveRestore(rp)) return false;
        _log("restore_point", rp);
        return true;
    }

    /// <summary>실행이 도중에 실패했다: 조금이라도 바뀌었을 수 있으니 원복 지점대로 되돌린다.</summary>
    private ExecResult Failed(ExecResult r, Func<string, string, ExecResult> end, ChangeRestore rp, string why)
    {
        r.Verification = "not_verified";
        Restore(rp, r);
        return end("failed", why + (r.Restored ? " — 원래대로 되돌렸습니다." : " — 되돌리는 데도 문제가 있었습니다: " + string.Join("; ", r.RestoreErrors)));
    }

    /// <summary>
    /// 실행 뒤 확인: ① 바꾼 장치가 오류 상태인가 ② 재현 확인 프로그램이 실패하는가 ③ 지켜보는 동안 대상 프로그램이 또 꺼지거나 멈추는가 · 화면 드라이버 복구 · 하드웨어 오류.
    /// 하나라도 있으면 나빠진 것 — 스스로 원복하고, 원복 뒤에 같은 확인을 한 번 더 한다.
    /// </summary>
    private ExecResult VerifyAndMaybeRestore(ExecResult r, Func<string, string, ExecResult> end, ChangeRestore rp, ExecContext ctx, DateTimeOffset since, DeviceInfo? device)
    {
        var worse = Check(ctx, since, device, out bool anyMeans);
        r.VerifyDetails.AddRange(worse);
        r.VerifiedAfterSec = Math.Round((_ops.Now - since).TotalSeconds, 1);
        if (worse.Count == 0)
        {
            r.Verification = anyMeans ? "ok" : "not_verified";
            r.EngineResult = anyMeans ? "solved" : "skipped";
            _log("verified", new { r.Verification, r.VerifiedAfterSec });
            return end("executed", anyMeans
                ? $"실행했고, 확인하는 동안 나빠진 것이 없었습니다({r.VerifiedAfterSec}초). 같은 증상이 다시 나면 [되돌리기]."
                : "실행했습니다. 효과를 확인할 수단(대상 프로그램 · 재현 확인)이 없어 사람이 확인해야 합니다 — 나빠지면 [되돌리기].");
        }
        r.Verification = "worse";
        _log("worse", new { details = worse });
        Restore(rp, r);
        var after = r.Restored ? Check(ctx, _ops.Now, device is null ? null : Resolve(_c.Devices(), device.InstanceId).FirstOrDefault(), out _) : new List<string>();
        r.EngineResult = "not_solved";
        if (r.Restored && after.Count == 0) r.RestoreCheck = "ok";
        else if (r.Restored) { r.RestoreCheck = "still_bad"; r.VerifyDetails.AddRange(after.Select(x => "원복 뒤: " + x)); }
        _log("restore_checked", new { r.RestoreCheck, after });
        return end("executed", $"실행 뒤 나빠졌습니다({string.Join("; ", worse)}) — " + (r.Restored
            ? r.RestoreCheck == "ok" ? "원복했고, 원복 뒤에는 같은 확인을 통과했습니다." : "원복했지만 원복 뒤에도 문제가 남았습니다 — 사람이 확인해야 합니다."
            : "원복하지 못했습니다: " + string.Join("; ", r.RestoreErrors) + (r.RestoreHint is null ? "" : " " + r.RestoreHint)));
    }

    private List<string> Check(ExecContext ctx, DateTimeOffset since, DeviceInfo? device, out bool anyMeans)
    {
        var worse = new List<string>();
        anyMeans = false;
        if (device is not null)
        {
            anyMeans = true;
            var now = Resolve(_c.Devices(), device.InstanceId).FirstOrDefault();
            if (now is null) worse.Add("장치가 사라졌습니다");
            else if (now.ProblemCode != 0) worse.Add($"장치가 오류 상태입니다(코드 {now.ProblemCode})");
        }
        if (!string.IsNullOrEmpty(_opt.VerifyCommand))
        {
            anyMeans = true;
            int? code = _c.RunCheck(_opt.VerifyCommand!, _opt.VerifyArgs, 90, out var err);
            if (code != 0) worse.Add(code is null ? $"재현 확인이 끝나지 않았습니다{(err is null ? "" : " — " + err)}" : $"재현 확인 실패(종료 코드 0x{code.Value:X})");
        }
        string? target = string.IsNullOrWhiteSpace(ctx.TargetProcess) ? null : ctx.TargetProcess;
        if (target is not null || !string.IsNullOrEmpty(_opt.VerifyCommand) || device is not null)
        {
            if (target is not null) anyMeans = true;
            string? watch = target ?? (string.IsNullOrEmpty(_opt.VerifyCommand) ? null : Path.GetFileName(_opt.VerifyCommand));
            for (int i = 0; i <= Math.Max(0, _opt.WatchSeconds) / 2; i++)
            {
                var errs = _c.NewErrors(since, watch);
                if (errs.Count > 0) { worse.AddRange(errs.Take(3)); break; }
                if (i < Math.Max(0, _opt.WatchSeconds) / 2) _ops.Sleep(2000);
            }
        }
        return worse.Distinct().ToList();
    }

    /// <summary>원복 지점대로 되돌린다. ce-exec restore 도 이것을 부른다.</summary>
    public void Restore(ChangeRestore rp, ExecResult r)
    {
        string? err = null;
        bool ok;
        switch (rp.Kind)
        {
            case "service_stop":
                ok = rp.WasRunning != true || _c.StartService(rp.Service!, out err);
                break;
            case "service_start_type":
                ok = rp.StartType is { } t && _c.SetStartType(rp.Service!, t, out err);
                break;
            case "firewall_rule":
                ok = !_c.FirewallRuleExists(rp.RuleName!) || _c.DeleteFirewallRule(rp.RuleName!, out err);
                break;
            case "defender_exclusion":
                ok = _c.DefenderHasExclusion(rp.Process!) == false || _c.DefenderRemoveExclusion(rp.Process!, out err);
                break;
            case "driver":
            {
                var now = rp.DeviceInstance is null ? null : Resolve(_c.Devices(), rp.DeviceInstance).FirstOrDefault();
                if (now is not null && string.Equals(now.DriverInf, rp.DriverInf, StringComparison.OrdinalIgnoreCase) && now.DriverVersion == rp.DriverVersion) { ok = true; break; }
                ok = rp.ExportedInf is not null && rp.HardwareId is not null && _c.InstallDriver(rp.HardwareId, rp.ExportedInf, out bool rb, out err);
                if (ok)
                {
                    now = Resolve(_c.Devices(), rp.DeviceInstance!).FirstOrDefault();
                    ok = now is not null && now.DriverVersion == rp.DriverVersion;
                    if (!ok) err = $"되붙인 뒤의 판이 {now?.DriverVersion ?? "(장치 없음)"} 입니다";
                }
                break;
            }
            case "program":
            {
                if (_c.Programs().Any(x => string.Equals(x.DisplayName, rp.ProgramName, StringComparison.OrdinalIgnoreCase))) { ok = true; break; }
                if (rp.MsiBackup is not null && _c.FileExists(rp.MsiBackup))
                {
                    ok = _c.InstallMsi(rp.MsiBackup, 900, out err) && _c.Programs().Any(x => string.Equals(x.DisplayName, rp.ProgramName, StringComparison.OrdinalIgnoreCase));
                    if (!ok && rp.SystemRestoreSequence is { } s1) r.RestoreHint = $"설치 꾸러미 사본으로 되돌리지 못했습니다 — Windows 시스템 복원 지점 {s1} 로 복원하세요(재부팅).";
                }
                else
                {
                    ok = false;
                    err = "제조사 제거 프로그램으로 지운 것은 실행기가 다시 설치할 수 없습니다";
                    r.RestoreHint = rp.SystemRestoreSequence is { } s2 ? $"Windows 시스템 복원 지점 {s2} 로 복원하세요(시스템 복원 → 재부팅)." : "제조사 사이트에서 다시 설치하세요.";
                }
                break;
            }
            default:
                ok = false; err = "모르는 원복 지점입니다: " + rp.Kind;
                break;
        }
        _log(ok ? "restored" : "restore_failed", new { rp.Kind, rp.Target, error = err });
        if (!ok) r.RestoreErrors.Add($"{rp.Kind} {rp.Target}: {err ?? "실패"}");
        r.Restored = ok;
    }
}
