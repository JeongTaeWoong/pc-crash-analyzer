# Starts the fault program of a finished alias case AGAIN in the running guest and leaves it running, so that an
# investigator can look at the PC WHILE the slow-down goes on (added 2026-12-06). ASCII only.
#
#   powershell -ExecutionPolicy Bypass -File lab\vm\live-fault.ps1 -Name design1 -CaseDir <case folder> [-Seconds 1200]
#   powershell -ExecutionPolicy Bypass -File lab\vm\live-fault.ps1 -Name design1 -CaseDir <case folder> -Check
#
# Why: in the three-way comparison (lab\vm\plans\agent-3.json) Claude Code looked at the guest one or two minutes AFTER
# the incident, when the program that had used the CPU, the memory or the disk had already ended - and found none of
# the slow-downs. The obvious question is what it finds when the person asks while the PC is still slow. This script
# makes that state: the same program, the same kind of load, running for -Seconds from now.
#
# Only the load modes that keep going for a given time: cpu (all cores), disk (write and read a file over and over),
# leak (memory taken at once and held - scenario mem-pressure; the slow leak of mem-leak-* is filled at once here too).
# The program is started the way case.ps1 starts it: on the guest's desktop, without arguments, its task in task.cfg
# next to it. task.cfg and C:\lab are removed again right after the start, so what is left in the guest is a running
# program under its ordinary name - nothing that says what it was told to do.
# -Check only reports whether that program is running (used before and after the investigation).
# Lab code: runs only in a throw-away clone that is put back to its checkpoint afterwards. Nothing here is collector or
# product code.
param(
    [Parameter(Mandatory = $true)][string]$Name,
    [Parameter(Mandatory = $true)][string]$CaseDir,
    [int]$Seconds = 1200,
    [switch]$Check,
    [string]$Root
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
. (Join-Path $PSScriptRoot 'VmLib.ps1')
$cfg = Get-VmConfig $Root
$vmName = Get-CloneVmName $cfg $Name
if ((Get-VM -Name $vmName -ErrorAction Stop).State -ne 'Running') { Write-Output "LIVE_ERROR: $vmName is not running"; exit 2 }
$scnFile = Join-Path $CaseDir 'scenario.json'
if (-not (Test-Path $scnFile)) { Write-Output "LIVE_ERROR: no scenario.json in $CaseDir"; exit 2 }
$scn = Get-Content $scnFile -Raw -Encoding UTF8 | ConvertFrom-Json
if (-not $scn.alias -or -not $scn.alias.id) { Write-Output 'LIVE_ERROR: the case was not run with an alias program'; exit 2 }
$alias = @((Get-Content (Join-Path $PSScriptRoot 'aliases.json') -Raw -Encoding UTF8 | ConvertFrom-Json).aliases) | Where-Object { $_.id -eq $scn.alias.id } | Select-Object -First 1
if (-not $alias) { Write-Output "LIVE_ERROR: unknown alias '$($scn.alias.id)'"; exit 2 }
$bs = [string][char]92
$dir = 'C:\Program Files\' + ($alias.dir -replace '/', $bs)
$exe = $dir + $bs + "$($alias.exe).exe"
$procName = "$($alias.exe)"

$session = New-GuestSession $cfg $Name
try {
    if ($Check) {
        $r = Invoke-Command -Session $session -ArgumentList $procName -ScriptBlock {
            param($n)
            $p = @(Get-Process -Name $n -ErrorAction SilentlyContinue)
            [pscustomobject]@{ alive = ($p.Count -gt 0); processes = $p.Count; private_mb = $(if ($p.Count) { [int](($p | Measure-Object -Property PrivateMemorySize64 -Sum).Sum / 1MB) } else { 0 }) }
        }
        Write-Output ("LIVE_CHECK " + (ConvertTo-Json ([pscustomobject]@{ program = "$procName.exe"; alive = [bool]$r.alive; processes = [int]$r.processes; private_mb = [int]$r.private_mb }) -Compress))
        exit 0
    }
    $mode = "$($scn.fault.mode)"
    $old = @($scn.fault.args)
    $run = $null
    if ($mode -eq 'cpu') { $run = "cpu $Seconds" }
    elseif ($mode -eq 'disk') { $run = "disk $Seconds $([int]$old[1])" }
    elseif ($mode -eq 'leak') { $run = "leak $([int]$old[0]) $Seconds" }
    if (-not $run) { Write-Output "LIVE_ERROR: fault mode '$mode' does not keep going for a given time"; exit 2 }
    $lines = @("run=$run", "title=$($alias.title)", "host=$($alias.host)", "plugin=$($alias.plugin)", 'partner=')
    $have = Invoke-Command -Session $session -ArgumentList $exe, $procName, $lines -ScriptBlock {
        param($exe, $n, $lines)
        if (-not (Test-Path $exe)) { return $false }
        Get-Process -Name $n -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
        [IO.File]::WriteAllLines((Join-Path (Split-Path $exe -Parent) 'task.cfg'), [string[]]$lines, (New-Object Text.UTF8Encoding($false)))
        return $true
    }
    if (-not $have) { Write-Output "LIVE_ERROR: $exe is not in the guest"; exit 2 }
    # on the desktop, as case.ps1 does (a scheduled task of the logged-on user); the window is hidden so that no console
    # window with the program's own progress lines sits on the screen
    $script = "Start-Process -FilePath '$exe' -WorkingDirectory '$dir' -WindowStyle Hidden"
    $r = Invoke-GuestDesktop $session $script 90
    Start-Sleep -Seconds 6
    $st = Invoke-Command -Session $session -ArgumentList $exe, $procName -ScriptBlock {
        param($exe, $n)
        Remove-Item (Join-Path (Split-Path $exe -Parent) 'task.cfg') -Force -ErrorAction SilentlyContinue
        if (Test-Path 'C:\lab') { Remove-Item 'C:\lab' -Recurse -Force -ErrorAction SilentlyContinue }
        $p = @(Get-Process -Name $n -ErrorAction SilentlyContinue)
        [pscustomobject]@{ alive = ($p.Count -gt 0); lab = (Test-Path 'C:\lab'); cfg = (Test-Path (Join-Path (Split-Path $exe -Parent) 'task.cfg')) }
    }
    Write-Output ("LIVE_STARTED " + (ConvertTo-Json ([pscustomobject]@{ program = "$procName.exe"; mode = $mode; seconds = $Seconds; alive = [bool]$st.alive; lab_folder_left = [bool]$st.lab; task_file_left = [bool]$st.cfg; start_exit = $r.ExitCode }) -Compress))
} finally {
    Remove-PSSession $session
}
