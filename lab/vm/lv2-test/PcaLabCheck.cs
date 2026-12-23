// PcaLabCheck - "does the program still work?" check for the lab: exit 0 while the service PcaLabSvc runs, 1 when it does not,
// 2 when the service cannot be read. Lab VMs only (2026-12-10). Used as ce-exec --verify-command to make a level 2 change
// (stopping the service) count as "worse", so that the executor restores by itself.
// Build: csc /target:exe /reference:System.ServiceProcess.dll PcaLabCheck.cs  (see build.ps1)
using System;
using System.ServiceProcess;

public static class PcaLabCheck
{
    public static int Main()
    {
        try
        {
            using (var sc = new ServiceController("PcaLabSvc"))
            {
                return sc.Status == ServiceControllerStatus.Running ? 0 : 1;
            }
        }
        catch (Exception)
        {
            return 2;
        }
    }
}
