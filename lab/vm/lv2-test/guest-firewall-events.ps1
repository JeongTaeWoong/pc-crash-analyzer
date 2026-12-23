# Runs INSIDE the lab guest (guest.ps1 -RunFile). ASCII only. 2026-12-10. Read-only.
# Lists what Windows logged about firewall rules being added / deleted since -Since (the firewall's own event log), so that a
# change of the total rule count during guest-lv2-test.ps1 can be attributed: which rule, added by which program.
param([string]$Since = '')
$from = if ($Since) { [datetime]$Since } else { (Get-Date).AddHours(-1) }
$log = 'Microsoft-Windows-Windows Firewall With Advanced Security/Firewall'
$ev = @(Get-WinEvent -FilterHashtable @{ LogName = $log; StartTime = $from } -ErrorAction SilentlyContinue | Sort-Object TimeCreated)
"firewall log events since $($from.ToString('HH:mm:ss')): $($ev.Count)"
foreach ($e in $ev) {
    $x = [xml]$e.ToXml()
    $d = @{}
    foreach ($n in $x.Event.EventData.Data) { $d[$n.Name] = $n.'#text' }
    "{0} id={1} rule='{2}' dir={3} action={4} app={5} by={6}" -f $e.TimeCreated.ToString('HH:mm:ss'), $e.Id, $d['RuleName'], $d['Direction'], $d['Action'], $d['ApplicationPath'], $d['ModifyingApplication']
}
"all rules now: " + @(Get-NetFirewallRule).Count
"rules named 'PCA allow *' now: " + @(Get-NetFirewallRule -DisplayName 'PCA allow*' -ErrorAction SilentlyContinue).Count
