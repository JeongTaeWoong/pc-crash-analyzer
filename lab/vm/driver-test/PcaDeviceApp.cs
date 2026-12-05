// 증상 앱 — 실험실 가상 머신 전용 (2026-12-05, lab/vm/driver-test).
// "드라이버를 올렸더니 프로그램이 꺼진다"를 재현한다: PCA 시험 장치(ROOT\PCATEST)의 지금 드라이버 판을 읽어
//   1.x  → "OK <판>" 을 찍고 0 으로 끝난다
//   2.x  → 처리하지 않은 예외로 죽는다(Windows 가 Application 1000 을 남긴다)
//   장치 없음 → 3
// .NET Framework 4 의 csc 로 빌드한다(게스트에 .NET 8 이 없다). 읽기만 한다.
// 장치는 SetupAPI 로 찾는다 — WMI 의 Win32_PnPSignedDriver 에는 이 장치가 나오지 않았다(12/5 게스트 스파이크).
using System;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

static class PcaDeviceApp
{
    [StructLayout(LayoutKind.Sequential)]
    struct SP_DEVINFO_DATA { public int cbSize; public Guid ClassGuid; public int DevInst; public IntPtr Reserved; }
    [DllImport("setupapi.dll", SetLastError = true)] static extern IntPtr SetupDiGetClassDevsW(ref Guid cls, IntPtr enumerator, IntPtr hwnd, int flags);
    [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiEnumDeviceInfo(IntPtr set, int index, ref SP_DEVINFO_DATA data);
    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiGetDeviceRegistryPropertyW(IntPtr set, ref SP_DEVINFO_DATA data, int prop, out int type, byte[] buf, int size, out int need);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    static int Main()
    {
        string version = FindDriverVersion();
        if (version == null) { Console.WriteLine("NO_DEVICE"); return 3; }
        if (version.StartsWith("2.")) throw new InvalidOperationException("PCA test driver " + version + " is not compatible with this program");
        Console.WriteLine("OK " + version);
        return 0;
    }

    static string FindDriverVersion()
    {
        Guid system = new Guid("4d36e97d-e325-11ce-bfc1-08002be10318");
        IntPtr set = SetupDiGetClassDevsW(ref system, IntPtr.Zero, IntPtr.Zero, 0x2 /* DIGCF_PRESENT */);
        if (set == new IntPtr(-1)) return null;
        try
        {
            for (int i = 0; ; i++)
            {
                var d = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf(typeof(SP_DEVINFO_DATA)) };
                if (!SetupDiEnumDeviceInfo(set, i, ref d)) return null;
                string ids = Prop(set, ref d, 1 /* SPDRP_HARDWAREID */);
                if (ids == null || ids.IndexOf("ROOT\\PCATEST", StringComparison.OrdinalIgnoreCase) < 0) continue;
                string key = Prop(set, ref d, 9 /* SPDRP_DRIVER */);
                if (key == null) return null;
                using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\" + key))
                    return k == null ? null : k.GetValue("DriverVersion") as string;
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
    }

    static string Prop(IntPtr set, ref SP_DEVINFO_DATA d, int prop)
    {
        var buf = new byte[2048]; int type, need;
        if (!SetupDiGetDeviceRegistryPropertyW(set, ref d, prop, out type, buf, buf.Length, out need)) return null;
        return Encoding.Unicode.GetString(buf, 0, Math.Max(0, need)).Replace('\0', '\n').Trim('\n');
    }
}
