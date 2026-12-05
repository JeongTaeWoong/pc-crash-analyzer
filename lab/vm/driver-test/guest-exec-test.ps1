# Runs INSIDE the lab guest, elevated (guest.ps1 -RunFile ... -Desktop), starting from checkpoint drvtest-v1
# (ROOT\PCATEST with driver 1.0, lab certificate trusted). ASCII only. Tests ce-exec levels 2-3 on the test device (2026-12-05).
#   T2 Lv3 without approval            -> needs_approval, nothing changes
#   T3 driver update that makes things worse -> executor restores 1.0 by itself, checks again
#   T4 a person updates to 2.0, the app crashes -> engine's step "driver_rollback" with approval -> 1.0, check passes
#   T5 ce-exec restore of T4            -> back to the state before T4 (2.0)
#   T6 executor killed in the middle    -> ce-exec restore from the restore point brings 2.0 back
#   T7 Lv4 refusals on the guest's real devices (plan only)
param([string]$Kit = 'C:\lab\driver-test')
$ErrorActionPreference = 'Continue'
$ce = Join-Path $Kit 'ce-exec\ce-exec.exe'
$app = Join-Path $Kit 'PcaDeviceApp.exe'
$snap = Join-Path $Kit 'snapshot-driver-update.json'
$work = 'C:\lab\ce-test'
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $work | Out-Null

function Dev {
    $d = Get-PnpDevice -PresentOnly -Class System | Where-Object { $_.FriendlyName -eq 'PCA Test Device' } | Select-Object -First 1
    if (-not $d) { return 'device: none' }
    $v = (Get-PnpDeviceProperty -InstanceId $d.InstanceId -KeyName DEVPKEY_Device_DriverVersion).Data
    $i = (Get-PnpDeviceProperty -InstanceId $d.InstanceId -KeyName DEVPKEY_Device_DriverInfPath).Data
    $p = (Get-PnpDeviceProperty -InstanceId $d.InstanceId -KeyName DEVPKEY_Device_ProblemCode).Data
    "device: $v $i problem=$p"
}
function AppRun { $p = Start-Process $app -Wait -PassThru -WindowStyle Hidden; "app exit=0x{0:X}" -f $p.ExitCode }
function CE([string[]]$a) {
    $out = & $ce @a 2>&1 | Out-String
    try { $j = $out | ConvertFrom-Json } catch { return "ce-exec: unparsed output: $out" }
    $s = "outcome=$($j.outcome) verification=$($j.verification) restored=$($j.restored) restore_check=$($j.restore_check) risk=$($j.risk_verdict)"
    if ($j.changes) { $s += " | changes: " + ($j.changes -join '; ') }
    if ($j.verify_details) { $s += " | details: " + ($j.verify_details -join '; ') }
    $s + " | reason: " + $j.reason
}
function Approve([string]$diag, [int]$step, [string]$file) {
    $d = Get-Content $diag -Raw -Encoding UTF8 | ConvertFrom-Json
    $st = $d.plan.steps[$step]
    $o = [ordered]@{ automation = $st.action.automation; check_id = $st.check_id; diagnosis_sha256 = (Get-FileHash $diag -Algorithm SHA256).Hash
                     approved_at = (Get-Date).ToString('o'); approved_by = 'user'; statement = 'lab test: risk read, run approved' }
    [IO.File]::WriteAllText($file, ($o | ConvertTo-Json))
}

# synthetic diagnosis for the update case: the engine has no "update this driver" step - a person picks the vendor package
$diagUpdate = Join-Path $work 'diag-update.json'
$upd = @{ weak_evidence = $false; plan = @{ steps = @(@{ check_id = 'driver_update_test@other_driver:pca_test_device'; label = 'driver update (lab)'
          action = @{ action_id = 'a_driver_update'; automation = "driver_update:PCA Test Device:$Kit\pkg\v2\pcatest.inf"; execution = 'confirm'; label = 'update device driver' } }) } }
[IO.File]::WriteAllText($diagUpdate, ($upd | ConvertTo-Json -Depth 6))
$diagEngine = Join-Path $Kit 'diag-driver.json'     # made by crash_engine from snapshot-driver-update.json on the host

"== T0 start"; Dev; AppRun
"== T2 Lv3 without approval"
CE @('run', '--diagnosis', $diagUpdate, '--snapshot', $snap, '--level', '3', '--yes', '--out', "$work\t2"); Dev

"== T3 update to 2.0 with approval, check = the app -> worse -> restore by itself"
Approve $diagUpdate 0 "$work\t3-approval.json"
$t = Get-Date
CE @('run', '--diagnosis', $diagUpdate, '--snapshot', $snap, '--level', '3', '--approval', "$work\t3-approval.json", '--verify-command', $app, '--watch-sec', '10', '--out', "$work\t3")
"  took {0:N1}s" -f ((Get-Date) - $t).TotalSeconds; Dev; AppRun
"  log: " + ((Get-Content "$work\t3\actions.log.jsonl" | ForEach-Object { ($_ | ConvertFrom-Json).what }) -join ' > ')

"== T4 person updates to 2.0 -> app crashes -> engine step 2 (driver_rollback) planned, approved, run"
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $Kit 'guest-setup.ps1') -Step update -Kit $Kit | Out-Null; Dev; AppRun
"  plan: " + (CE @('plan', '--diagnosis', $diagEngine, '--snapshot', $snap, '--step', '2', '--level', '3'))
Approve $diagEngine 2 "$work\t4-approval.json"
CE @('run', '--diagnosis', $diagEngine, '--snapshot', $snap, '--step', '2', '--level', '3', '--approval', "$work\t4-approval.json", '--verify-command', $app, '--watch-sec', '10', '--out', "$work\t4")
Dev; AppRun

"== T5 ce-exec restore of T4 (undo the rollback)"
CE @('restore', '--out', "$work\t4"); Dev; AppRun
"  restore again (must change nothing): " + (CE @('restore', '--out', "$work\t4")); Dev

"== T6 rollback, executor killed while it watches -> restore from the restore point"
Approve $diagEngine 2 "$work\t6-approval.json"
$p = Start-Process $ce -ArgumentList @('run', '--diagnosis', $diagEngine, '--snapshot', $snap, '--step', '2', '--level', '3', '--approval', "$work\t6-approval.json", '--watch-sec', '120', '--out', "$work\t6") -PassThru -WindowStyle Hidden
for ($i = 0; $i -lt 60; $i++) { Start-Sleep -Seconds 1; if ((Test-Path "$work\t6\actions.log.jsonl") -and (Select-String -Path "$work\t6\actions.log.jsonl" -Pattern '"what":"changed"' -Quiet)) { break } }
Start-Sleep -Seconds 2
Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
"  killed ce-exec after: " + ((Get-Content "$work\t6\actions.log.jsonl" | ForEach-Object { ($_ | ConvertFrom-Json).what }) -join ' > '); Dev
CE @('restore', '--out', "$work\t6"); Dev

"== T7 Lv4 on the guest's real devices (plan only, nothing runs)"
$real = @()
foreach ($cls in 'DiskDrive', 'Display', 'Net', 'Keyboard') {
    $d = Get-PnpDevice -PresentOnly -Class $cls -ErrorAction SilentlyContinue | Where-Object { $_.Status -eq 'OK' } | Select-Object -First 1
    if ($d) { $real += [pscustomobject]@{ cls = $cls; name = $d.FriendlyName } }
}
foreach ($r in $real) {
    $dj = Join-Path $work ("diag-real-" + $r.cls + '.json')
    $o = @{ weak_evidence = $false; plan = @{ steps = @(@{ check_id = 'x'; label = 'x'; action = @{ action_id = 'a_driver_rollback'; automation = "driver_rollback:$($r.name)"; execution = 'confirm'; label = 'x' } }) } }
    [IO.File]::WriteAllText($dj, ($o | ConvertTo-Json -Depth 6))
    "  [$($r.cls)] $($r.name): " + (CE @('plan', '--diagnosis', $dj, '--snapshot', $snap, '--level', '3'))
}
"== display adapters in this guest: " + ((Get-PnpDevice -PresentOnly -Class Display | ForEach-Object { "$($_.FriendlyName) [$($_.Status)]" }) -join ', ')
"== done"
