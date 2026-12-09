using CeExec;
using Xunit;

namespace CeExec.Tests;

/// <summary>
/// 수준 2 · 3 의 안전 규칙 (2026-12-05, docs/evaluation-design-v3.md 6.1절). PC 를 건드리지 않는다 — IChangeOps 를 가짜로 바꿔 끼워,
/// 무엇을 바꿨고 무엇을 되돌렸는지만 센다.
/// </summary>
public class ChangeTests
{
    internal sealed class FakeChanges : IChangeOps
    {
        public bool Elevated = true, OrgManaged;
        public readonly List<string> Calls = new();
        public readonly Dictionary<string, ServiceInfo> Services = new(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> Filters = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<DeviceInfo> Devs = new();
        public readonly List<ProgramInfo> Progs = new();
        public readonly HashSet<string> Rules = new(), Exclusions = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>패키지 경로(.inf) → 붙이면 장치가 갖게 될 판 · INF 이름 · 문제 코드.</summary>
        public readonly Dictionary<string, (string Ver, string Inf, int Problem)> Packages = new(StringComparer.OrdinalIgnoreCase);
        public (string Ver, string Inf)? PreviousDriver = ("1.0.0.0", "oem2.inf");
        public bool ExportWorks = true, MsiBackupWorks = true, RestorePointWorks = true;
        public int? CheckExit = 0;                     // 재현 확인 프로그램의 종료 코드
        public Func<string, int?>? CheckBy;            // 지금 드라이버 판 → 종료 코드
        public List<string> Errors = new();

        public bool IsElevated => Elevated;
        public bool IsOrgManaged => OrgManaged;
        public ServiceInfo? GetService(string n) => Services.TryGetValue(n, out var s) ? s : Services.Values.FirstOrDefault(x => string.Equals(x.DisplayName, n, StringComparison.OrdinalIgnoreCase));
        public bool IsClassFilter(string service) => Filters.Contains(service);
        public bool StopService(string name, out string? error) { error = null; Calls.Add("stop:" + name); Services[name] = Services[name] with { Running = false }; return true; }
        public bool StartService(string name, out string? error) { error = null; Calls.Add("start:" + name); Services[name] = Services[name] with { Running = true }; return true; }
        public bool SetStartType(string name, int t, out string? error) { error = null; Calls.Add($"starttype:{name}:{t}"); Services[name] = Services[name] with { StartType = t }; return true; }
        public bool FirewallRuleExists(string rule) => Rules.Contains(rule);
        public bool AddFirewallAllow(string rule, string program, out string? error) { error = null; Calls.Add("fw+:" + rule); Rules.Add(rule); return true; }
        public bool DeleteFirewallRule(string rule, out string? error) { error = null; Calls.Add("fw-:" + rule); Rules.Remove(rule); return true; }
        public bool? DefenderHasExclusion(string p) => Exclusions.Contains(p);
        public bool DefenderAddExclusion(string p, out string? error) { error = null; Calls.Add("ex+:" + p); Exclusions.Add(p); return true; }
        public bool DefenderRemoveExclusion(string p, out string? error) { error = null; Calls.Add("ex-:" + p); Exclusions.Remove(p); return true; }
        public IReadOnlyList<DeviceInfo> Devices() => Devs.ToList();
        public bool ExportDriver(string oemInf, string toDir, out string? exportedInf, out string? error)
        {
            Calls.Add("export:" + oemInf);
            if (!ExportWorks) { exportedInf = null; error = "pnputil 실패"; return false; }
            var d = Devs.First(x => x.DriverInf == oemInf);
            exportedInf = Path.Combine(toDir, "pcatest-" + d.DriverVersion + ".inf");
            Packages[exportedInf] = (d.DriverVersion!, d.DriverInf!, 0);
            error = null; return true;
        }
        public bool InstallDriver(string hardwareId, string infPath, out bool reboot, out string? error)
        {
            reboot = false; error = null; Calls.Add("install:" + Path.GetFileName(infPath));
            if (!Packages.TryGetValue(infPath, out var pkg)) { error = "꾸러미가 장치에 맞지 않음"; return false; }
            for (int i = 0; i < Devs.Count; i++)
                if (Devs[i].HardwareIds.Contains(hardwareId))
                {
                    PreviousDriver = (Devs[i].DriverVersion!, Devs[i].DriverInf!);
                    Devs[i] = Devs[i] with { DriverVersion = pkg.Ver, DriverInf = pkg.Inf, ProblemCode = pkg.Problem };
                }
            return true;
        }
        public bool RollbackDriver(string instanceId, out bool reboot, out string? error)
        {
            reboot = false; error = null; Calls.Add("rollback:" + instanceId);
            if (PreviousDriver is not { } prev) return true;            // Windows 처럼: 이전 판이 없으면 바뀌지 않는다
            int i = Devs.FindIndex(x => x.InstanceId == instanceId);
            var cur = (Devs[i].DriverVersion!, Devs[i].DriverInf!);
            Devs[i] = Devs[i] with { DriverVersion = prev.Ver, DriverInf = prev.Inf, ProblemCode = 0 };
            PreviousDriver = cur;
            return true;
        }
        public IReadOnlyList<ProgramInfo> Programs() => Progs.ToList();
        public bool BackupMsi(ProgramInfo p, string toDir, out string? path, out string? error)
        { path = MsiBackupWorks ? Path.Combine(toDir, "backup.msi") : null; error = MsiBackupWorks ? null : "없음"; Calls.Add("msi-backup:" + p.DisplayName); return MsiBackupWorks; }
        public readonly List<ProgramInfo> Removed = new();
        public bool InstallMsi(string msiPath, int timeoutSec, out string? error)
        { error = null; Calls.Add("msi-install:" + Path.GetFileName(msiPath)); Progs.AddRange(Removed); Removed.Clear(); return true; }
        public bool CreateSystemRestorePoint(string description, out long? sequence, out string? error)
        { Calls.Add("srp"); sequence = RestorePointWorks ? 7 : null; error = RestorePointWorks ? null : "시스템 보호 꺼짐"; return RestorePointWorks; }
        public bool RunUninstall(ProgramInfo p, int timeoutSec, out string? error)
        { error = null; Calls.Add("uninstall:" + p.DisplayName); Progs.RemoveAll(x => x.Key == p.Key); Removed.Add(p); return true; }
        public IReadOnlyList<string> NewErrors(DateTimeOffset since, string? process) => Errors.ToList();
        public bool FileExists(string path) => Packages.ContainsKey(path) || path.EndsWith("backup.msi");
        public int? RunCheck(string exe, string? args, int timeoutSec, out string? error)
        { error = null; Calls.Add("check"); return CheckBy is { } f ? f(Devs.FirstOrDefault(d => d.HardwareIds.Contains(@"ROOT\PCATEST"))?.DriverVersion ?? "") : CheckExit; }
    }

    private static readonly DateTimeOffset Now = new(2026, 12, 4, 3, 0, 0, TimeSpan.FromHours(9));   // ExecutorTests.FakeOps 의 시계
    private const string DiagHash = "ABC123";

    private static DeviceInfo TestDevice(string ver = "2.0.0.0", string inf = "oem3.inf") =>
        new(@"ROOT\SYSTEM\0001", "PCA Test Device", new[] { @"ROOT\PCATEST" }, null, "System", inf, ver, "PCA Lab", "12/1/2026", 0, null);

    private static ActionRequest Act(string automation, string execution = "confirm", string check = "rollback_peripheral_driver@other_driver:pca test device") =>
        new("a_driver_rollback", automation, execution, "장치 드라이버 이전 버전으로 되돌리기", check);

    private static Approval Approve(ActionRequest a, DateTimeOffset? at = null, string hash = DiagHash) =>
        new(a.Automation, a.CheckId, hash, at ?? Now.AddMinutes(-1), "user", "위험을 읽었고 실행에 동의합니다");

    private static (ExecResult R, List<string> Log, List<ChangeRestore> Saved) Run(FakeChanges c, ActionRequest a, int level, Approval? approval = null,
        bool yes = false, bool plan = false, string? verify = null, string? target = null, bool restoreWritable = true, bool weak = false)
    {
        var ops = ExecutorTests.Pc();
        var log = new List<string>();
        var saved = new List<ChangeRestore>();
        var exec = new Executor(ops, (what, _) => log.Add(what), _ => true, c, rp => { if (restoreWritable) saved.Add(rp); return restoreWritable; });
        var opt = new ExecOptions { PlanOnly = plan, Approval = approval, DiagnosisSha256 = DiagHash, OutDir = Path.GetTempPath(), VerifyCommand = verify, WatchSeconds = 4 };
        var ctx = new ExecContext(target, null, null, null);
        return (exec.Run(a, ctx, level, yes, weak, opt), log, saved);
    }

    private static FakeChanges PcWithBadDriver()
    {
        var c = new FakeChanges();
        c.Devs.Add(TestDevice());
        c.Devs.Add(new DeviceInfo("PCI\\VEN_10DE&DEV_2705\\1", "NVIDIA GeForce RTX 4070 Ti SUPER", new[] { "PCI\\VEN_10DE&DEV_2705" }, "nvlddmkm", "Display", "oem11.inf", "32.0.15.6614", "NVIDIA", "", 0, 3));
        c.Packages[@"C:\pkg\v2\pcatest.inf"] = ("2.0.0.0", "oem3.inf", 0);
        c.CheckBy = v => v.StartsWith("2.") ? unchecked((int)0xE0434352) : 0;
        return c;
    }

    // ───────── 승인 (수준 3) ─────────

    [Fact]
    public void Level_3_without_an_approval_changes_nothing()
    {
        var c = PcWithBadDriver();
        var (r, log, saved) = Run(c, Act("driver_rollback:PCA Test Device"), level: 3, yes: true);
        Assert.Equal("needs_approval", r.Outcome);
        Assert.Empty(c.Calls);
        Assert.Empty(saved);
        Assert.Contains("needs_approval", log);
    }

    [Theory]
    [InlineData("other_action")]
    [InlineData("other_diagnosis")]
    [InlineData("expired")]
    [InlineData("not_user")]
    public void An_approval_cannot_be_moved_to_another_action_or_diagnosis_or_reused_later(string kind)
    {
        var c = PcWithBadDriver();
        var a = Act("driver_rollback:PCA Test Device");
        var ap = kind switch
        {
            "other_action" => Approve(Act("uninstall:Something")),
            "other_diagnosis" => Approve(a, hash: "DIFFERENT"),
            "expired" => Approve(a, at: Now.AddMinutes(-31)),
            _ => Approve(a) with { ApprovedBy = "agent" },
        };
        var (r, _, _) = Run(c, a, level: 3, approval: ap);
        Assert.Equal("needs_approval", r.Outcome);
        Assert.Empty(c.Calls);
    }

    [Fact]
    public void An_approval_does_not_raise_the_level_the_user_chose()
    {
        var c = PcWithBadDriver();
        var a = Act("driver_rollback:PCA Test Device");
        var (r, _, _) = Run(c, a, level: 2, approval: Approve(a));
        Assert.Equal("level_too_low", r.Outcome);
        Assert.Empty(c.Calls);
    }

    [Fact]
    public void Without_administrator_rights_nothing_changes()
    {
        var c = PcWithBadDriver();
        c.Elevated = false;
        var a = Act("driver_rollback:PCA Test Device");
        var (r, _, _) = Run(c, a, level: 3, approval: Approve(a));
        Assert.Equal("needs_admin", r.Outcome);
        Assert.Empty(c.Calls);
    }

    [Fact]
    public void Turning_off_the_antivirus_is_never_done()
    {
        var c = new FakeChanges();
        var (r, _, _) = Run(c, Act("av_realtime:Microsoft Defender:pause:600"), level: 3, yes: true);
        Assert.Equal("refused", r.Outcome);
        Assert.Empty(c.Calls);
    }

    // ───────── 드라이버 ─────────

    [Fact]
    public void A_rollback_saves_the_current_driver_first_then_rolls_back_and_keeps_it_when_the_check_passes()
    {
        var c = PcWithBadDriver();
        var a = Act("driver_rollback:PCA Test Device");
        var (r, log, saved) = Run(c, a, level: 3, approval: Approve(a), verify: @"C:\lab\PcaDeviceApp.exe");
        Assert.Equal("executed", r.Outcome);
        Assert.Equal("ok", r.Verification);
        Assert.Equal("solved", r.EngineResult);
        Assert.Equal(new[] { "export:oem3.inf", @"rollback:ROOT\SYSTEM\0001", "check" }, c.Calls);
        Assert.Equal("1.0.0.0", c.Devs[0].DriverVersion);
        Assert.Single(saved);
        Assert.Equal("2.0.0.0", saved[0].DriverVersion);                  // 원복 지점 = 바꾸기 전(2.0)
        Assert.True(log.IndexOf("restore_point") < log.IndexOf("changed"));
        Assert.Contains("approved_by_user", log);
    }

    [Fact]
    public void An_update_that_makes_things_worse_is_restored_and_checked_again()
    {
        // 정태웅 12/5 2번: 드라이버를 올렸는데 문제가 심해졌을 때 — 실행기가 스스로 이전 판으로 되돌리고, 되돌린 뒤 같은 확인을 통과해야 한다
        var c = PcWithBadDriver();
        c.Devs[0] = TestDevice("1.0.0.0", "oem2.inf");
        var a = Act(@"driver_update:PCA Test Device:C:\pkg\v2\pcatest.inf");
        var (r, log, saved) = Run(c, a, level: 3, approval: Approve(a), verify: @"C:\lab\PcaDeviceApp.exe");
        Assert.Equal("executed", r.Outcome);
        Assert.Equal("worse", r.Verification);
        Assert.True(r.Restored);
        Assert.Equal("ok", r.RestoreCheck);
        Assert.Equal("not_solved", r.EngineResult);
        Assert.Equal("1.0.0.0", c.Devs[0].DriverVersion);
        Assert.Equal(new[] { "export:oem2.inf", "install:pcatest.inf", "check", "install:pcatest-1.0.0.0.inf", "check" }, c.Calls);
        Assert.Contains("worse", log);
        Assert.Contains("restored", log);
    }

    [Fact]
    public void A_device_that_errors_after_the_change_counts_as_worse_even_without_a_check_program()
    {
        var c = PcWithBadDriver();
        c.Devs[0] = TestDevice("1.0.0.0", "oem2.inf");
        c.Packages[@"C:\pkg\v2\pcatest.inf"] = ("2.0.0.0", "oem3.inf", 10);   // 장치가 Code 10
        var a = Act(@"driver_update:PCA Test Device:C:\pkg\v2\pcatest.inf");
        var (r, _, _) = Run(c, a, level: 3, approval: Approve(a));
        Assert.Equal("worse", r.Verification);
        Assert.Contains(r.VerifyDetails, d => d.Contains("코드 10"));
        Assert.True(r.Restored);
        Assert.Equal("1.0.0.0", c.Devs[0].DriverVersion);
    }

    [Fact]
    public void Without_a_copy_of_the_current_driver_nothing_changes()
    {
        var c = PcWithBadDriver();
        c.ExportWorks = false;
        var a = Act("driver_rollback:PCA Test Device");
        var (r, _, saved) = Run(c, a, level: 3, approval: Approve(a));
        Assert.Equal("refused", r.Outcome);
        Assert.DoesNotContain(c.Calls, x => x.StartsWith("rollback"));
        Assert.Empty(saved);
    }

    [Fact]
    public void If_the_restore_point_cannot_be_written_nothing_changes()
    {
        var c = PcWithBadDriver();
        var a = Act("driver_rollback:PCA Test Device");
        var (r, _, _) = Run(c, a, level: 3, approval: Approve(a), restoreWritable: false);
        Assert.Equal("refused", r.Outcome);
        Assert.DoesNotContain(c.Calls, x => x.StartsWith("rollback"));
    }

    [Fact]
    public void A_rollback_without_a_previous_driver_says_so_and_changes_nothing()
    {
        var c = PcWithBadDriver();
        c.PreviousDriver = null;
        var a = Act("driver_rollback:PCA Test Device");
        var (r, _, _) = Run(c, a, level: 3, approval: Approve(a));
        Assert.Equal("nothing_to_fix", r.Outcome);
        Assert.Contains("이전 드라이버가 없습니다", r.Reason);
        Assert.Equal("2.0.0.0", c.Devs[0].DriverVersion);
    }

    [Theory]
    [InlineData("inbox")]
    [InlineData("boot")]
    [InlineData("storage")]
    [InlineData("unknown")]
    public void Drivers_that_6_1_marks_as_Lv4_are_refused_with_a_reason(string kind)
    {
        // docs/evaluation-design-v3.md 6.1절: Windows 포함 · 부팅 시작 · 저장장치 · 화면을 그리는 유일한 디스플레이 · 정보를 못 읽음 → 실행하지 않고 안내
        var c = new FakeChanges();
        var d = TestDevice();
        d = kind switch
        {
            "inbox" => d with { DriverInf = "machine.inf" },
            "boot" => d with { Service = "pcaboot", ServiceStart = 0 },
            "storage" => d with { ClassName = "DiskDrive" },
            _ => d with { DriverVersion = null },
        };
        c.Devs.Add(d);
        var a = Act("driver_rollback:PCA Test Device");
        var (r, _, saved) = Run(c, a, level: 3, approval: Approve(a));
        Assert.Equal("refused", r.Outcome);
        Assert.StartsWith("Lv4", r.Reason);
        Assert.Equal("lv4", r.RiskVerdict);
        Assert.Empty(c.Calls);
        Assert.Empty(saved);
    }

    [Fact]
    public void The_only_display_driver_runs_after_approval_with_a_caution_and_is_watched()
    {
        // 12/5 저녁 정태웅: "업그레이드, 되돌리기를 시연에 쓸 것임. 안내하고 유저가 수락하면 조치 진행" — 6.1절의 Lv4 에서 "주의 + 승인"으로
        var c = new FakeChanges();
        c.Devs.Add(TestDevice() with { ClassName = "Display" });
        var a = Act("driver_rollback:PCA Test Device");
        var (plan, _, _) = Run(c, a, level: 3, plan: true);
        Assert.Equal("needs_approval", plan.Outcome);
        Assert.Equal("caution", plan.RiskVerdict);
        Assert.Contains("화면이 몇 초 꺼졌다 켜지고", plan.RiskNote);
        Assert.Contains("주의:", plan.Reason);
        Assert.Empty(c.Calls);
        var (noApproval, _, _) = Run(c, a, level: 3);
        Assert.Equal("needs_approval", noApproval.Outcome);
        Assert.Empty(c.Calls);
        var (r, _, saved) = Run(c, a, level: 3, approval: Approve(a));
        Assert.Equal("executed", r.Outcome);
        Assert.Equal("caution", r.RiskVerdict);
        Assert.Single(saved);                                         // 원복 꾸러미를 먼저 내보냈다
        Assert.Equal("export:oem3.inf", c.Calls[0]);
    }

    [Fact]
    public void A_display_driver_update_that_errors_is_put_back_by_itself()
    {
        var c = new FakeChanges();
        c.Devs.Add(TestDevice("1.0.0.0", "oem2.inf") with { ClassName = "Display" });
        c.Packages[@"C:\pkg\v2\pcatest.inf"] = ("2.0.0.0", "oem3.inf", 43);       // 새 드라이버로 장치가 Code 43
        var a = Act(@"driver_update:PCA Test Device:C:\pkg\v2\pcatest.inf");
        var (r, _, _) = Run(c, a, level: 3, approval: Approve(a));
        Assert.Equal("worse", r.Verification);
        Assert.True(r.Restored);
        Assert.Equal("ok", r.RestoreCheck);
        Assert.Equal("1.0.0.0", c.Devs[0].DriverVersion);
    }

    [Fact]
    public void A_second_display_adapter_makes_the_display_driver_changeable()
    {
        var c = new FakeChanges();
        c.Devs.Add(TestDevice() with { ClassName = "Display" });
        c.Devs.Add(new DeviceInfo("PCI\\VEN_1002\\1", "AMD Radeon(TM) Graphics", new[] { "PCI\\VEN_1002" }, "amdkmdag", "Display", "oem20.inf", "31.0", "AMD", "", 0, 3));
        var a = Act("driver_rollback:PCA Test Device");
        var (r, _, _) = Run(c, a, level: 3, approval: Approve(a));
        Assert.Equal("executed", r.Outcome);
    }

    [Fact]
    public void Two_devices_with_the_same_name_but_different_drivers_are_not_guessed()
    {
        var c = PcWithBadDriver();
        c.Devs.Add(TestDevice("1.5.0.0", "oem9.inf") with { InstanceId = @"ROOT\SYSTEM\0002", HardwareIds = new[] { @"ROOT\PCATEST2" } });
        var a = Act("driver_rollback:PCA Test Device");
        var (r, _, _) = Run(c, a, level: 3, approval: Approve(a));
        Assert.Equal("refused", r.Outcome);
        Assert.Empty(c.Calls);
    }

    [Fact]
    public void A_plan_judges_the_risk_and_says_what_would_change_without_changing_anything()
    {
        var c = PcWithBadDriver();
        var (r, _, saved) = Run(c, Act("driver_rollback:PCA Test Device"), level: 3, plan: true);
        Assert.Equal("needs_approval", r.Outcome);           // 실행하려면 승인 — 판정은 이미 끝났다
        Assert.Equal("ok", r.RiskVerdict);
        Assert.Single(r.Changes);
        Assert.NotNull(r.RestoreHint);
        Assert.Empty(c.Calls);
        Assert.Empty(saved);
    }

    // ───────── 서비스 · 방화벽 · Defender (수준 2) ─────────

    [Theory]
    [InlineData("WinDefend", @"C:\ProgramData\Microsoft\Windows Defender\platform\MsMpEng.exe", false, 2)]
    [InlineData("Dnscache", @"C:\Windows\system32\svchost.exe -k NetworkService", false, 2)]
    [InlineData("kbfiltr", @"\SystemRoot\System32\drivers\kbfiltr.sys", true, 1)]   // 키보드 클래스 필터
    [InlineData("vgk", @"\SystemRoot\System32\drivers\vgk.sys", true, 0)]           // 부팅 시작
    public void Services_that_windows_or_devices_depend_on_are_not_stopped(string name, string image, bool kernel, int start)
    {
        var c = new FakeChanges();
        c.Services[name] = new ServiceInfo(name, name, start, true, image, kernel);
        if (name == "kbfiltr") c.Filters.Add(name);
        var (r, _, _) = Run(c, Act("stop_service:" + name), level: 2, yes: true);
        Assert.Equal("refused", r.Outcome);
        Assert.Empty(c.Calls);
    }

    [Fact]
    public void A_third_party_service_is_stopped_and_started_again_when_things_get_worse()
    {
        var c = new FakeChanges();
        c.Services["TouchEnNxKeySvc"] = new ServiceInfo("TouchEnNxKeySvc", "TouchEn nxKey", 2, true, @"C:\Program Files (x86)\RaonSecure\TouchEn nxKey\TKSvc.exe", false);
        c.Errors.Add("game.exe 강제 종료(이벤트 1000, 16:00:05)");
        var (r, _, saved) = Run(c, Act("stop_service:TouchEnNxKeySvc"), level: 2, yes: true, target: "game.exe");
        Assert.Equal("worse", r.Verification);
        Assert.True(r.Restored);
        Assert.Equal(new[] { "stop:TouchEnNxKeySvc", "start:TouchEnNxKeySvc" }, c.Calls);
        Assert.Equal("service_stop", saved[0].Kind);
    }

    [Fact]
    public void A_start_type_change_waits_for_a_restart_and_can_be_undone()
    {
        var c = new FakeChanges();
        c.Services["CKSDrv"] = new ServiceInfo("CKSDrv", null, 2, true, @"C:\Program Files\Kings\CKSDrv.exe", false);
        var (r, _, saved) = Run(c, Act("service_start_type:CKSDrv:manual"), level: 2, yes: true);
        Assert.Equal("executed", r.Outcome);
        Assert.Equal("needs_reboot", r.Verification);
        Assert.True(r.RebootNeeded);
        var undo = new ExecResult();
        new ChangeRunner(c, ExecutorTests.Pc(), (_, _) => { }, _ => true, new ExecOptions()).Restore(saved[0], undo);
        Assert.True(undo.Restored);
        Assert.Equal(2, c.Services["CKSDrv"].StartType);
    }

    [Fact]
    public void Firewall_and_defender_exceptions_need_a_running_program_outside_windows()
    {
        var c = new FakeChanges();
        var (fw, _, _) = Run(c, Act("firewall_allow:PrintQueueHelper"), level: 2, yes: true);
        Assert.Equal("executed", fw.Outcome);
        Assert.Contains("PCA allow PrintQueueHelper", c.Rules);
        var (ex, _, _) = Run(c, Act("av_exclude:Microsoft Defender:PrintQueueHelper"), level: 2, yes: true);
        Assert.Equal("executed", ex.Outcome);
        var (other, _, _) = Run(c, Act("av_exclude:V3 Lite:PrintQueueHelper"), level: 2, yes: true);
        Assert.Equal("not_implemented", other.Outcome);              // 다른 백신은 제품마다 달라 안내만
        var (missing, _, _) = Run(c, Act("firewall_allow:NotRunning"), level: 2, yes: true);
        Assert.Equal("refused", missing.Outcome);
    }

    // ───────── 프로그램 제거 (수준 3) ─────────

    private static ProgramInfo Prog(string name, string publisher, bool msi = true) =>
        new(@"HKLM\...\Uninstall\" + name, name, publisher, "1.0", msi ? null : @"C:\x\uninst.exe", msi ? null : @"C:\x\uninst.exe /S", msi ? "{11111111-2222-3333-4444-555555555555}" : null, false, null, null);

    [Theory]
    [InlineData("Microsoft Edge WebView2 Runtime", "Microsoft Corporation", false)]
    [InlineData("AhnLab Safe Transaction", "AhnLab, Inc.", true)]     // 기관이 관리하는 PC 의 보안 프로그램
    [InlineData("PC Crash Analyzer", "7조", false)]
    public void Programs_that_6_1_marks_as_Lv4_are_not_uninstalled(string name, string publisher, bool orgManaged)
    {
        var c = new FakeChanges { OrgManaged = orgManaged };
        c.Progs.Add(Prog(name, publisher));
        var a = Act("uninstall:" + name);
        var (r, _, _) = Run(c, a, level: 3, approval: Approve(a));
        Assert.Equal("refused", r.Outcome);
        Assert.StartsWith("Lv4", r.Reason);
        Assert.Empty(c.Calls);
    }

    [Fact]
    public void An_uninstall_without_any_restore_point_does_not_run()
    {
        var c = new FakeChanges { MsiBackupWorks = false, RestorePointWorks = false };
        c.Progs.Add(Prog("Seorin PrintTools", "Seorin Systems"));
        var a = Act("uninstall:Seorin PrintTools");
        var (r, _, _) = Run(c, a, level: 3, approval: Approve(a));
        Assert.Equal("refused", r.Outcome);
        Assert.DoesNotContain(c.Calls, x => x.StartsWith("uninstall"));
    }

    [Fact]
    public void An_msi_program_that_made_things_worse_when_removed_is_installed_again_from_its_copy()
    {
        var c = new FakeChanges();
        c.Progs.Add(Prog("Seorin PrintTools", "Seorin Systems"));
        c.CheckExit = 1;
        var a = Act("uninstall:Seorin PrintTools");
        var (r, _, saved) = Run(c, a, level: 3, approval: Approve(a), verify: @"C:\lab\check.exe");
        Assert.Equal("worse", r.Verification);
        Assert.True(r.Restored);
        Assert.Single(c.Progs);
        Assert.NotNull(saved[0].MsiBackup);
        Assert.Equal(7, saved[0].SystemRestoreSequence);
    }

    [Fact]
    public void A_program_removed_by_its_own_uninstaller_is_restored_only_by_a_system_restore_point()
    {
        var c = new FakeChanges();
        c.Progs.Add(Prog("Old Viewer", "Narae Works", msi: false));
        c.CheckExit = 1;
        var a = Act("uninstall:Old Viewer");
        var (r, _, _) = Run(c, a, level: 3, approval: Approve(a), verify: @"C:\lab\check.exe");
        Assert.Equal("worse", r.Verification);
        Assert.False(r.Restored);
        Assert.Contains("시스템 복원 지점 7", r.RestoreHint);
    }

    [Fact]
    public void Restoring_twice_is_harmless()
    {
        var c = PcWithBadDriver();
        c.Devs[0] = TestDevice("1.0.0.0", "oem2.inf");
        var a = Act(@"driver_update:PCA Test Device:C:\pkg\v2\pcatest.inf");
        var (r, _, saved) = Run(c, a, level: 3, approval: Approve(a), verify: @"C:\lab\PcaDeviceApp.exe");
        Assert.True(r.Restored);
        int calls = c.Calls.Count;
        var again = new ExecResult();
        new ChangeRunner(c, ExecutorTests.Pc(), (_, _) => { }, _ => true, new ExecOptions()).Restore(saved[0], again);
        Assert.True(again.Restored);
        Assert.Equal(calls, c.Calls.Count);                          // 이미 그 상태면 아무것도 하지 않는다
    }

    [Fact]
    public void Restore_only_puts_back_a_driver_or_installer_copy_kept_in_its_own_folder()
    {
        // 2026-12-09 점검(docs/review-2026-12-09.md 4.4): ce-exec restore 는 수준 · 승인을 다시 묻지 않으므로, 손으로 만든 원복 파일로
        // 승인 없이 아무 드라이버나 설치하지 못하게 — 되붙이는 꾸러미는 실행기가 그 기록 폴더 안에 떠 둔 사본이어야 한다
        string dir = Path.Combine(Path.GetTempPath(), "ce-exec-restore-test");
        Assert.Null(ChangeRestore.RestoreProblem(new ChangeRestore { Kind = "driver", ExportedInf = Path.Combine(dir, "driver-backup", "oem2.inf") }, dir));
        Assert.NotNull(ChangeRestore.RestoreProblem(new ChangeRestore { Kind = "driver", ExportedInf = @"C:\Users\x\Downloads\evil.inf" }, dir));
        Assert.NotNull(ChangeRestore.RestoreProblem(new ChangeRestore { Kind = "driver", ExportedInf = Path.Combine(dir, "..", "evil.inf") }, dir));
        Assert.NotNull(ChangeRestore.RestoreProblem(new ChangeRestore { Kind = "driver" }, dir));
        Assert.NotNull(ChangeRestore.RestoreProblem(new ChangeRestore { Kind = "driver", ExportedInf = dir + "-other\\x.inf" }, dir));
        Assert.Null(ChangeRestore.RestoreProblem(new ChangeRestore { Kind = "program", MsiBackup = Path.Combine(dir, "program-backup", "a.msi") }, dir));
        Assert.Null(ChangeRestore.RestoreProblem(new ChangeRestore { Kind = "program" }, dir));   // 사본이 없는 제거: 되붙일 것이 없다(안내만)
        Assert.NotNull(ChangeRestore.RestoreProblem(new ChangeRestore { Kind = "program", MsiBackup = @"D:\elsewhere\a.msi" }, dir));
        Assert.Null(ChangeRestore.RestoreProblem(new ChangeRestore { Kind = "service_start_type" }, dir));
        Assert.NotNull(ChangeRestore.RestoreProblem(new ChangeRestore { Kind = "registry_wipe" }, dir));
    }
}
