// 시험 장치 만들기 도구 — 실험실 가상 머신 전용 (2026-12-05, lab/vm/driver-test). 관리자로 실행한다.
// Windows SDK 의 devcon 예제와 같은 순서(SetupDiCreateDeviceInfo → SPDRP_HARDWAREID → DIF_REGISTERDEVICE → UpdateDriverForPlugAndPlayDevices)로
// ROOT 열거 가상 장치를 하나 만들고 드라이버를 붙인다. 제품(실행기)은 이 도구를 쓰지 않는다 — 실행기는 이미 있는 장치의 드라이버만 바꾼다.
//   PcaDevTool create  <inf>   장치를 만들고 그 INF 를 붙인다
//   PcaDevTool install <inf>   이미 있는 ROOT\PCATEST 장치에 그 INF 를 강제로 붙인다("드라이버 업데이트"를 사람이 한 것처럼)
using System;
using System.Runtime.InteropServices;
using System.Text;

static class PcaDevTool
{
    const string HardwareId = "ROOT\\PCATEST";
    static Guid SystemClass = new Guid("4d36e97d-e325-11ce-bfc1-08002be10318");

    [StructLayout(LayoutKind.Sequential)]
    struct SP_DEVINFO_DATA { public int cbSize; public Guid ClassGuid; public int DevInst; public IntPtr Reserved; }

    [DllImport("setupapi.dll", SetLastError = true)] static extern IntPtr SetupDiCreateDeviceInfoList(ref Guid classGuid, IntPtr hwnd);
    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool SetupDiCreateDeviceInfoW(IntPtr set, string name, ref Guid classGuid, string desc, IntPtr hwnd, int flags, ref SP_DEVINFO_DATA data);
    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiSetDeviceRegistryPropertyW(IntPtr set, ref SP_DEVINFO_DATA data, int property, byte[] buffer, int size);
    [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiCallClassInstaller(int fn, IntPtr set, ref SP_DEVINFO_DATA data);
    [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("newdev.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool UpdateDriverForPlugAndPlayDevicesW(IntPtr hwnd, string hardwareId, string infPath, int flags, out bool reboot);

    const int DICD_GENERATE_ID = 1, SPDRP_HARDWAREID = 1, DIF_REGISTERDEVICE = 0x19, INSTALLFLAG_FORCE = 1;

    static int Main(string[] args)
    {
        if (args.Length < 2) { Console.Error.WriteLine("usage: PcaDevTool create|install <inf>"); return 2; }
        string inf = System.IO.Path.GetFullPath(args[1]);
        if (args[0] == "create")
        {
            IntPtr set = SetupDiCreateDeviceInfoList(ref SystemClass, IntPtr.Zero);
            if (set == new IntPtr(-1)) return Fail("SetupDiCreateDeviceInfoList");
            try
            {
                var d = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf(typeof(SP_DEVINFO_DATA)) };
                if (!SetupDiCreateDeviceInfoW(set, "System", ref SystemClass, null, IntPtr.Zero, DICD_GENERATE_ID, ref d)) return Fail("SetupDiCreateDeviceInfo");
                byte[] ids = Encoding.Unicode.GetBytes(HardwareId + "\0\0");
                if (!SetupDiSetDeviceRegistryPropertyW(set, ref d, SPDRP_HARDWAREID, ids, ids.Length)) return Fail("SetupDiSetDeviceRegistryProperty");
                if (!SetupDiCallClassInstaller(DIF_REGISTERDEVICE, set, ref d)) return Fail("DIF_REGISTERDEVICE");
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
        }
        else if (args[0] != "install") { Console.Error.WriteLine("unknown command"); return 2; }
        bool reboot;
        if (!UpdateDriverForPlugAndPlayDevicesW(IntPtr.Zero, HardwareId, inf, INSTALLFLAG_FORCE, out reboot)) return Fail("UpdateDriverForPlugAndPlayDevices");
        Console.WriteLine("OK reboot=" + reboot);
        return 0;
    }

    static int Fail(string what)
    {
        int e = Marshal.GetLastWin32Error();
        Console.Error.WriteLine(what + " failed: 0x" + e.ToString("X8"));
        return 1;
    }
}
