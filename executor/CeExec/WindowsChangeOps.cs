using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace CeExec;

/// <summary>
/// IChangeOps 의 실제 구현 (2026-12-05). 쓰는 것은 모두 Windows 가 문서로 낸 방법이다:
///   서비스 — 레지스트리(Services\&lt;이름&gt;)로 읽고 sc.exe 로 멈춤 · 시작 · 시작 유형 변경
///   방화벽 — netsh advfirewall, Defender — PowerShell Add/Remove-MpPreference(ExclusionProcess)
///   장치 — SetupAPI(SetupDiGetClassDevs · SPDRP_*) + 드라이버 키 레지스트리 + CM_Get_DevNode_Status
///          (WMI 의 Win32_PnPSignedDriver 는 ROOT 열거 장치를 빠뜨렸다 — 12/5 게스트 스파이크)
///   드라이버 — DiRollbackDriver(장치 관리자의 '드라이버 롤백', 창 없이) · UpdateDriverForPlugAndPlayDevices(INSTALLFLAG_FORCE) · pnputil /export-driver
///   프로그램 — Uninstall 레지스트리, msiexec /x · /i, 시스템 복원 지점은 WMI SystemRestore.CreateRestorePoint
///          (12/5 스파이크: 성공을 돌려줘도 잠시 뒤에 생기고, 24시간 안의 두 번째는 성공이라면서 만들지 않는다 — 그래서 생겼는지 기다려 확인한다)
/// </summary>
public sealed class WindowsChangeOps : IChangeOps
{
    public bool IsElevated => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    public bool IsOrgManaged
    {
        get
        {
            try
            {
                using var s = new ManagementObjectSearcher("SELECT PartOfDomain FROM Win32_ComputerSystem");
                foreach (ManagementBaseObject mo in s.Get()) using (mo) if (mo["PartOfDomain"] is bool b && b) return true;
            }
            catch { }
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\CloudDomainJoin\JoinInfo");
                if (k is not null && k.SubKeyCount > 0) return true;     // Microsoft Entra(Azure AD) 가입
            }
            catch { }
            return false;
        }
    }

    private static string Sys(string exe) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), exe);

    private static (int Exit, string Output) Run(string file, string args, int timeoutMs = 60_000)
    {
        var psi = new ProcessStartInfo(file, args)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("실행 실패: " + file);
        var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch { } return (-1, "시간 초과"); }
        return (p.ExitCode, (o.Result + e.Result).Trim());
    }

    private static (int Exit, string Output) PowerShell(string script) =>
        Run(Sys(@"WindowsPowerShell\v1.0\powershell.exe"), "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"" + script.Replace("\"", "\\\"") + "\"");

    private static string PsQuote(string s) => "'" + s.Replace("'", "''") + "'";

    // ───────── 서비스 ─────────

    public ServiceInfo? GetService(string nameOrDisplay)
    {
        using var services = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
        if (services is null) return null;
        string? name = services.GetSubKeyNames().FirstOrDefault(n => string.Equals(n, nameOrDisplay, StringComparison.OrdinalIgnoreCase));
        if (name is null)
        {
            foreach (var n in services.GetSubKeyNames())
            {
                using var k = services.OpenSubKey(n);
                if (k?.GetValue("DisplayName") is string dn && string.Equals(dn, nameOrDisplay, StringComparison.OrdinalIgnoreCase)) { name = n; break; }
            }
        }
        if (name is null) return null;
        using var key = services.OpenSubKey(name);
        if (key?.GetValue("Start") is not int start) return null;
        int type = key.GetValue("Type") is int t ? t : 0;
        string? image = key.GetValue("ImagePath") as string;
        string? display = key.GetValue("DisplayName") as string;
        return new ServiceInfo(name, display, start, IsRunning(name), image is null ? null : Environment.ExpandEnvironmentVariables(image), (type & 0x3) != 0);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_STATUS { public int Type, State, Controls, Win32Exit, ServiceExit, Checkpoint, WaitHint; }
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern IntPtr OpenSCManagerW(string? m, string? db, int access);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern IntPtr OpenServiceW(IntPtr scm, string name, int access);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool QueryServiceStatus(IntPtr svc, out SERVICE_STATUS st);
    [DllImport("advapi32.dll")] private static extern bool CloseServiceHandle(IntPtr h);

    private static bool IsRunning(string name)
    {
        IntPtr scm = OpenSCManagerW(null, null, 0x0001 /* SC_MANAGER_CONNECT */);
        if (scm == IntPtr.Zero) return false;
        try
        {
            IntPtr svc = OpenServiceW(scm, name, 0x0004 /* SERVICE_QUERY_STATUS */);
            if (svc == IntPtr.Zero) return false;
            try { return QueryServiceStatus(svc, out var st) && st.State is 4 or 2 or 5 or 6; }   // RUNNING · START_PENDING · CONTINUE_PENDING · PAUSE_PENDING
            finally { CloseServiceHandle(svc); }
        }
        finally { CloseServiceHandle(scm); }
    }

    public bool IsClassFilter(string service)
    {
        using var classes = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class");
        if (classes is null) return true;   // 모르면 필터로 본다(하지 않는다)
        foreach (var g in classes.GetSubKeyNames())
        {
            using var k = classes.OpenSubKey(g);
            foreach (var v in new[] { "UpperFilters", "LowerFilters" })
                if (k?.GetValue(v) is string[] list && list.Any(x => string.Equals(x, service, StringComparison.OrdinalIgnoreCase))) return true;
        }
        return false;
    }

    public bool StopService(string name, out string? error)
    {
        var r = Run(Sys("sc.exe"), $"stop \"{name}\"");
        for (int i = 0; i < 30 && IsRunning(name); i++) Thread.Sleep(500);
        error = IsRunning(name) ? $"sc stop {r.Exit}: {r.Output}" : null;
        return error is null;
    }

    public bool StartService(string name, out string? error)
    {
        var r = Run(Sys("sc.exe"), $"start \"{name}\"");
        for (int i = 0; i < 30 && !IsRunning(name); i++) Thread.Sleep(500);
        error = IsRunning(name) ? null : $"sc start {r.Exit}: {r.Output}";
        return error is null;
    }

    public bool SetStartType(string name, int startType, out string? error)
    {
        string word = startType switch { 0 => "boot", 1 => "system", 2 => "auto", 3 => "demand", 4 => "disabled", _ => "" };
        if (word.Length == 0) { error = "시작 유형 " + startType; return false; }
        var r = Run(Sys("sc.exe"), $"config \"{name}\" start= {word}");
        error = r.Exit == 0 ? null : $"sc config {r.Exit}: {r.Output}";
        return r.Exit == 0;
    }

    // ───────── 방화벽 · Defender ─────────

    public bool FirewallRuleExists(string rule) => Run(Sys("netsh.exe"), $"advfirewall firewall show rule name=\"{rule}\"").Exit == 0;

    public bool AddFirewallAllow(string rule, string program, out string? error)
    {
        var a = Run(Sys("netsh.exe"), $"advfirewall firewall add rule name=\"{rule}\" dir=out action=allow program=\"{program}\" enable=yes");
        var b = Run(Sys("netsh.exe"), $"advfirewall firewall add rule name=\"{rule}\" dir=in action=allow program=\"{program}\" enable=yes");
        error = a.Exit == 0 && b.Exit == 0 ? null : $"netsh {a.Exit}/{b.Exit}: {a.Output} {b.Output}".Trim();
        return error is null;
    }

    public bool DeleteFirewallRule(string rule, out string? error)
    {
        var r = Run(Sys("netsh.exe"), $"advfirewall firewall delete rule name=\"{rule}\"");
        error = r.Exit == 0 ? null : $"netsh {r.Exit}: {r.Output}";
        return r.Exit == 0;
    }

    public bool? DefenderHasExclusion(string process)
    {
        var r = PowerShell($"if ((Get-MpPreference).ExclusionProcess -contains {PsQuote(process)}) {{ 'YES' }} else {{ 'NO' }}");
        return r.Exit != 0 ? null : r.Output.Contains("YES") ? true : r.Output.Contains("NO") ? false : null;
    }

    public bool DefenderAddExclusion(string process, out string? error)
    {
        var r = PowerShell($"Add-MpPreference -ExclusionProcess {PsQuote(process)}");
        error = r.Exit == 0 ? null : r.Output;
        return r.Exit == 0;
    }

    public bool DefenderRemoveExclusion(string process, out string? error)
    {
        var r = PowerShell($"Remove-MpPreference -ExclusionProcess {PsQuote(process)}");
        error = r.Exit == 0 ? null : r.Output;
        return r.Exit == 0;
    }

    // ───────── 장치 · 드라이버 ─────────

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA { public int cbSize; public Guid ClassGuid; public int DevInst; public IntPtr Reserved; }
    [DllImport("setupapi.dll", SetLastError = true)] private static extern IntPtr SetupDiGetClassDevsW(IntPtr cls, IntPtr enumerator, IntPtr hwnd, int flags);
    [DllImport("setupapi.dll", SetLastError = true)] private static extern IntPtr SetupDiCreateDeviceInfoList(IntPtr cls, IntPtr hwnd);
    [DllImport("setupapi.dll", SetLastError = true)] private static extern bool SetupDiEnumDeviceInfo(IntPtr set, int index, ref SP_DEVINFO_DATA data);
    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetupDiOpenDeviceInfoW(IntPtr set, string instanceId, IntPtr hwnd, int flags, ref SP_DEVINFO_DATA data);
    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetupDiGetDeviceInstanceIdW(IntPtr set, ref SP_DEVINFO_DATA data, StringBuilder id, int size, out int need);
    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiGetDeviceRegistryPropertyW(IntPtr set, ref SP_DEVINFO_DATA data, int prop, out int type, byte[] buf, int size, out int need);
    [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("cfgmgr32.dll")] private static extern int CM_Get_DevNode_Status(out int status, out int problem, int devInst, int flags);
    [DllImport("newdev.dll", SetLastError = true)] private static extern bool DiRollbackDriver(IntPtr set, ref SP_DEVINFO_DATA data, IntPtr hwnd, int flags, out bool reboot);
    [DllImport("newdev.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool UpdateDriverForPlugAndPlayDevicesW(IntPtr hwnd, string hardwareId, string infPath, int flags, out bool reboot);

    private const int DIGCF_PRESENT = 0x2, DIGCF_ALLCLASSES = 0x4;
    private const int SPDRP_DEVICEDESC = 0, SPDRP_HARDWAREID = 1, SPDRP_SERVICE = 4, SPDRP_CLASS = 7, SPDRP_DRIVER = 9, SPDRP_FRIENDLYNAME = 0xC;

    private static string? Prop(IntPtr set, ref SP_DEVINFO_DATA d, int prop)
    {
        var buf = new byte[4096];
        if (!SetupDiGetDeviceRegistryPropertyW(set, ref d, prop, out _, buf, buf.Length, out int need)) return null;
        return Encoding.Unicode.GetString(buf, 0, Math.Min(need, buf.Length)).TrimEnd('\0');
    }

    public IReadOnlyList<DeviceInfo> Devices()
    {
        var list = new List<DeviceInfo>();
        IntPtr set = SetupDiGetClassDevsW(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_ALLCLASSES);
        if (set == new IntPtr(-1)) return list;
        try
        {
            for (int i = 0; ; i++)
            {
                var d = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>() };
                if (!SetupDiEnumDeviceInfo(set, i, ref d)) break;
                var id = new StringBuilder(512);
                if (!SetupDiGetDeviceInstanceIdW(set, ref d, id, id.Capacity, out _)) continue;
                string? hw = Prop(set, ref d, SPDRP_HARDWAREID);
                string name = Prop(set, ref d, SPDRP_FRIENDLYNAME) ?? Prop(set, ref d, SPDRP_DEVICEDESC) ?? id.ToString();
                string? service = Prop(set, ref d, SPDRP_SERVICE);
                string? cls = Prop(set, ref d, SPDRP_CLASS);
                string? driverKey = Prop(set, ref d, SPDRP_DRIVER);
                string? inf = null, ver = null, prov = null, date = null;
                if (driverKey is not null)
                {
                    using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\" + driverKey);
                    inf = k?.GetValue("InfPath") as string; ver = k?.GetValue("DriverVersion") as string;
                    prov = k?.GetValue("ProviderName") as string; date = k?.GetValue("DriverDate") as string;
                }
                int problem = CM_Get_DevNode_Status(out _, out int pr, d.DevInst, 0) == 0 ? pr : -1;
                int? start = null;
                if (!string.IsNullOrEmpty(service))
                {
                    using var sk = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + service);
                    if (sk?.GetValue("Start") is int st) start = st;
                }
                var ids = (hw ?? "").Split('\0', StringSplitOptions.RemoveEmptyEntries);
                list.Add(new DeviceInfo(id.ToString(), name, ids, service, cls, inf, ver, prov, date, problem, start));
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return list;
    }

    public bool ExportDriver(string oemInf, string toDir, out string? exportedInf, out string? error)
    {
        exportedInf = null;
        Directory.CreateDirectory(toDir);
        var r = Run(Sys("pnputil.exe"), $"/export-driver {oemInf} \"{toDir}\"", 120_000);
        // pnputil 은 원래 이름(예: pcatest.inf)으로 내보낸다 — 내보낸 폴더의 .inf 가 하나여야 한다
        var infs = Directory.GetFiles(toDir, "*.inf", SearchOption.AllDirectories);
        if (r.Exit != 0 || infs.Length != 1) { error = $"pnputil /export-driver {r.Exit}: {r.Output} (inf {infs.Length}개)"; return false; }
        exportedInf = infs[0];
        error = null;
        return true;
    }

    public bool InstallDriver(string hardwareId, string infPath, out bool reboot, out string? error)
    {
        bool ok = UpdateDriverForPlugAndPlayDevicesW(IntPtr.Zero, hardwareId, Path.GetFullPath(infPath), 0x1 /* INSTALLFLAG_FORCE */, out reboot);
        error = ok ? null : $"UpdateDriverForPlugAndPlayDevices 0x{Marshal.GetLastWin32Error():X8}";
        return ok;
    }

    public bool RollbackDriver(string instanceId, out bool reboot, out string? error)
    {
        reboot = false;
        IntPtr set = SetupDiCreateDeviceInfoList(IntPtr.Zero, IntPtr.Zero);
        if (set == new IntPtr(-1)) { error = "SetupDiCreateDeviceInfoList"; return false; }
        try
        {
            var d = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>() };
            if (!SetupDiOpenDeviceInfoW(set, instanceId, IntPtr.Zero, 0, ref d)) { error = $"장치를 열지 못함 0x{Marshal.GetLastWin32Error():X8}"; return false; }
            bool ok = DiRollbackDriver(set, ref d, IntPtr.Zero, 0x1 /* ROLLBACK_FLAG_NO_UI */, out reboot);
            error = ok ? null : $"DiRollbackDriver 0x{Marshal.GetLastWin32Error():X8}";
            return ok;
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
    }

    // ───────── 프로그램 ─────────

    public IReadOnlyList<ProgramInfo> Programs()
    {
        var list = new List<ProgramInfo>();
        foreach (var (hive, path) in new[]
        {
            (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
        })
        {
            using var root = hive.OpenSubKey(path);
            if (root is null) continue;
            foreach (var n in root.GetSubKeyNames())
            {
                using var k = root.OpenSubKey(n);
                if (k?.GetValue("DisplayName") is not string name || name.Trim().Length == 0) continue;
                bool msi = k.GetValue("WindowsInstaller") is int wi && wi == 1 && Guid.TryParse(n, out _);
                string? code = msi ? n : null;
                list.Add(new ProgramInfo(hive.Name + "\\" + path + "\\" + n, name.Trim(), k.GetValue("Publisher") as string, k.GetValue("DisplayVersion") as string,
                    k.GetValue("UninstallString") as string, k.GetValue("QuietUninstallString") as string, code,
                    k.GetValue("SystemComponent") is int sc && sc == 1, code is null ? null : LocalPackage(code), k.GetValue("InstallSource") as string));
            }
        }
        return list;
    }

    /// <summary>Windows Installer 가 보관한 설치 꾸러미 경로(UserData\S-1-5-18\Products\&lt;압축 GUID&gt;\InstallProperties\LocalPackage).</summary>
    private static string? LocalPackage(string productCode)
    {
        string packed = PackGuid(productCode);
        using var k = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\UserData\S-1-5-18\Products\{packed}\InstallProperties");
        return k?.GetValue("LocalPackage") as string;
    }

    /// <summary>{AAAAAAAA-BBBB-CCCC-DDEE-FFGGHHIIJJKK} → 첫 세 묶음은 글자 순서를 뒤집고, 나머지는 두 글자씩 자리를 바꾼다(Windows Installer 의 압축 GUID).</summary>
    public static string PackGuid(string guid)
    {
        string g = guid.Trim('{', '}').Replace("-", "").ToUpperInvariant();
        if (g.Length != 32) return "";
        var sb = new StringBuilder();
        sb.Append(new string(g[..8].Reverse().ToArray())).Append(new string(g[8..12].Reverse().ToArray())).Append(new string(g[12..16].Reverse().ToArray()));
        for (int i = 16; i < 32; i += 2) sb.Append(g[i + 1]).Append(g[i]);
        return sb.ToString();
    }

    public bool BackupMsi(ProgramInfo p, string toDir, out string? path, out string? error)
    {
        path = null; error = null;
        // 원래 설치 파일이 아직 있으면 그것(포함된 cab 이 온전하다), 아니면 Windows Installer 가 보관한 사본
        string? src = null;
        if (!string.IsNullOrEmpty(p.InstallSource))
        {
            var cand = Directory.Exists(p.InstallSource) ? Directory.GetFiles(p.InstallSource, "*.msi").FirstOrDefault() : null;
            if (cand is not null) src = cand;
        }
        src ??= p.LocalPackage;
        if (src is null || !File.Exists(src)) { error = "설치 꾸러미(.msi)를 찾지 못했습니다"; return false; }
        try
        {
            Directory.CreateDirectory(toDir);
            path = Path.Combine(toDir, Path.GetFileName(src));
            File.Copy(src, path, overwrite: true);
            return true;
        }
        catch (Exception e) { error = e.Message; path = null; return false; }
    }

    public bool InstallMsi(string msiPath, int timeoutSec, out string? error)
    {
        var r = Run(Sys("msiexec.exe"), $"/i \"{msiPath}\" /qn /norestart", timeoutSec * 1000);
        error = r.Exit is 0 or 3010 ? null : $"msiexec /i 종료 코드 {r.Exit}";
        return error is null;
    }

    public bool RunUninstall(ProgramInfo p, int timeoutSec, out string? error)
    {
        (int Exit, string Output) r;
        if (!string.IsNullOrEmpty(p.MsiProductCode)) r = Run(Sys("msiexec.exe"), $"/x {p.MsiProductCode} /qn /norestart", timeoutSec * 1000);
        else r = Run(Sys("cmd.exe"), "/d /c \"" + (p.QuietUninstallString ?? p.UninstallString) + "\"", timeoutSec * 1000);
        error = r.Exit is 0 or 3010 or 1605 ? null : $"제거 프로그램 종료 코드 {r.Exit}";
        return error is null;
    }

    public bool CreateSystemRestorePoint(string description, out long? sequence, out string? error)
    {
        sequence = null; error = null;
        try
        {
            long before = Points().Select(p => p.Seq).DefaultIfEmpty(0).Max();
            using var cls = new ManagementClass(@"root\default", "SystemRestore", null);
            using var inp = cls.GetMethodParameters("CreateRestorePoint");
            inp["Description"] = description; inp["RestorePointType"] = 12u; inp["EventType"] = 100u;
            using var outp = cls.InvokeMethod("CreateRestorePoint", inp, null);
            uint rv = outp?["ReturnValue"] is uint u ? u : 1;
            if (rv != 0) { error = $"CreateRestorePoint 0x{rv:X} (시스템 보호가 꺼져 있을 수 있습니다)"; return false; }
            for (int i = 0; i < 45; i++)                       // 잠시 뒤에 생긴다(12/5)
            {
                var mine = Points().Where(p => p.Seq > before).OrderByDescending(p => p.Seq).FirstOrDefault();
                if (mine.Seq > 0) { sequence = mine.Seq; return true; }
                Thread.Sleep(1000);
            }
            // 24시간 안에 만든 지점이 있으면 Windows 가 새로 만들지 않는다 — 그 지점을 쓴다(그 뒤의 다른 변경도 함께 되돌려진다는 뜻이다)
            var recent = Points().Where(p => p.Created > DateTime.Now.AddHours(-24)).OrderByDescending(p => p.Seq).FirstOrDefault();
            if (recent.Seq > 0) { sequence = recent.Seq; error = "24시간 안의 기존 복원 지점을 씁니다"; return true; }
            error = "복원 지점이 생기지 않았습니다(시스템 보호가 꺼져 있을 수 있습니다)";
            return false;
        }
        catch (Exception e) { error = e.Message; return false; }
    }

    private static List<(long Seq, DateTime Created)> Points()
    {
        var list = new List<(long, DateTime)>();
        try
        {
            using var s = new ManagementObjectSearcher(@"root\default", "SELECT SequenceNumber, CreationTime FROM SystemRestore");
            foreach (ManagementBaseObject mo in s.Get())
                using (mo)
                {
                    long seq = Convert.ToInt64(mo["SequenceNumber"]);
                    DateTime when = DateTime.MinValue;
                    try { when = ManagementDateTimeConverter.ToDateTime(mo["CreationTime"] as string ?? ""); } catch { }
                    list.Add((seq, when));
                }
        }
        catch { }
        return list;
    }

    // ───────── 확인 ─────────

    public IReadOnlyList<string> NewErrors(DateTimeOffset since, string? process)
    {
        var found = new List<string>();
        string t = since.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
        if (!string.IsNullOrEmpty(process))
        {
            string exe = process.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? process : process + ".exe";
            foreach (var e in Query("Application", $"*[System[(EventID=1000 or EventID=1002) and TimeCreated[@SystemTime>='{t}']]]"))
                using (e)
                    if (e.Properties.Count > 0 && string.Equals(e.Properties[0].Value?.ToString(), exe, StringComparison.OrdinalIgnoreCase))
                        found.Add($"{exe} {(e.Id == 1000 ? "강제 종료" : "응답 없음")}(이벤트 {e.Id}, {e.TimeCreated:HH:mm:ss})");
        }
        foreach (var e in Query("System", $"*[System[(EventID=4101 or Provider[@Name='Microsoft-Windows-WHEA-Logger']) and TimeCreated[@SystemTime>='{t}']]]"))
            using (e) found.Add($"{(e.Id == 4101 ? "화면 드라이버 복구" : "하드웨어 오류(WHEA)")}(이벤트 {e.Id}, {e.TimeCreated:HH:mm:ss})");
        return found;
    }

    private static IEnumerable<EventRecord> Query(string log, string xpath)
    {
        var list = new List<EventRecord>();
        try
        {
            using var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, xpath));
            for (EventRecord? e = reader.ReadEvent(); e is not null; e = reader.ReadEvent()) list.Add(e);
        }
        catch { }
        return list;
    }

    public bool FileExists(string path) => File.Exists(path);

    public int? RunCheck(string exe, string? args, int timeoutSec, out string? error)
    {
        error = null;
        try
        {
            var psi = new ProcessStartInfo(exe, args ?? "") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(exe)) ?? "" };
            using var p = Process.Start(psi);
            if (p is null) { error = "시작 실패"; return null; }
            if (!p.WaitForExit(timeoutSec * 1000)) { try { p.Kill(true); } catch { } error = "시간 초과"; return null; }
            return p.ExitCode;
        }
        catch (Exception e) { error = e.Message; return null; }
    }
}
