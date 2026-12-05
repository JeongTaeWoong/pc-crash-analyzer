# Runs INSIDE a lab guest's desktop session, elevated (guest.ps1 -RunFile ... -Desktop). ASCII only (2026-12-05).
# Drives the real app with UI Automation, the way a person clicks, and writes what appeared:
#   A  popups: collector on, the symptom program crashes 3 times 4 s apart -> what opens, how often; then auto-diagnose off -> nothing opens
#   B  trace window: preview -> step list with the executor's verdicts -> Lv2 step that the executor refuses -> Lv3 driver rollback:
#      approval cancelled (nothing changes) -> approved (runs, checks) -> [restore] (back)
# Needs: the unzipped package at -Bundle, the driver kit at -Kit (ROOT\PCATEST present, lab certificate trusted).
param([string]$Bundle = 'C:\pca\PcCrashAnalyzer-2026.12.05.3-win-x64', [string]$Kit = 'C:\lab\driver-test', [string]$Out = 'C:\lab\ui-test', [string]$Only = '')
$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]
Remove-Item $Out -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $Out | Out-Null
$log = Join-Path $Out 'ui-test.log'
function Say([string]$s) { $line = (Get-Date).ToString('HH:mm:ss') + ' ' + $s; Add-Content -Path $log -Value $line -Encoding UTF8; $line }
function Shot([string]$name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
    $bmp.Save((Join-Path $Out "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $bmp.Dispose()
}
function Wins([int]$procId) {
    # owned windows (approval window, message boxes) sit under their owner in the UIA tree, not under the desktop - search all levels
    $c = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $procId)),
        (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window)))
    @($AE::RootElement.FindAll($TS::Descendants, $c))
}
function Press($el) { $el.SetFocus(); Start-Sleep -Milliseconds 300; [System.Windows.Forms.SendKeys]::SendWait(' ') }   # radio buttons with a Click handler
function ById($root, [string]$id) {
    if (-not $root) { return $null }
    $c = New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, $id)
    $root.FindFirst($TS::Descendants, $c)
}
function ByType($root, $type) {
    $c = New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $type)
    @($root.FindAll($TS::Descendants, $c))
}
function Click($el) { $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Pick($el) { $el.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() }
function Toggle($el) { $el.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle() }
function ToggleState($el) { $el.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState }
function WaitFor([scriptblock]$cond, [int]$sec) { for ($i = 0; $i -lt $sec * 2; $i++) { $v = & $cond; if ($v) { return $v }; Start-Sleep -Milliseconds 500 }; $null }
function Device { $d = Get-PnpDevice -PresentOnly -Class System | Where-Object { $_.FriendlyName -eq 'PCA Test Device' } | Select-Object -First 1
    if (-not $d) { return 'none' }; (Get-PnpDeviceProperty -InstanceId $d.InstanceId -KeyName DEVPKEY_Device_DriverVersion).Data }
function MainHandle([int]$procId) { try { [System.Diagnostics.Process]::GetProcessById($procId).MainWindowHandle } catch { [IntPtr]::Zero } }
function MainWin([int]$procId) { $h = MainHandle $procId; if ($h -eq [IntPtr]::Zero) { return $null }; try { $AE::FromHandle($h) } catch { $null } }
function Others([int]$procId) { $h = [int](MainHandle $procId); Wins $procId | Where-Object { $_.Current.NativeWindowHandle -ne $h } }   # every window but the main one
function Describe([int]$procId) { (Wins $procId | ForEach-Object { "[" + $_.Current.ClassName + "] " + $_.Current.Name }) -join ' | ' }
function ApprovalWin([int]$procId) {
    # the approval window: one check box, two buttons, nothing of the trace window inside it
    Others $procId | Where-Object { -not (ById $_ 'btnPreview') -and
        (ByType $_ ([System.Windows.Automation.ControlType]::CheckBox)).Count -eq 1 -and (ByType $_ ([System.Windows.Automation.ControlType]::Button)).Count -eq 2 } | Select-Object -First 1
}
function Dumps { @(Get-ChildItem $Bundle -Recurse -Filter engine-snapshot.json -ErrorAction SilentlyContinue | Where-Object { $_.FullName -match '\\dumps\\' }) }

$exe = Join-Path $Bundle 'app\CrashAnalyzerUI.exe'
$runs = Join-Path $env:LOCALAPPDATA 'PcCrashAnalyzer\ce-exec'

# ------------------------------------------------------------------ A: popups
if ($Only -ne 'B') {
& (Join-Path $Kit 'PcaDevTool.exe') install (Join-Path $Kit 'pkg\v1\pcatest.inf') | Out-Null     # start from driver 1.0
Remove-Item (Join-Path $env:LOCALAPPDATA 'PcCrashAnalyzer\ce-exec') -Recurse -Force -ErrorAction SilentlyContinue
Say "A start: device $(Device), dumps $((Dumps).Count)"
$p = Start-Process $exe -WorkingDirectory $Bundle -PassThru
$main = WaitFor { MainWin $p.Id } 60
if (-not $main) { Say 'A: main window did not appear'; exit 1 }
Press (ById $main 'rbNavBlackBox'); Start-Sleep -Seconds 2
$start = WaitFor { ById (MainWin $p.Id) 'btnCollectorStart' } 20
Click $start
Say "A collector started; waiting 45 s for the ring buffer"
Start-Sleep -Seconds 45
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $Kit 'guest-setup.ps1') -Step update -Kit $Kit | Out-Null
Say "A driver now $(Device); crashing the symptom program 3 times"
$dumps0 = (Dumps).Count
for ($k = 0; $k -lt 3; $k++) { Start-Process (Join-Path $Kit 'PcaDeviceApp.exe') -WindowStyle Hidden; Start-Sleep -Seconds 4 }
$seenStatus = @{}; $maxWins = 0; $dialogs = 0; $lastDesc = ''
for ($t = 0; $t -lt 120; $t++) {
    $m = MainWin $p.Id
    $st = if ($m) { (ById $m 'txtStatus').Current.Name } else { '' }
    if ($st -and -not $seenStatus.ContainsKey($st)) { $seenStatus[$st] = $t; Say "A t=$t status: $st" }
    $w = Wins $p.Id
    if ($w.Count -gt $maxWins) { $maxWins = $w.Count }
    $dlg = @($w | Where-Object { $_.Current.ClassName -eq '#32770' }).Count
    $desc = Describe $p.Id
    if ($desc -ne $lastDesc) { Say "A t=$t windows: $desc"; $lastDesc = $desc; if ($dlg -gt 0) { $dialogs++; Shot "A-dialog-$t" } }
    Start-Sleep -Seconds 1
}
Shot 'A-after-3-crashes'
Say "A result: dumps +$((Dumps).Count - $dumps0), most top-level windows at once $maxWins, dialog appearances $dialogs"

Press (ById (MainWin $p.Id) 'rbNavBlackBox'); Start-Sleep -Seconds 1
$auto = ById (MainWin $p.Id) 'chkAutoDiagnose'
if ((ToggleState $auto) -eq 'On') { Toggle $auto }
Say "A2 auto-diagnose now $(ToggleState $auto); one more crash"
$dumps1 = (Dumps).Count; $before = (ById (MainWin $p.Id) 'txtStatus').Current.Name
Start-Process (Join-Path $Kit 'PcaDeviceApp.exe') -WindowStyle Hidden
$opened = $false
for ($t = 0; $t -lt 75; $t++) {
    $st = (ById (MainWin $p.Id) 'txtStatus').Current.Name
    if ($st -ne $before) { Say "A2 t=$t status: $st"; $before = $st }
    if (@(Wins $p.Id | Where-Object { $_.Current.ClassName -eq '#32770' }).Count -gt 0) { Say "A2 t=$t a dialog opened"; Shot "A2-dialog-$t" }
    Start-Sleep -Seconds 1
}
Say "A2 result: dumps +$((Dumps).Count - $dumps1)"
$stop = ById (MainWin $p.Id) 'btnCollectorStop'; if ($stop) { Click $stop; Start-Sleep -Seconds 5 }
Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
Start-Sleep -Seconds 2

}
# ------------------------------------------------------------------ B: trace window
Say "B start: device $(Device)"
$p = Start-Process $exe -ArgumentList @('--open', (Join-Path $Kit 'snapshot-driver-update.json')) -WorkingDirectory $Bundle -PassThru
$main = WaitFor { MainWin $p.Id } 60
Start-Sleep -Seconds 8
Click (ById $main 'btnTraceFix')
$tw = WaitFor { Others $p.Id | Where-Object { ById $_ 'btnPreview' } | Select-Object -First 1 } 20
if (-not $tw) { Say 'B: trace window did not open'; exit 1 }
Click (ById $tw 'btnPreview')
$cb = $null
$ok = WaitFor { $c = ById $tw 'cbStep'; if ($c -and -not $c.Current.IsOffscreen) { $script:cb = $c; $true } } 180
if (-not $cb) { Say "B: no step list. state: $((ById $tw 'txtState').Current.Name)"; Shot 'B-no-steps'; exit 1 }
Start-Sleep -Seconds 1
$ec = $cb.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern); $ec.Expand(); Start-Sleep -Milliseconds 800
$items = ByType $cb ([System.Windows.Automation.ControlType]::ListItem)
Say "B steps ($($items.Count)):"
foreach ($it in $items) { Say ("   " + $it.Current.Name) }
Shot 'B-steps'
Pick $items[0]; $ec.Collapse(); Start-Sleep -Milliseconds 800
Say "B step 1 selected: run button enabled = $((ById $tw 'btnRun').Current.IsEnabled); note: $((ById $tw 'txtStepPlan').Current.Name)"
$ec.Expand(); Start-Sleep -Milliseconds 500
$items = ByType $cb ([System.Windows.Automation.ControlType]::ListItem)
$drv = $items | Where-Object { $_.Current.Name -match 'Lv3' -and $_.Current.Name -match '^3\.' } | Select-Object -First 1
if (-not $drv) { $drv = $items[2] }
Pick $drv; $ec.Collapse(); Start-Sleep -Milliseconds 800
Pick (ById $tw 'rbLv3'); Start-Sleep -Milliseconds 500
Say "B step '$($drv.Current.Name)' + Lv3: run enabled = $((ById $tw 'btnRun').Current.IsEnabled); note: $((ById $tw 'txtStepPlan').Current.Name)"
$runs0 = @(Get-ChildItem $runs -Directory -Filter '*-run' -ErrorAction SilentlyContinue).Count

Click (ById $tw 'btnRun')
$ap = WaitFor { ApprovalWin $p.Id } 15
if (-not $ap) { Say 'B: approval window did not appear'; Shot 'B-no-approval'; exit 1 }
Shot 'B-approval'
$btns = ByType $ap ([System.Windows.Automation.ControlType]::Button)
Say "B approval window: '$($ap.Current.Name)', approve enabled before ticking = $($btns[0].Current.IsEnabled)"
Click $btns[1]                                  # cancel
Start-Sleep -Seconds 2
Say "B cancelled: run folders +$(@(Get-ChildItem $runs -Directory -Filter '*-run' -ErrorAction SilentlyContinue).Count - $runs0), device $(Device)"

Click (ById $tw 'btnRun')
$ap = WaitFor { ApprovalWin $p.Id } 15
Toggle (ByType $ap ([System.Windows.Automation.ControlType]::CheckBox))[0]
$btns = ByType $ap ([System.Windows.Automation.ControlType]::Button)
Say "B ticked: approve enabled = $($btns[0].Current.IsEnabled)"
$t0 = Get-Date
Click $btns[0]
$res = WaitFor { $d = Get-ChildItem $runs -Directory -Filter '*-run' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
                 if ($d -and (Test-Path (Join-Path $d.FullName 'result.json'))) { $d.FullName } } 180
Start-Sleep -Seconds 2
if (-not $res) { Say 'B: no result'; Shot 'B-no-result'; exit 1 }
$r = Get-Content (Join-Path $res 'result.json') -Raw -Encoding UTF8 | ConvertFrom-Json
Say ("B ran in {0:N0}s: outcome={1} verification={2} restored={3} risk={4} changes={5}" -f ((Get-Date) - $t0).TotalSeconds, $r.outcome, $r.verification, $r.restored, $r.risk_verdict, ($r.changes -join '; '))
Say "B device now $(Device); approval file present = $(Test-Path (Join-Path $res 'approval.json')); restore point = $(Test-Path (Join-Path $res 'restore-change.json'))"
Say "B window state: $((ById $tw 'txtState').Current.Name); restore enabled = $((ById $tw 'btnRestore').Current.IsEnabled)"
Shot 'B-result'

Click (ById $tw 'btnRestore')
$mb = WaitFor { Wins $p.Id | Where-Object { $_.Current.ClassName -eq '#32770' } | Select-Object -First 1 } 10
if ($mb) {
    # the buttons of a message box that just opened are not always in the UIA tree yet - wait for them, else press Enter (Yes is the default)
    $yes = WaitFor { ByType $mb ([System.Windows.Automation.ControlType]::Button) | Where-Object { $_.Current.AutomationId -eq '6' } | Select-Object -First 1 } 6   # IDYES
    Shot 'B-restore-ask'
    if ($yes) { Say "B message box '$($mb.Current.Name)': pressing '$($yes.Current.Name)'"; Click $yes }
    else { Say "B message box '$($mb.Current.Name)': no buttons in the UIA tree - pressing Enter"; $mb.SetFocus(); Start-Sleep -Milliseconds 300; [System.Windows.Forms.SendKeys]::SendWait('{ENTER}') }
} else { Say 'B: no message box' }
$rr = WaitFor { if (Test-Path (Join-Path $res 'restore-result.json')) { $true } } 120
Start-Sleep -Seconds 2
Say "B restore: result file = $([bool]$rr); device now $(Device); state: $((ById $tw 'txtState').Current.Name)"
Shot 'B-restored'
Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
Say 'done'
