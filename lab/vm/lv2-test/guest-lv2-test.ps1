# Runs INSIDE the lab guest, elevated, in the desktop session (guest.ps1 -RunFile ... -Desktop). ASCII only. 2026-12-10.
#
# ce-exec level 2 (settings change) run for real on harmless lab targets, each action ONCE:
#   state before -> ce-exec plan -> ce-exec run --level 2 --yes -> state after -> ce-exec restore -> state again (must equal "before")
#   T1 stop_service          PcaLabSvc (a service that does nothing, registered in this guest only)
#   T2 service_start_type    PcaLabSvc auto -> disabled
#   T3 firewall_allow        PcaLabApp.exe (a program that only waits)
#   T4 av_exclude            Microsoft Defender : PcaLabApp.exe
#   T5 level 2 "worse -> restores by itself": stop_service with a check that fails while the service is stopped
#   T6 refusals: every one is a real "run --level 2 --yes" (or level 1 for stop_process) and the state is read before and after
#   T7 level 1 "ended it, nothing got better -> starts it again": the PC is kept busy by something else
#   T8 a second restore of T1 changes nothing
# The diagnoses of T1-T5 and T7 are WRITTEN BY THIS SCRIPT (one step each, with the engine's action ids and automation
# templates and the lab targets): the engine only emits these steps for security products it recognises, and the guest has none.
# T6 also feeds three diagnoses the product's engine really made from its example snapshots (engine-diag\).
param([string]$Kit = 'C:\lab\lv2-kit')
$ErrorActionPreference = 'Continue'
try { [Console]::OutputEncoding = New-Object Text.UTF8Encoding($false) } catch { }
$bin = 'C:\lab\lv2'
$work = 'C:\lab\lv2-test'
$svc = 'PcaLabSvc'
$ruleName = 'PCA allow PcaLabApp'
$app = Join-Path $bin 'PcaLabApp.exe'
$check = Join-Path $bin 'PcaLabCheck.exe'
$ceDir = Join-Path $Kit 'ce-exec'
$ce = Join-Path $ceDir 'ce-exec.exe'
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $work, (Join-Path $work 'calls'), (Join-Path $work 'diag'), $bin | Out-Null
$rows = New-Object System.Collections.ArrayList
$refusals = New-Object System.Collections.ArrayList

function ReadText([string]$path) {
    if (-not (Test-Path $path)) { return '' }
    $fs = New-Object IO.FileStream($path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
    try { $sr = New-Object IO.StreamReader($fs, (New-Object Text.UTF8Encoding($false))); return $sr.ReadToEnd() } finally { $fs.Dispose() }
}
# one ce-exec call: stdout to calls\<name>.stdout.json; waits for ce-exec only (not for a program it starts again)
function CE([string]$name, [string[]]$a) {
    $o = Join-Path $work "calls\$name.stdout.json"; $e = Join-Path $work "calls\$name.stderr.txt"
    $t = Get-Date
    $p = Start-Process -FilePath $ce -ArgumentList $a -PassThru -NoNewWindow -RedirectStandardOutput $o -RedirectStandardError $e
    $null = $p.Handle
    if (-not $p.WaitForExit(600000)) { try { $p.Kill() } catch { } }
    $sec = [math]::Round(((Get-Date) - $t).TotalSeconds, 1)
    $j = $null
    try { $j = (ReadText $o) | ConvertFrom-Json } catch { }
    return [pscustomobject]@{ Json = $j; Sec = $sec; Exit = $p.ExitCode; Name = $name }
}
function Sum($c) {
    if (-not $c.Json) { return "ce-exec gave no JSON (exit $($c.Exit)): " + (ReadText (Join-Path $work "calls\$($c.Name).stderr.txt")) }
    $j = $c.Json
    $s = "outcome=$($j.outcome)"
    foreach ($k in 'verification', 'restored', 'restore_check', 'risk_verdict', 'engine_result', 'required_level', 'chosen_level') {
        if ($null -ne $j.$k -and "$($j.$k)" -ne '') { $s += " $k=$($j.$k)" }
    }
    if ($j.changes) { $s += " | changes: " + ($j.changes -join '; ') }
    if ($j.stopped) { $s += " | stopped: " + ($j.stopped -join '; ') }
    if ($j.verify_details) { $s += " | details: " + ($j.verify_details -join '; ') }
    if ($j.restore_errors) { $s += " | restore_errors: " + ($j.restore_errors -join '; ') }
    $s + " | reason: " + $j.reason
}
function LogLine([string]$dir) {
    $f = Join-Path $dir 'actions.log.jsonl'
    if (-not (Test-Path $f)) { return '(no log)' }
    ((ReadText $f) -split "`r?`n" | Where-Object { $_ } | ForEach-Object { ($_ | ConvertFrom-Json).what }) -join ' > '
}
function NewDiag([string]$file, [string]$checkId, [string]$actionId, [string]$automation, [string]$execution, [string]$label) {
    $o = @{ weak_evidence = $false; note = 'written by guest-lv2-test.ps1 (lab): one step, engine action id and automation template, lab target'
            plan = @{ steps = @(@{ check_id = $checkId; label = $label; action = @{ action_id = $actionId; automation = $automation; execution = $execution; label = $label } }) } }
    $p = Join-Path $work "diag\$file"
    [IO.File]::WriteAllText($p, ($o | ConvertTo-Json -Depth 6))
    return $p
}
function StepOf([string]$diagFile, [string]$automationPrefix) {
    $d = (ReadText $diagFile) | ConvertFrom-Json
    for ($i = 0; $i -lt $d.plan.steps.Count; $i++) { if ("$($d.plan.steps[$i].action.automation)".StartsWith($automationPrefix)) { return $i } }
    return -1
}

function SvcState([string]$name = $svc) {
    $s = Get-CimInstance Win32_Service -Filter "Name='$name'" -ErrorAction SilentlyContinue
    if (-not $s) { return "service ${name}: none" }
    $reg = (Get-ItemProperty "HKLM:\SYSTEM\CurrentControlSet\Services\$name" -ErrorAction SilentlyContinue).Start
    "service $name state=$($s.State) start_mode=$($s.StartMode) reg_start=$reg"
}
function FwState {
    $r = @(Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue)
    $d = ($r | Sort-Object { "$($_.Direction)" } | ForEach-Object { "$($_.Direction)/$($_.Action)/enabled=$($_.Enabled)" }) -join ', '
    $all = @(Get-NetFirewallRule -ErrorAction SilentlyContinue).Count
    "firewall rules named '$ruleName'=$($r.Count) [$d] all_rules=$all"
}
function AvState {
    try {
        $p = Get-MpPreference -ErrorAction Stop
        $x = @($p.ExclusionProcess | Where-Object { $_ } | Sort-Object)
        $y = @($p.ExclusionPath | Where-Object { $_ } | Sort-Object)
        "defender ExclusionProcess=$($x.Count) [" + ($x -join '; ') + "] ExclusionPath=$($y.Count) [" + ($y -join '; ') + "]"
    } catch { "defender: Get-MpPreference failed: $($_.Exception.Message)" }
}
function RtpState {
    try { $m = Get-MpComputerStatus -ErrorAction Stop; "defender realtime=$($m.RealTimeProtectionEnabled) antivirus=$($m.AntivirusEnabled) service=$($m.AMServiceEnabled)" }
    catch { "defender: Get-MpComputerStatus failed: $($_.Exception.Message)" }
}
function AppState {
    $p = @(Get-CimInstance Win32_Process -Filter "Name='PcaLabApp.exe'" -ErrorAction SilentlyContinue)
    "PcaLabApp.exe running=$($p.Count) pid=[" + (($p | ForEach-Object { $_.ProcessId }) -join ',') + "] path=[" + (($p | ForEach-Object { $_.ExecutablePath } | Select-Object -Unique) -join ',') + "]"
}

function Test-Change([string]$id, [string]$verb, [string]$target, [string]$diag, [scriptblock]$state) {
    ""
    "== $id  $verb  ($target)"
    $b = & $state; "  before  : $b"
    $pl = CE "$id-plan" @('plan', '--diagnosis', $diag, '--snapshot', $snap, '--level', '2')
    "  plan    : " + (Sum $pl)
    $run = CE "$id-run" @('run', '--diagnosis', $diag, '--snapshot', $snap, '--level', '2', '--yes', '--watch-sec', '6', '--out', (Join-Path $work $id))
    "  run     : " + (Sum $run) + "  ($($run.Sec)s)"
    $a = & $state; "  after   : $a"
    $rs = CE "$id-restore" @('restore', '--out', (Join-Path $work $id))
    "  restore : " + (Sum $rs) + "  ($($rs.Sec)s)"
    $r = & $state; "  restored: $r"
    $changed = ($b -ne $a); $same = ($b -eq $r)
    "  changed_by_run=$changed  restored_equals_before=$same"
    "  log: " + (LogLine (Join-Path $work $id))
    [IO.File]::WriteAllLines((Join-Path $work "$id\states.txt"), @("before  : $b", "after   : $a", "restored: $r", "changed_by_run=$changed", "restored_equals_before=$same"))
    $null = $rows.Add([pscustomobject]@{ id = $id; action = $verb; target = $target; before = $b; after = $a; restored = $r; run_outcome = "$($run.Json.outcome)"
        verification = "$($run.Json.verification)"; restore_outcome = "$($rs.Json.outcome)"; restore_restored = "$($rs.Json.restored)"
        changed_by_run = $changed; restored_equals_before = $same; run_sec = $run.Sec; restore_sec = $rs.Sec })
}
function Test-Refusal([string]$id, [string]$what, [string]$diag, [int]$step, [int]$level, [scriptblock]$state) {
    $b = & $state
    $run = CE "$id-run" @('run', '--diagnosis', $diag, '--snapshot', $snap, '--step', "$step", '--level', "$level", '--yes', '--watch-sec', '2', '--out', (Join-Path $work $id))
    $a = & $state
    $same = ($b -eq $a)
    "  [$id] $what (chosen level $level): " + (Sum $run)
    "       state before: $b"
    "       state after : $a   unchanged=$same"
    $null = $refusals.Add([pscustomobject]@{ id = $id; what = $what; level = $level; outcome = "$($run.Json.outcome)"; risk_verdict = "$($run.Json.risk_verdict)"
        reason = "$($run.Json.reason)"; before = $b; after = $a; unchanged = $same })
}

# ---------------------------------------------------------------- T0 setup
"== T0 setup  " + (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
$os = Get-CimInstance Win32_OperatingSystem
"  guest: $env:COMPUTERNAME  $($os.Caption) $($os.Version)  logical_cpus=$([Environment]::ProcessorCount)  user=$env:USERNAME"
"  elevated: " + (New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
"  session: " + (Get-Process -Id $PID).SessionId
if (-not (Test-Path $ce)) { Expand-Archive -Path (Join-Path $Kit 'ce-exec.zip') -DestinationPath $ceDir -Force }
"  ce-exec.exe sha256 " + (Get-FileHash $ce -Algorithm SHA256).Hash
"  ce-exec.dll sha256 " + (Get-FileHash (Join-Path $ceDir 'ce-exec.dll') -Algorithm SHA256).Hash
Copy-Item (Join-Path $Kit 'PcaLabSvc.exe'), (Join-Path $Kit 'PcaLabApp.exe'), (Join-Path $Kit 'PcaLabCheck.exe') $bin -Force
& sc.exe create $svc binPath= (Join-Path $bin 'PcaLabSvc.exe') start= auto DisplayName= 'PCA Lab Test Service' | Out-Null
& sc.exe start $svc | Out-Null
for ($i = 0; $i -lt 20 -and (Get-Service $svc -ErrorAction SilentlyContinue).Status -ne 'Running'; $i++) { Start-Sleep -Milliseconds 500 }
Start-Process $app | Out-Null
Start-Sleep -Seconds 2
"  " + (SvcState)
"  " + (AppState)
"  " + (FwState)
"  " + (AvState)
"  " + (RtpState)
& $check; "  PcaLabCheck exit=$LASTEXITCODE (0 = the service runs)"

# snapshot: a person marked a crash of the lab program (hand-made, like lab\vm\driver-test\snapshot-driver-update.json)
$snap = Join-Path $work 'diag\snapshot-lab.json'
$now = (Get-Date).ToString('yyyy-MM-ddTHH:mm:sszzz')
$s = [ordered]@{ schema_version = '1.2'; snapshot_id = 'lab-lv2-test'; marked_at = $now; trigger = @{ kind = 'hotkey' }
    host = @{ os = "$($os.Caption) (lab guest try1)"; sensor_support = $false }
    symptom = [ordered]@{ type = 'app_crash'; target_process = 'PcaLabApp.exe'; scope = 'single_app'; started_at = $now }
    processes = @('explorer.exe', 'PcaLabApp.exe'); modules = @(); drivers = @()
    security = @{ realtime_av = @('Microsoft Defender'); firewall_blocks = @(); detections = @() }; change_history = @(); events = @() }
[IO.File]::WriteAllText($snap, ($s | ConvertTo-Json -Depth 6))

$dStop = NewDiag 'd-stop-service.json' 'pause_fin_security@fin_security:pcalabsvc' 'a_finsec_stop' "stop_service:$svc" 'confirm' 'stop the service (lab)'
$dType = NewDiag 'd-start-type.json' 'pause_anticheat@anticheat:pcalabsvc' 'a_anticheat_stop' "service_start_type:${svc}:disabled" 'confirm' 'service start type -> disabled (lab)'
$dFw = NewDiag 'd-firewall.json' 'firewall_allow@security_firewall:pcalabapp' 'a_firewall_allow' 'firewall_allow:PcaLabApp.exe' 'confirm' 'firewall allow rule (lab)'
$dAv = NewDiag 'd-av-exclude.json' 'av_exclude@antivirus:microsoft_defender' 'a_av_exclude' 'av_exclude:Microsoft Defender:PcaLabApp.exe' 'confirm' 'antivirus exclusion (lab)'

# ---------------------------------------------------------------- T1-T4 each level 2 action once
Test-Change 't1-stop-service' 'stop_service' $svc $dStop { SvcState }
Test-Change 't2-start-type' 'service_start_type' "$svc -> disabled" $dType { SvcState }
Test-Change 't3-firewall' 'firewall_allow' 'PcaLabApp.exe' $dFw { FwState }
Test-Change 't4-av-exclude' 'av_exclude' 'Microsoft Defender : PcaLabApp.exe' $dAv { AvState }

# ---------------------------------------------------------------- T5 level 2: worse after the change -> the executor restores by itself
""
"== t5-worse-self-restore  stop_service ($svc) with --verify-command PcaLabCheck.exe (fails while the service is stopped)"
$b = SvcState; "  before  : $b"
$run = CE 't5-run' @('run', '--diagnosis', $dStop, '--snapshot', $snap, '--level', '2', '--yes', '--watch-sec', '6', '--verify-command', $check, '--out', (Join-Path $work 't5-worse-self-restore'))
"  run     : " + (Sum $run) + "  ($($run.Sec)s)"
$a = SvcState; "  after   : $a"
& $check; "  PcaLabCheck exit=$LASTEXITCODE"
"  restored_by_executor_equals_before=$($b -eq $a)"
"  log: " + (LogLine (Join-Path $work 't5-worse-self-restore'))
$t5 = [pscustomobject]@{ before = $b; after = $a; outcome = "$($run.Json.outcome)"; verification = "$($run.Json.verification)"; restored = "$($run.Json.restored)"
    restore_check = "$($run.Json.restore_check)"; equals_before = ($b -eq $a); sec = $run.Sec; log = (LogLine (Join-Path $work 't5-worse-self-restore')) }

# ---------------------------------------------------------------- T6 refusals (real run attempts; the state must not move)
""
"== t6 refusals"
$dWd = NewDiag 'd-ref-windefend-stop.json' 'x@antivirus:windefend' 'a_finsec_stop' 'stop_service:WinDefend' 'confirm' 'stop WinDefend (must be refused)'
$dWdT = NewDiag 'd-ref-windefend-type.json' 'x@antivirus:windefend' 'a_anticheat_stop' 'service_start_type:WinDefend:disabled' 'confirm' 'disable WinDefend (must be refused)'
$winSvc = @('Spooler', 'Themes', 'EventLog') | Where-Object { (Get-Service $_ -ErrorAction SilentlyContinue).Status -eq 'Running' } | Select-Object -First 1
$dWs = NewDiag 'd-ref-windows-service.json' 'x@other_sw:windows' 'a_finsec_stop' "stop_service:$winSvc" 'confirm' 'stop a Windows service (must be refused)'
$dFwW = NewDiag 'd-ref-firewall-windows.json' 'x@security_firewall:powershell' 'a_firewall_allow' 'firewall_allow:powershell.exe' 'confirm' 'firewall rule for a Windows program (must be refused)'
$dAvW = NewDiag 'd-ref-av-windows.json' 'x@antivirus:powershell' 'a_av_exclude' 'av_exclude:Microsoft Defender:powershell.exe' 'confirm' 'exclusion for a Windows program (must be refused)'
$dAvO = NewDiag 'd-ref-av-other.json' 'x@antivirus:ahnlab' 'a_av_exclude' 'av_exclude:AhnLab V3:PcaLabApp.exe' 'confirm' 'exclusion in another antivirus (not implemented)'
$dLs = NewDiag 'd-ref-lsass.json' 'x@other_sw:lsass' 'a_stop_process' 'stop_process:lsass.exe' 'auto' 'end lsass (must be refused)'
$dEx = NewDiag 'd-ref-explorer.json' 'x@other_sw:explorer' 'a_stop_process' 'stop_process:explorer.exe' 'auto' 'end explorer (must be refused)'
Test-Refusal 't6a' 'stop_service:WinDefend' $dWd 0 2 { SvcState 'WinDefend' }
Test-Refusal 't6b' 'service_start_type:WinDefend:disabled' $dWdT 0 2 { SvcState 'WinDefend' }
Test-Refusal 't6c' "stop_service:$winSvc (a Windows service that is not on the named list)" $dWs 0 2 { SvcState $winSvc }
Test-Refusal 't6d' 'firewall_allow:powershell.exe (a Windows program)' $dFwW 0 2 { "rules named 'PCA allow powershell'=" + @(Get-NetFirewallRule -DisplayName 'PCA allow powershell' -ErrorAction SilentlyContinue).Count }
Test-Refusal 't6e' 'av_exclude:Microsoft Defender:powershell.exe (a Windows program)' $dAvW 0 2 { AvState }
Test-Refusal 't6f' 'av_exclude:AhnLab V3:PcaLabApp.exe (another antivirus)' $dAvO 0 2 { AvState }
Test-Refusal 't6g' "stop_service:$svc with chosen level 1 (needs level 2)" $dStop 0 1 { SvcState }
Test-Refusal 't6h' 'stop_process:lsass.exe' $dLs 0 1 { "lsass pid=" + ((Get-Process lsass -ErrorAction SilentlyContinue | ForEach-Object { $_.Id }) -join ',') }
Test-Refusal 't6i' 'stop_process:explorer.exe' $dEx 0 1 { "explorer pid=" + ((Get-Process explorer -ErrorAction SilentlyContinue | ForEach-Object { $_.Id }) -join ',') }
# diagnoses the product's engine really made (example snapshots); the products they name are not in this guest
$e3 = Join-Path $Kit 'engine-diag\s3_av_launch_fail.diag.json'; $i3 = StepOf $e3 'av_realtime:Microsoft Defender'
$e2 = Join-Path $Kit 'engine-diag\s2_finsec_input_loss.diag.json'; $i2 = StepOf $e2 'stop_service:'
$e1 = Join-Path $Kit 'engine-diag\s1_anticheat_crash.diag.json'; $i1 = StepOf $e1 'service_start_type:'
"  engine diagnoses: s3 step $i3 (av_realtime Defender), s2 step $i2 (stop_service), s1 step $i1 (service_start_type)"
if ($i3 -ge 0) { Test-Refusal 't6j' 'ENGINE diagnosis s3: av_realtime:Microsoft Defender:pause:600 (turning real-time protection off)' $e3 $i3 2 { RtpState } }
if ($i2 -ge 0) { Test-Refusal 't6k' 'ENGINE diagnosis s2: stop_service:nxkeyfilt.sys (product not in this guest)' $e2 $i2 2 { SvcState 'nxkeyfilt' } }
if ($i1 -ge 0) { Test-Refusal 't6l' 'ENGINE diagnosis s1: service_start_type:vgk.sys:disabled (product not in this guest)' $e1 $i1 2 { SvcState 'vgk' } }

# ---------------------------------------------------------------- T7 level 1: ended it, the PC stayed busy -> starts it again
""
"== t7-lv1-not-better-restart  stop_process:PcaLabApp.exe while something else keeps the CPU busy (symptom: slow)"
$snapSlow = Join-Path $work 'diag\snapshot-lab-slow.json'
$s2 = [ordered]@{ schema_version = '1.2'; snapshot_id = 'lab-lv1-slow'; marked_at = $now; trigger = @{ kind = 'hotkey' }
    host = @{ os = "$($os.Caption) (lab guest try1)"; sensor_support = $false }
    symptom = [ordered]@{ type = 'slow'; scope = 'system'; started_at = $now }
    processes = @('explorer.exe', 'PcaLabApp.exe'); modules = @(); drivers = @()
    security = @{ realtime_av = @('Microsoft Defender'); firewall_blocks = @(); detections = @() }; change_history = @(); events = @() }
[IO.File]::WriteAllText($snapSlow, ($s2 | ConvertTo-Json -Depth 6))
$dSp = NewDiag 'd-lv1-stop-process.json' 'stop_suspect@other_sw:pcalabapp' 'a_stop_process' 'stop_process:PcaLabApp.exe' 'auto' 'end the suspected program (lab)'
$hogs = @()
for ($i = 0; $i -lt [Environment]::ProcessorCount; $i++) { $hogs += Start-Process powershell.exe -ArgumentList '-NoProfile', '-Command', 'while ($true) { }' -WindowStyle Hidden -PassThru }
Start-Sleep -Seconds 6
$b = AppState; "  before  : $b"
$run = CE 't7-run' @('run', '--diagnosis', $dSp, '--snapshot', $snapSlow, '--level', '1', '--out', (Join-Path $work 't7-lv1-not-better-restart'))
"  run     : " + (Sum $run) + "  ($($run.Sec)s)"
Start-Sleep -Seconds 2
$a = AppState; "  after   : $a"
$hogs | ForEach-Object { Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue }
"  log: " + (LogLine (Join-Path $work 't7-lv1-not-better-restart'))
$pb = @(([regex]::Match($b, 'pid=\[([^\]]*)\]')).Groups[1].Value); $pa = @(([regex]::Match($a, 'pid=\[([^\]]*)\]')).Groups[1].Value)
$t7 = [pscustomobject]@{ before = $b; after = $a; outcome = "$($run.Json.outcome)"; verification = "$($run.Json.verification)"; restored = "$($run.Json.restored)"
    engine_result = "$($run.Json.engine_result)"; running_again = ($a -match 'running=1'); new_pid = ("$pb" -ne "$pa"); sec = $run.Sec; log = (LogLine (Join-Path $work 't7-lv1-not-better-restart')) }
"  running_again=$($t7.running_again)  new_pid=$($t7.new_pid)"

# ---------------------------------------------------------------- T8 a second restore changes nothing
""
"== t8 second restore of t1 (must change nothing)"
$b = SvcState
$rs = CE 't8-restore-again' @('restore', '--out', (Join-Path $work 't1-stop-service'))
$a = SvcState
"  restore : " + (Sum $rs)
"  before: $b"
"  after : $a   unchanged=$($b -eq $a)"

# ---------------------------------------------------------------- summary
""
"== summary"
$rows | ForEach-Object { "  $($_.id): run=$($_.run_outcome)/$($_.verification) changed_by_run=$($_.changed_by_run) restore=$($_.restore_outcome)/restored=$($_.restore_restored) restored_equals_before=$($_.restored_equals_before) run=$($_.run_sec)s restore=$($_.restore_sec)s" }
"  level 2 restore: $(@($rows | Where-Object { $_.changed_by_run -and $_.restored_equals_before }).Count) of $($rows.Count) changed and came back to the state before"
"  refusals: $(@($refusals | Where-Object { $_.unchanged -and $_.outcome -ne 'executed' }).Count) of $($refusals.Count) not executed and state unchanged"
"  final: " + (SvcState) + " | " + (FwState) + " | " + (AvState) + " | " + (AppState)
$sum = [ordered]@{ finished_at = (Get-Date).ToString('o'); guest = $env:COMPUTERNAME; os = "$($os.Caption) $($os.Version)"
    ce_exec_sha256 = (Get-FileHash $ce -Algorithm SHA256).Hash; ce_exec_dll_sha256 = (Get-FileHash (Join-Path $ceDir 'ce-exec.dll') -Algorithm SHA256).Hash
    changes = $rows; worse_self_restore = $t5; refusals = $refusals; lv1_not_better_restart = $t7
    second_restore = [ordered]@{ outcome = "$($rs.Json.outcome)"; unchanged = ($b -eq $a) } }
[IO.File]::WriteAllText((Join-Path $work 'summary.json'), ($sum | ConvertTo-Json -Depth 6))
"== done  " + (Get-Date).ToString('HH:mm:ss')
