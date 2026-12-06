# Is a PC really slower for OTHER programs while one program reads and writes the disk at full speed - on a fast disk that
# never gets "busy"? A short measurement in a lab clone (added 2026-12-06). ASCII only.
#
#   powershell -ExecutionPolicy Bypass -File lab\vm\disk-contention-check.ps1 [-Name video1] [-From bundle-video] [-HogSec 150]
#
# Why: engine rule D2 names the program with the most disk I/O only when the disk was saturated (busy 80 % of the window
# or 30 s at 90 %). On 2026-12-06 a disk hog on the video clone moved 1.6 GB/s while the disk counter showed 23 % busy,
# so the rule did not fire. Condition (c) was added the same day. What nobody had measured: does such a hog slow down
# anything else? This script times two things another program would do - write a 256 MB file through to the disk, and
# 300 small 4 KB writes each flushed to the disk - three times with nothing running, three times while the lab's fault
# program runs its 'disk' mode, three times after it has ended. The disk's own busy % (100 - % Idle Time, what the
# collector records) is read before every trial.
#
# Reading it: one clone on one host, a virtual disk on the host's SSD - the ratio says whether the effect exists there,
# not how large it is on a real NVMe drive. vm.json's rule for timing in a VM holds: no other VM may run.
# Lab code: the clone is put back to its checkpoint afterwards. Nothing here is collector or product code.
param(
    [string]$Name = 'video1',
    [string]$From = 'bundle-video',
    [int]$HogSec = 150,
    [int]$HogFileMb = 1024,
    [string]$Root
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'VmLib.ps1')
$cfg = Get-VmConfig $Root
Assert-HyperV
Assert-NoLabSession
$vmName = Get-CloneVmName $cfg $Name
$others = @(Get-LabVms $cfg | Where-Object { $_.State -ne 'Off' -and $_.Name -ne $vmName })
if ($others.Count) { throw "Other lab VMs are running ($(($others | ForEach-Object { $_.Name }) -join ', ')): a timing measurement needs the host to itself." }
$payload = Join-Path (Join-Path $cfg.root 'payload') 'case-payload.zip'
if (-not (Test-Path $payload)) { throw 'The payload is not built. Run: lab\vm\payload.ps1' }
$outDir = Join-Path $cfg.root 'spikes'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$stamp = (Get-Date).ToString('yyyyMMdd-HHmmss')
function Run-Clone([string[]]$a) {
    $all = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $PSScriptRoot 'clone.ps1')) + $a
    if ($Root) { $all += @('-Root', $Root) }
    $o = & powershell.exe @all 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) { throw "clone.ps1 $($a -join ' ') failed: $($o.Trim())" }
}
$session = $null
try {
    Run-Clone @('-Restore', $Name, '-Label', $From)
    # as case.ps1 and agent-session.ps1 do: the profile in vm.json is the truth for the disk limit, not the checkpoint
    $pn = Get-LabVmProfileName (Get-VM -Name $vmName)
    if ($cfg.profiles.$pn) {
        $wantIops = [uint64]$cfg.profiles.$pn.disk_iops
        $haveIops = [uint64](@(Get-VMHardDiskDrive -VMName $vmName | ForEach-Object { $_.MaximumIOPS }) | Measure-Object -Maximum).Maximum
        if ($haveIops -ne $wantIops) { Get-VMHardDiskDrive -VMName $vmName | Set-VMHardDiskDrive -MaximumIOPS $wantIops }
    }
    Run-Clone @('-Start', $Name)
    if (-not (Wait-GuestDesktop $cfg $Name 420)) { throw 'the guest desktop did not come up' }
    Write-Host 'desktop is up; waiting 240 s for the clone to settle after boot...'
    Start-Sleep -Seconds 240
    $session = New-GuestSession $cfg $Name
    Invoke-Command -Session $session -ScriptBlock { New-Item -ItemType Directory -Force -Path 'C:\lab\case' | Out-Null }
    Copy-Item -ToSession $session -Path $payload -Destination 'C:\lab\case\payload.zip' -Force
    Invoke-Command -Session $session -ScriptBlock { Expand-Archive -Path 'C:\lab\case\payload.zip' -DestinationPath 'C:\lab' -Force; Remove-Item 'C:\lab\case\payload.zip' -Force }
    $rows = Invoke-Command -Session $session -ArgumentList $HogSec, $HogFileMb -ScriptBlock {
        param($hogSec, $hogMb)
        $ErrorActionPreference = 'Stop'
        function Get-Busy {
            # the same counter the collector reads: 100 - % Idle Time, here over 5 one-second samples
            try {
                $s = (Get-Counter '\PhysicalDisk(_Total)\% Idle Time' -SampleInterval 1 -MaxSamples 5 -ErrorAction Stop).CounterSamples | ForEach-Object { $_.CookedValue }
                return [math]::Round(100 - ($s | Measure-Object -Average).Average, 1)
            } catch { return $null }
        }
        function Probe([string]$phase, [int]$trial) {
            $busy = Get-Busy
            $buf = New-Object byte[] (1MB)
            (New-Object Random 7).NextBytes($buf)
            $p = Join-Path $env:TEMP 'pca_probe.tmp'
            $sw = [Diagnostics.Stopwatch]::StartNew()
            $fs = New-Object IO.FileStream($p, [IO.FileMode]::Create, [IO.FileAccess]::Write, [IO.FileShare]::None, (1MB), [IO.FileOptions]::WriteThrough)
            try { for ($i = 0; $i -lt 256; $i++) { $fs.Write($buf, 0, $buf.Length) } } finally { $fs.Dispose() }
            $seqMs = $sw.Elapsed.TotalMilliseconds
            $small = New-Object byte[] 4096
            $rnd = New-Object Random 11
            $lat = New-Object 'System.Collections.Generic.List[double]'
            $fs = New-Object IO.FileStream($p, [IO.FileMode]::Open, [IO.FileAccess]::Write, [IO.FileShare]::None, 4096, [IO.FileOptions]::WriteThrough)
            try {
                for ($i = 0; $i -lt 300; $i++) {
                    $fs.Position = [long]$rnd.Next(0, 65535) * 4096
                    $t = [Diagnostics.Stopwatch]::StartNew()
                    $fs.Write($small, 0, 4096)
                    $fs.Flush($true)
                    $lat.Add($t.Elapsed.TotalMilliseconds)
                }
            } finally { $fs.Dispose() }
            Remove-Item $p -Force -ErrorAction SilentlyContinue
            $sorted = @($lat | Sort-Object)
            [pscustomobject]@{
                phase = $phase; trial = $trial; disk_busy_pct_before = $busy
                seq_write_256mb_ms = [math]::Round($seqMs); seq_write_mbps = [math]::Round(256 / ($seqMs / 1000), 1)
                small_write_ms_median = [math]::Round($sorted[[int]($sorted.Count / 2)], 2); small_write_ms_p95 = [math]::Round($sorted[[int]($sorted.Count * 0.95)], 2)
            }
        }
        $out = @()
        foreach ($i in 1..3) { $out += Probe 'idle-before' $i }
        $hog = Start-Process -FilePath 'C:\lab\faultlab\FaultLab.exe' -ArgumentList @('disk', "$hogSec", "$hogMb") -WorkingDirectory 'C:\lab\faultlab' -WindowStyle Hidden -PassThru
        Start-Sleep -Seconds 15
        foreach ($i in 1..3) {
            $alive = -not $hog.HasExited
            $r = Probe 'hog-running' $i
            $r | Add-Member -NotePropertyName hog_alive_before -NotePropertyValue $alive
            $r | Add-Member -NotePropertyName hog_alive_after -NotePropertyValue (-not $hog.HasExited)
            $out += $r
        }
        if (-not $hog.HasExited) { $hog.WaitForExit(($hogSec + 60) * 1000) | Out-Null }
        Start-Sleep -Seconds 20
        foreach ($i in 1..3) { $out += Probe 'idle-after' $i }
        $out
    }
    $rows = @($rows | Select-Object phase, trial, disk_busy_pct_before, seq_write_256mb_ms, seq_write_mbps, small_write_ms_median, small_write_ms_p95, hog_alive_before, hog_alive_after)
    $file = Join-Path $outDir "disk-contention-$stamp.json"
    [ordered]@{ clone = $Name; checkpoint = $From; hog_seconds = $HogSec; hog_file_mb = $HogFileMb; measured_at = $stamp; rows = $rows } | ConvertTo-Json -Depth 5 | Set-Content -Path $file -Encoding UTF8
    $rows | Format-Table -AutoSize | Out-String | Write-Host
    Write-Host "saved: $file"
} finally {
    if ($session) { Remove-PSSession $session -ErrorAction SilentlyContinue }
    try { Run-Clone @('-Restore', $Name, '-Label', $From) } catch { Write-Host "WARNING: $($_.Exception.Message)" }
    $vm = Get-VM -Name $vmName -ErrorAction SilentlyContinue
    if ($vm -and $vm.State -ne 'Off') { Stop-VM -Name $vmName -TurnOff -Force -ErrorAction SilentlyContinue }
}
