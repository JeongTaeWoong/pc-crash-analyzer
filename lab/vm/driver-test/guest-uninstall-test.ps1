# Runs INSIDE the lab guest, elevated, after guest-exec-test.ps1 (same kit). ASCII only. ce-exec Lv3 uninstall (2026-12-05).
#   U1 install Node.js 22.6.0 (official MSI, checksum checked on the host)
#   U2 uninstall with approval, check = "node --version" -> fails after removal -> executor reinstalls from its MSI copy, checks again
#   U3 uninstall with a check that passes -> kept removed; then ce-exec restore -> installed again
#   U4 Lv4: a Microsoft component is refused (plan only)
param([string]$Kit = 'C:\lab\driver-test')
$ErrorActionPreference = 'Continue'
$ce = Join-Path $Kit 'ce-exec\ce-exec.exe'
$snap = Join-Path $Kit 'snapshot-driver-update.json'
$work = 'C:\lab\ce-test-u'
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $work | Out-Null
function Node { $e = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -eq 'Node.js' }
    if ($e) { "Node.js $($e.DisplayVersion) installed, node.exe present=" + (Test-Path 'C:\Program Files\nodejs\node.exe') } else { 'Node.js not installed' } }
function CE([string[]]$a) {
    $out = & $ce @a 2>&1 | Out-String
    try { $j = $out | ConvertFrom-Json } catch { return "ce-exec: unparsed output" }
    "outcome=$($j.outcome) verification=$($j.verification) restored=$($j.restored) restore_check=$($j.restore_check) risk=$($j.risk_verdict) changes=$($j.changes -join '; ')"
}
function Diag([string]$name, [string]$automation) {
    $f = Join-Path $work "diag-$name.json"
    $o = @{ weak_evidence = $false; plan = @{ steps = @(@{ check_id = "uninstall_test@other_sw:$name"; label = 'uninstall (lab)'; action = @{ action_id = 'a_uninstall'; automation = $automation; execution = 'confirm'; label = 'uninstall program' } }) } }
    [IO.File]::WriteAllText($f, ($o | ConvertTo-Json -Depth 6)); $f
}
function Approve([string]$diag, [string]$file) {
    $st = (Get-Content $diag -Raw | ConvertFrom-Json).plan.steps[0]
    $o = [ordered]@{ automation = $st.action.automation; check_id = $st.check_id; diagnosis_sha256 = (Get-FileHash $diag -Algorithm SHA256).Hash
                     approved_at = (Get-Date).ToString('o'); approved_by = 'user'; statement = 'lab test' }
    [IO.File]::WriteAllText($file, ($o | ConvertTo-Json))
}

"== U0 system protection on (so a Windows restore point can be made)"
try { Enable-ComputerRestore -Drive 'C:\' -ErrorAction Stop; '  on' } catch { "  failed: $($_.Exception.Message)" }
"== U1 install Node.js"
$p = Start-Process msiexec.exe -ArgumentList @('/i', "`"$Kit\msi\node-v22.6.0-x64.msi`"", '/qn', '/norestart') -Wait -PassThru
"  msiexec exit=$($p.ExitCode)"; Node

"== U2 uninstall, check fails afterwards -> reinstall from the MSI copy by itself"
$d = Diag 'node' 'uninstall:Node.js'; Approve $d "$work\u2-approval.json"
$t = Get-Date
CE @('run', '--diagnosis', $d, '--snapshot', $snap, '--level', '3', '--approval', "$work\u2-approval.json", '--verify-command', 'C:\Program Files\nodejs\node.exe', '--verify-args', '--version', '--watch-sec', '4', '--out', "$work\u2")
"  took {0:N0}s" -f ((Get-Date) - $t).TotalSeconds; Node
$rp = Get-Content "$work\u2\restore-change.json" -Raw | ConvertFrom-Json
"  restore point: msi_backup=$($rp.msi_backup) system_restore_sequence=$($rp.system_restore_sequence)"
"  log: " + ((Get-Content "$work\u2\actions.log.jsonl" | ForEach-Object { ($_ | ConvertFrom-Json).what }) -join ' > ')

"== U3 uninstall with a passing check -> stays removed; then restore"
$d3 = Diag 'node3' 'uninstall:Node.js'; Approve $d3 "$work\u3-approval.json"
CE @('run', '--diagnosis', $d3, '--snapshot', $snap, '--level', '3', '--approval', "$work\u3-approval.json", '--verify-command', "$env:WINDIR\System32\whoami.exe", '--watch-sec', '4', '--out', "$work\u3"); Node
CE @('restore', '--out', "$work\u3"); Node

"== U4 Lv4: a Microsoft component"
$ms = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue |
    Where-Object { $_.Publisher -like '*Microsoft*' -and $_.DisplayName -and -not $_.SystemComponent } | Select-Object -First 1
if ($ms) { $d4 = Diag 'ms' ("uninstall:" + $ms.DisplayName); "  $($ms.DisplayName): " + (CE @('plan', '--diagnosis', $d4, '--snapshot', $snap, '--level', '3')) } else { '  (no Microsoft program listed)' }
"== done"
