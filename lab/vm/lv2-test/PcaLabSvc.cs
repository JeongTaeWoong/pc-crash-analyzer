// PcaLabSvc - a Windows service that does nothing. Lab VMs only (2026-12-10).
// Target of ce-exec's level 2 actions stop_service / service_start_type in lab\vm\lv2-test\guest-lv2-test.ps1.
// Build: csc /target:exe /reference:System.ServiceProcess.dll PcaLabSvc.cs  (see build.ps1)
using System.ServiceProcess;

public class PcaLabSvc : ServiceBase
{
    public PcaLabSvc()
    {
        ServiceName = "PcaLabSvc";
        CanStop = true;
    }

    protected override void OnStart(string[] args) { }
    protected override void OnStop() { }

    public static void Main()
    {
        ServiceBase.Run(new PcaLabSvc());
    }
}
