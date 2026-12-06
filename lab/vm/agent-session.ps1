# Post-hoc agent comparison, unattended (added 2026-12-03): for every job of a plan, make the incident in a lab clone
# (case.ps1, clone left running), then let a model with one read-only tool look at that PC (eval\agent_posthoc.py),
# then put the clone back to its checkpoint. ASCII only.
#
#   powershell -ExecutionPolicy Bypass -File lab\vm\agent-session.ps1 -Plan lab\vm\plans\agent-1.json [-Models claude-sonnet-5-5,claude-haiku-5-5] [-Phase supp] [-Hours 3]
#
# Plan: { "jobs": [ { "id": "ag-01", "name": "dev1", "from": "bundle-dev", "case": "real-npp-column", "open": [...], "alias": "auto", "decoys": 1 } ] }
# A job is done when <root>\cases\_done\<id>.txt exists (written also when the incident did not happen - see its text).
# Two more job fields (2026-12-06, runner claude-code): "idle_min": N = the clone is left switched on for N minutes
# before the incident is made (a PC that was not "just booted" when the investigator looks at it); "live": true = the
# investigator is asked WHILE the slow-down goes on (eval\cc_posthoc.py --live, lab\vm\live-fault.ps1).
# PAID: every agent run costs API money and is charged to the budget phase given (eval\ledger.py stops at the limit).
# The agent only reads (lab\vm\agent-tool.ps1). Lab code; nothing here is collector or product code.
param(
    [Parameter(Mandatory = $true)][string]$Plan,
    [string]$Models = 'claude-sonnet-5-5,claude-haiku-5-5',
    [string]$Phase = 'supp',
    [int]$MaxCalls = 25,
    [ValidateSet('no', 'yes', 'both')][string]$TellTarget = 'no',   # 'yes': the person also names the program they were using (condition P1t); 'both': P1, then P1t
    [double]$Hours = 3,
    # 2026-12-06: 'claude-code' = the real Claude Code runs inside the guest (cc-run.ps1 + eval\cc_posthoc.py) instead of the API loop
    [ValidateSet('api', 'claude-code')][string]$Runner = 'api',
    [string]$Root
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'VmLib.ps1')
$cfg = Get-VmConfig $Root
Assert-HyperV
Assert-NoLabSession
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$python = Join-Path $repo 'eval\.venv\Scripts\python.exe'
$jobs = @((Get-Content $Plan -Raw -Encoding UTF8 | ConvertFrom-Json).jobs)
$modelList = @($Models -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$stamp = (Get-Date).ToString('yyyyMMdd-HHmmss')
$logDir = Join-Path (Join-Path $cfg.root 'sessions') "agent-$stamp"
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$doneDir = Join-Path (Join-Path $cfg.root 'cases') '_done'
New-Item -ItemType Directory -Force -Path $doneDir | Out-Null
$log = Join-Path $logDir 'session.log'
function Say([string]$m) { $line = "{0} {1}" -f (Get-Date).ToString('HH:mm:ss'), $m; Add-Content -Path $log -Value $line -Encoding UTF8; Write-Host $line }
function Run-Ps([string]$script, [string[]]$a, [string]$outFile) {
    $all = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $PSScriptRoot $script)) + $a
    if ($Root) { $all += @('-Root', $Root) }
    $o = & powershell.exe @all 2>&1 | Out-String
    if ($outFile) { Set-Content -Path $outFile -Value $o -Encoding UTF8 }
    return [pscustomobject]@{ Code = $LASTEXITCODE; Out = $o.Trim() }
}
$deadline = (Get-Date).AddHours($Hours)
Say "agent session start, runner $Runner, plan $Plan, models $($modelList -join ', '), phase $Phase, deadline $($deadline.ToString('MM-dd HH:mm')), log folder $logDir"
$used = @()
try {
    foreach ($j in $jobs) {
        $doneFile = Join-Path $doneDir "$($j.id).txt"
        if (Test-Path $doneFile) { Say "job $($j.id): already done, skipped"; continue }
        if ((Get-Date) -ge $deadline) { Say "time is up - job $($j.id) and the rest are not started"; break }
        $vmName = Get-CloneVmName $cfg $j.name
        $used += $vmName
        $useAlias = [bool]$j.alias -or [int]$j.decoys -gt 0
        Say "job $($j.id): $($j.name) from '$($j.from)', case $($j.case)$(if ($useAlias) { ' +alias' })"
        try {
            $r = Run-Ps 'clone.ps1' @('-Restore', $j.name, '-Label', $j.from) $null
            if ($r.Code -ne 0) { throw "restore failed: $($r.Out)" }
            # as case.ps1 does: the profile in vm.json is the truth for the disk limit, not the checkpoint
            $pn = Get-LabVmProfileName (Get-VM -Name $vmName)
            if ($cfg.profiles.$pn) {
                $wantIops = [uint64]$cfg.profiles.$pn.disk_iops
                $haveIops = [uint64](@(Get-VMHardDiskDrive -VMName $vmName | ForEach-Object { $_.MaximumIOPS }) | Measure-Object -Maximum).Maximum
                if ($haveIops -ne $wantIops) { Get-VMHardDiskDrive -VMName $vmName | Set-VMHardDiskDrive -MaximumIOPS $wantIops }
            }
            $r = Run-Ps 'clone.ps1' @('-Start', $j.name) $null
            if ($r.Code -ne 0) { throw "start failed: $($r.Out)" }
            if ([int]$j.idle_min -gt 0) {
                Say "job $($j.id): the clone is left on for $([int]$j.idle_min) min before the incident"
                Start-Sleep -Seconds ([int]$j.idle_min * 60)
            }
            # the incident; without -From the clone is left running as the incident left it
            $ca = @('-Name', $j.name, '-Scenario', $j.case)
            if ($j.open) { $ca += @('-Open', (@($j.open) -join ',')) }
            if ($j.alias) { $ca += @('-Alias', "$($j.alias)") }
            if ([int]$j.decoys -gt 0) { $ca += @('-Decoys', "$([int]$j.decoys)") }
            $r = Run-Ps 'case.ps1' $ca (Join-Path $logDir "$($j.id).case.txt")
            $caseRoot = Join-Path (Join-Path $cfg.root 'cases') ("$($j.name)-$($j.case)" + $(if ($useAlias) { '+alias' } else { '' }))
            $caseDir = Get-ChildItem $caseRoot -Directory -ErrorAction SilentlyContinue | Sort-Object Name | Select-Object -Last 1
            if ($r.Code -ne 0 -or -not $caseDir) {
                Say "job $($j.id): the incident did not happen as planned (case.ps1 exit $($r.Code)) - no agent run"
                Set-Content -Path $doneFile -Value "not a case: case.ps1 exit $($r.Code); $(if ($caseDir) { $caseDir.FullName })" -Encoding UTF8
                continue
            }
            Say "job $($j.id): incident made, case folder $($caseDir.FullName)"
            $first = $true
            $tells = switch ($TellTarget) { 'no' { @($false) } 'yes' { @($true) } default { @($false, $true) } }
            foreach ($tell in $tells) {
                foreach ($m in $modelList) {
                    $pa = @((Join-Path $repo $(if ($Runner -eq 'claude-code') { 'eval\cc_posthoc.py' } else { 'eval\agent_posthoc.py' })), '--name', $j.name, '--case-dir', $caseDir.FullName, '--model', $m, '--phase', $Phase, '--max-calls', "$MaxCalls")
                    if ($Root) { $pa += @('--root', $Root) }
                    if ($tell) { $pa += '--tell-target' }
                    if ($j.live -and $Runner -eq 'claude-code') { $pa += '--live' }
                    if (-not $first) { $pa += '--no-prepare' }
                    $first = $false
                    $env:PYTHONIOENCODING = 'utf-8'
                    $o = & $python @pa 2>&1 | Out-String
                    $tag = "$($m -replace 'claude-', '')$(if ($tell) { '.told' })"
                    Set-Content -Path (Join-Path $logDir "$($j.id).$tag.txt") -Value $o -Encoding UTF8
                    $last = @($o -split "`n" | Where-Object { $_ -match '\S' } | Select-Object -Last 2) -join ' | '
                    Say "job $($j.id): $m$(if ($tell) { ' (program named)' }) exit $LASTEXITCODE - $($last.Trim())"
                    if ($LASTEXITCODE -eq 4) { throw 'the budget phase has reached its limit' }
                }
            }
            Set-Content -Path $doneFile -Value "agent runs made: $($modelList -join ', '); case $($caseDir.FullName)" -Encoding UTF8
        } catch {
            Say "job $($j.id): FAILED - $($_.Exception.Message)"
            if ("$($_.Exception.Message)" -match 'budget') { break }
        } finally {
            $r = Run-Ps 'clone.ps1' @('-Restore', $j.name, '-Label', $j.from) $null
            if ($r.Code -ne 0) { Say "WARNING: could not put $vmName back to '$($j.from)': $($r.Out)" }
        }
    }
} finally {
    foreach ($v in ($used | Select-Object -Unique)) {
        $vm = Get-VM -Name $v -ErrorAction SilentlyContinue
        if ($vm -and $vm.State -ne 'Off') { Stop-VM -Name $v -TurnOff -Force -ErrorAction SilentlyContinue; Say "$v turned off" }
    }
    Say 'agent session end'
}
