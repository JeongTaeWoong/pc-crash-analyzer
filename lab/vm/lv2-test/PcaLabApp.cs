// PcaLabApp - a program without a window that only waits. Lab VMs only (2026-12-10).
// Target of ce-exec's firewall_allow / av_exclude (level 2) and stop_process (level 1) in lab\vm\lv2-test\guest-lv2-test.ps1.
// Build: csc /target:winexe PcaLabApp.cs  (see build.ps1)
using System.Threading;

public static class PcaLabApp
{
    public static int Main()
    {
        Thread.Sleep(Timeout.Infinite);
        return 0;
    }
}
