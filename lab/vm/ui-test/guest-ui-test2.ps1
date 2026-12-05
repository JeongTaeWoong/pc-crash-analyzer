# Runs INSIDE a lab guest's desktop session, elevated (guest.ps1 -RunFile ... -Desktop). ASCII only (2026-12-05 evening).
# Second round, after the owner's answers (handoff 7 - o, z, k):
#   D  new records do not take over the screen: a record is open, the collector records a crash and a hotkey mark ->
#      the page stays, the notice bar and the "new N" tab label appear, no dialog opens by itself; [open] opens it (then the symptom dialog is expected)
#   C  the demo flow "upgrade, it gets worse, it goes back": driver step -> [driver upgrade] -> pick package 2.0 -> approval -> run;
#      while the executor watches, the person starts the program again and it crashes -> the executor puts 1.0 back by itself
param([string]$Bundle = 'C:\pca\PcCrashAnalyzer-2026.12.05.4-win-x64', [string]$Kit = 'C:\lab\driver-test', [string]$Out = 'C:\lab\ui-test2', [string]$Only = '')
$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
$AE = [System.Windows.Automation.AutomationElement]; $TS = [System.Windows.Automation.TreeScope]; $CT = [System.Windows.Automation.ControlType]
Remove-Item $Out -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $Out | Out-Null
$log = Join-Path $Out 'ui-test2.log'
function Say([string]$s) { $line = (Get-Date).ToString('HH:mm:ss') + ' ' + $s; Add-Content -Path $log -Value $line -Encoding UTF8; $line }
function Shot([string]$name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
    $bmp.Save((Join-Path $Out "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $bmp.Dispose()
}
function Wins([int]$procId) {
    $c = New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $procId)),
        (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Window)))
    @($AE::RootElement.FindAll($TS::Descendants, $c))
}
function ById($root, [string]$id) { if (-not $root) { return $null }; $root.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, $id))) }
function ByType($root, $type) { if (-not $root) { return @() }; @($root.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $type)))) }
function Click($el) { $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Pick($el) { $el.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() }
function Press($el) { $el.SetFocus(); Start-Sleep -Milliseconds 300; [System.Windows.Forms.SendKeys]::SendWait(' ') }
function WaitFor([scriptblock]$cond, [int]$sec) { for ($i = 0; $i -lt $sec * 2; $i++) { $v = & $cond; if ($v) { return $v }; Start-Sleep -Milliseconds 500 }; $null }
function MainWin([int]$procId) { $h = (Get-Process -Id $procId -ErrorAction SilentlyContinue).MainWindowHandle; if (-not $h -or $h -eq [IntPtr]::Zero) { return $null }; $AE::FromHandle($h) }
function Others([int]$procId) { $h = [int](Get-Process -Id $procId).MainWindowHandle; Wins $procId | Where-Object { $_.Current.NativeWindowHandle -ne $h } }
function NewWins([int]$procId, $baseline) { @(Others $procId | Where-Object { $baseline -notcontains $_.Current.NativeWindowHandle -and $_.Current.ClassName -ne 'Popup' -and $_.Current.IsOffscreen -eq $false }) }
function Device { $d = Get-PnpDevice -PresentOnly -Class System | Where-Object { $_.FriendlyName -eq 'PCA Test Device' } | Select-Object -First 1
    if (-not $d) { return 'none' }; (Get-PnpDeviceProperty -InstanceId $d.InstanceId -KeyName DEVPKEY_Device_DriverVersion).Data }
function DevTool([string]$v) { & (Join-Path $Kit 'PcaDevTool.exe') install (Join-Path $Kit "pkg\$v\pcatest.inf") | Out-Null }
$exe = Join-Path $Bundle 'app\CrashAnalyzerUI.exe'
$runs = Join-Path $env:LOCALAPPDATA 'PcCrashAnalyzer\ce-exec'
Remove-Item $runs -Recurse -Force -ErrorAction SilentlyContinue

# ------------------------------------------------------------------ D: new records stay in the notice bar
if ($Only -ne 'C') {
Get-Process CrashAnalyzerUI, BlackBox -ErrorAction SilentlyContinue | Stop-Process -Force
DevTool 'v1'; DevTool 'v2'
Say "D start: device $(Device)"
$p = Start-Process $exe -ArgumentList @('--open', (Join-Path $Kit 'snapshot-driver-update.json')) -WorkingDirectory $Bundle -PassThru
$main = WaitFor { MainWin $p.Id } 60
Start-Sleep -Seconds 8
Press (ById $main 'rbNavBlackBox'); Start-Sleep -Seconds 2
Click (ById (MainWin $p.Id) 'btnCollectorStart')
Say "D collector on, a record is open, page = BlackBox; waiting 40 s"
Start-Sleep -Seconds 40
$base = @(Others $p.Id | ForEach-Object { $_.Current.NativeWindowHandle })
Start-Process (Join-Path $Kit 'PcaDeviceApp.exe') -WindowStyle Hidden
Say 'D crashed the symptom program once'
$bar = WaitFor { $b = ById (MainWin $p.Id) 'txtNewRecord'; if ($b -and -not $b.Current.IsOffscreen -and $b.Current.Name.Length -gt 0) { $b } } 90
$m = MainWin $p.Id
Say ("D after crash: notice='" + $(if ($bar) { $bar.Current.Name } else { '(none)' }) + "' | tab label='" + (ById $m 'rbNavBlackBox').Current.Name + "' | main tab selected=" +
     (ById $m 'rbNavMain').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected + " | new windows=" + @(NewWins $p.Id $base).Count)
Shot 'D-after-crash'
# a hotkey mark: the symptom is unknown -> before, the symptom dialog opened by itself; now it must not
$main.SetFocus(); Start-Sleep -Milliseconds 500
[System.Windows.Forms.SendKeys]::SendWait('^+{F12}')
Say 'D pressed Ctrl+Shift+F12'
$dlgSeen = $false
for ($t = 0; $t -lt 75; $t++) {
    $nw = NewWins $p.Id $base
    if ($nw.Count -gt 0 -and -not $dlgSeen) { $dlgSeen = $true; Say "D t=$t a window opened by itself: " + (($nw | ForEach-Object { "[" + $_.Current.ClassName + "] " + $_.Current.Name }) -join ', '); Shot "D-dialog-$t" }
    if ((ById (MainWin $p.Id) 'rbNavBlackBox').Current.Name -match '2') { Say "D t=$t the hotkey record arrived"; break }
    Start-Sleep -Seconds 1
}
Start-Sleep -Seconds 3
$m = MainWin $p.Id
Say ("D after hotkey: dialog opened by itself=$dlgSeen | notice='" + (ById $m 'txtNewRecord').Current.Name + "' | tab label='" + (ById $m 'rbNavBlackBox').Current.Name + "'")
Shot 'D-after-hotkey'
Click (ById $m 'btnNewRecordOpen')
$sd = WaitFor { NewWins $p.Id $base | Select-Object -First 1 } 20
Say ("D pressed [open]: window now = " + $(if ($sd) { "[" + $sd.Current.ClassName + "] '" + $sd.Current.Name + "' (opened because the person pressed [open])" } else { '(none)' }))
Shot 'D-open'
if ($sd) { try { $sd.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close() } catch { [System.Windows.Forms.SendKeys]::SendWait('{ESC}') } }
$stop = ById (MainWin $p.Id) 'btnCollectorStop'; if ($stop) { Click $stop; Start-Sleep -Seconds 4 }
Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
Start-Sleep -Seconds 2
# the record the collector really wrote for the crash: does it carry the driver change (PnP 400 -> change_history driver_update)?
$real = Get-ChildItem $Bundle -Recurse -Filter engine-snapshot.json -ErrorAction SilentlyContinue | Where-Object { $_.Directory.Name -like '*-crash-*' } |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($real) {
    $snapObj = Get-Content $real.FullName -Raw -Encoding UTF8 | ConvertFrom-Json
    $drv = @($snapObj.change_history | Where-Object { $_.kind -eq 'driver_update' })
    Say ("D real record: " + $real.Directory.Name + " | driver_update rows " + $drv.Count + " | PCA rows: " + (($drv | Where-Object { $_.subject -eq 'PCA Test Device' } | ForEach-Object { "$($_.time) $($_.version)" }) -join '; '))
    Copy-Item $real.Directory.FullName (Join-Path $Out 'real-record') -Recurse -Force
    $engine = Get-ChildItem $Bundle -Recurse -Filter crash_engine.exe | Select-Object -First 1
    $dj = Join-Path $Out 'real-diagnosis.json'
    & $engine.FullName diagnose $real.FullName --mode auto --json $dj | Out-Null
    $dg = Get-Content $dj -Raw -Encoding UTF8 | ConvertFrom-Json
    Say ("D engine on the real record: " + (($dg.candidates | Select-Object -First 3 | ForEach-Object { "$($_.label) $([math]::Round($_.probability * 100))%" }) -join ' / '))
    Say ("D engine steps: " + (($dg.plan.steps | ForEach-Object { $_.action.automation }) -join ' | '))
}

}
# ------------------------------------------------------------------ C: upgrade -> worse -> back by itself
Get-Process CrashAnalyzerUI, BlackBox -ErrorAction SilentlyContinue | Stop-Process -Force
if (-not $real) { $real = Get-ChildItem $Bundle -Recurse -Filter engine-snapshot.json -ErrorAction SilentlyContinue | Where-Object { $_.Directory.Name -like '*-crash-*' } | Sort-Object LastWriteTime -Descending | Select-Object -First 1 }
DevTool 'v2'; DevTool 'v1'
$openWhat = if ($real -and (Get-Content $real.FullName -Raw -Encoding UTF8) -match 'PCA Test Device') { $real.FullName } else { Join-Path $Kit 'snapshot-driver-update.json' }
Say "C start: device $(Device); opening $openWhat"
$p = Start-Process $exe -ArgumentList @('--open', $openWhat) -WorkingDirectory $Bundle -PassThru
$main = WaitFor { MainWin $p.Id } 60
Start-Sleep -Seconds 8
Click (ById $main 'btnTraceFix')
$tw = WaitFor { Others $p.Id | Where-Object { ById $_ 'btnPreview' } | Select-Object -First 1 } 20
Click (ById $tw 'btnPreview')
$cb = WaitFor { $c = ById $tw 'cbStep'; if ($c -and -not $c.Current.IsOffscreen) { $c } } 180
Start-Sleep -Seconds 1
$ec = $cb.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern); $ec.Expand(); Start-Sleep -Milliseconds 800
$items = ByType $cb $CT::ListItem
$drv = $items | Where-Object { $_.Current.Name -match 'PCA Test Device' -and $_.Current.Name -match 'Lv3' } | Select-Object -First 1
Pick $drv; $ec.Collapse(); Start-Sleep -Milliseconds 500
Press (ById $tw 'rbLv3'); Start-Sleep -Milliseconds 500
Say ("C step '" + $drv.Current.Name + "', upgrade button shown=" + (-not (ById $tw 'btnUpgrade').Current.IsOffscreen))
Click (ById $tw 'btnUpgrade')
$fd = WaitFor { Others $p.Id | Where-Object { $_.Current.ClassName -eq '#32770' } | Select-Object -First 1 } 15
if (-not $fd) { Say 'C: file dialog did not open'; Shot 'C-no-file-dialog'; exit 1 }
# the file name box: the Edit inside the combo box 1148 (not the search box at the top right). Fallback: Alt+N, type, Enter.
$pkg = Join-Path $Kit 'pkg\v2\pcatest.inf'
$combo = WaitFor { ByType $fd $CT::ComboBox | Where-Object { $_.Current.AutomationId -eq '1148' } | Select-Object -First 1 } 10
$name = if ($combo) { ByType $combo $CT::Edit | Select-Object -First 1 } else { $null }
if ($name) {
    $name.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($pkg)
    Start-Sleep -Milliseconds 500
    $okBtn = ByType $fd $CT::Button | Where-Object { $_.Current.AutomationId -eq '1' } | Select-Object -First 1
    if ($okBtn) { Click $okBtn } else { $name.SetFocus(); [System.Windows.Forms.SendKeys]::SendWait('{ENTER}') }
} else {
    $fd.SetFocus(); Start-Sleep -Milliseconds 300
    [System.Windows.Forms.SendKeys]::SendWait('%n'); Start-Sleep -Milliseconds 300
    [System.Windows.Forms.SendKeys]::SendWait($pkg); Start-Sleep -Milliseconds 300
    [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
}
Say 'C picked pkg\v2\pcatest.inf'
$ap = WaitFor { Others $p.Id | Where-Object { -not (ById $_ 'btnPreview') -and (ByType $_ $CT::CheckBox).Count -eq 1 -and (ByType $_ $CT::Button).Count -eq 2 } | Select-Object -First 1 } 60
if (-not $ap) { Say "C: approval window did not appear; state: $((ById $tw 'txtState').Current.Name)"; Shot 'C-no-approval'; exit 1 }
Start-Sleep -Seconds 3
Shot 'C-approval'
Say ("C approval texts: " + ((ByType $ap $CT::Text | ForEach-Object { $_.Current.Name }) -join ' | '))
(ByType $ap $CT::CheckBox)[0].GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
Click (ByType $ap $CT::Button)[0]
$t0 = Get-Date
# the person tries the program again while the executor watches (it is 2.0 now)
$swapped = WaitFor { if ((Device) -eq '2.0.0.0') { $true } } 60
Start-Sleep -Seconds 3
Say "C device after the upgrade: $(Device) - starting the program again"
Start-Process (Join-Path $Kit 'PcaDeviceApp.exe') -WindowStyle Hidden
$res = WaitFor { $d = Get-ChildItem $runs -Directory -Filter '*-run' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
                 if ($d -and (Test-Path (Join-Path $d.FullName 'result.json'))) { $d.FullName } } 180
Start-Sleep -Seconds 2
if (-not $res) { Say 'C: no result'; Shot 'C-no-result'; exit 1 }
$r = Get-Content (Join-Path $res 'result.json') -Raw -Encoding UTF8 | ConvertFrom-Json
Say ("C ran in {0:N0}s: outcome={1} verification={2} restored={3} restore_check={4} risk={5}" -f ((Get-Date) - $t0).TotalSeconds, $r.outcome, $r.verification, $r.restored, $r.restore_check, $r.risk_verdict)
Say ("C changes: " + ($r.changes -join '; ') + " | seen: " + ($r.verify_details -join '; '))
Say "C device now $(Device); window: $((ById $tw 'txtState').Current.Name)"
Shot 'C-result'
Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
Say 'done'
