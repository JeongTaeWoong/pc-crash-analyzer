# Lab driver: does in a web browser what a person would do, so that an ordinary browser problem shows. ASCII only.
# Runs inside a lab guest, started by guest-case.ps1 as the "recipe" of a web-* scenario (lab\vm\scenarios.json).
# Written 2026-12-03. It is lab code, not collector code, and not part of the evidence a case hands to the engine or a model.
#
# Pages come from lab\vm\web-pages (package web-pages -> C:\Work\web): no network is used and nothing leaves the guest.
# In the guest the pages carry ordinary names (stock.html = oom.html, approval.html = hang.html, news.html = cpu.html,
# tab.html = heavy.html), so that a command line the collector may record does not say what was done.
#
#   -Mode tab-oom     one tab keeps objects for ever until the browser ends that tab ("Aw, Snap", out of memory)
#   -Mode tab-hang    one tab's script never returns: the page stops answering
#   -Mode tab-cpu     one tab computes on every core in the background; the page itself stays usable
#   -Mode tab-leak    one tab takes -GrowMb more memory every 5 s (a web app with a leak) while the browser stays up
#   -Mode many-tabs   -Tabs ordinary heavy tabs of -TabMb MB each (the user simply has much open)
#   -Mode debug-url   -Url is put into the address bar and Enter is pressed (for example chrome://crash - a debug URL
#                     given on the command line is ignored by Chrome 158: it opens the new tab page instead, spike 2026-12-03)
#   -Mode open        only the ordinary tabs (a browser that is simply open)
# Next to the problem tab, -Tabs ordinary tabs are open (default 3), as on a real desktop.
#
# With -WaitFor end the script ends as soon as a process of the browser ended abnormally (an exception-class exit code,
# 0x80000000 and above) or the whole browser ended; exit code 0 then. Without it the script stays until -StaySec is over or it is stopped from outside.
# Exit codes: 0 = what the mode is about happened (or, without -WaitFor, the browser stayed open the whole time),
#   3 = browser not installed, 4 = nothing ended abnormally within -StaySec, 5 = the browser did not start.
param(
    [ValidateSet('chrome', 'msedge', 'firefox', 'whale')][string]$Browser = 'chrome',
    [Parameter(Mandatory = $true)][ValidateSet('tab-oom', 'tab-hang', 'tab-cpu', 'tab-leak', 'many-tabs', 'debug-url', 'open')][string]$Mode,
    [string]$Pages = 'C:\Work\web',
    [int]$Tabs = 3,
    [int]$TabMb = 60,
    [int]$GrowMb = 100,
    [string]$Url,
    [ValidateSet('', 'end')][string]$WaitFor = '',
    [int]$StartSec = 12,                   # the problem tab waits this long before it starts (the page reads ?start=)
    [int]$WarmMs = 0,                      # tab-hang only: before it stops answering the page works this many ms in every 100 ms
    [string]$Extension = '',               # folder of an unpacked extension to load from the command line (--load-extension), for
                                           # "an extension is the cause" cases. Spike 2026-12-03 night: Edge 158 loads it; Chrome 158
                                           # ignores the switch (also with the feature that removes it turned off); Firefox has no such switch.
                                           # If no extension process exists 25 s after the start the driver ends with exit code 5.
    [int]$StaySec = 240
)
$ErrorActionPreference = 'Continue'
function Say([string]$m) { Write-Output ("{0} {1}" -f (Get-Date).ToString('HH:mm:ss'), $m) }

$exe = switch ($Browser) {
    'chrome'  { @("$env:ProgramFiles\Google\Chrome\Application\chrome.exe", "${env:ProgramFiles(x86)}\Google\Chrome\Application\chrome.exe", "$env:LOCALAPPDATA\Google\Chrome\Application\chrome.exe") }
    'msedge'  { @("${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe") }
    'firefox' { @("$env:ProgramFiles\Mozilla Firefox\firefox.exe", "${env:ProgramFiles(x86)}\Mozilla Firefox\firefox.exe") }
    # Naver Whale (Chromium): where winget's NAVER.Whale 5.41 put it in the lab clone on 2026-12-03
    'whale'   { @("$env:ProgramFiles\Naver\Naver Whale\Application\whale.exe", "${env:ProgramFiles(x86)}\Naver\Naver Whale\Application\whale.exe") }
}
$exe = @($exe | Where-Object { Test-Path $_ }) | Select-Object -First 1
if (-not $exe) { Say "NOT_INSTALLED $Browser"; exit 3 }
Say ("BROWSER {0} {1}" -f $exe, (Get-Item $exe).VersionInfo.ProductVersion)
if ($Browser -eq 'firefox') {
    # A Firefox profile that was never used opens a "Welcome to Firefox" box (terms of use) in front of everything, and
    # the keys the driver sends land in that box: both Firefox crash cases of 2026-12-03 failed that way (the address was
    # never typed). An organisation accepts the terms for its PCs with the policy SkipTermsOfUse in
    # distribution\policies.json; the lab clone does the same here (the clone goes back to its checkpoint afterwards).
    # A Firefox that does not know the policy ignores it - the Enter further down stays as the second attempt.
    try {
        $dist = Join-Path (Split-Path $exe -Parent) 'distribution'
        if (-not (Test-Path (Join-Path $dist 'policies.json'))) {
            New-Item -ItemType Directory -Force -Path $dist | Out-Null
            [IO.File]::WriteAllText((Join-Path $dist 'policies.json'), '{"policies":{"SkipTermsOfUse":true,"DontCheckDefaultBrowser":true}}')
            Say 'FIREFOX_POLICY written (SkipTermsOfUse)'
        }
    } catch { Say "FIREFOX_POLICY failed: $($_.Exception.Message)" }
}

$base = 'file:///' + ($Pages -replace '\\', '/').TrimEnd('/') + '/'
$urls = New-Object System.Collections.Generic.List[string]
$ordinary = [Math]::Max(0, $Tabs)
for ($i = 1; $i -le $ordinary; $i++) { $urls.Add($base + "tab.html?n=$i&mb=$TabMb") }
# The problem tab is opened LAST, so it is the tab the person is looking at. A tab in the background is throttled by
# the browser (its timers run about once a second and on a small CPU budget): in the first lab case of 2026-12-03 the
# page of tab-oom sat behind three other tabs and had not grown after 4.5 minutes.
switch ($Mode) {
    'tab-oom'   { $urls.Add($base + "stock.html?start=$StartSec") }
    'tab-hang'  { $urls.Add($base + "approval.html?start=$StartSec" + $(if ($WarmMs -gt 0) { "&warm=$WarmMs" } else { '' })) }
    'tab-cpu'   { $urls.Add($base + "news.html?start=$StartSec") }
    'tab-leak'  { $urls.Add($base + "tab.html?n=0&mb=100&grow=$GrowMb") }
    'many-tabs' { }
    'debug-url' { if (-not $Url) { Say 'NO_URL'; exit 5 } }
    'open'      { }
}

# What a renderer / content process of this browser looks like on its command line
function Get-TabProcs {
    @(Get-CimInstance Win32_Process -Filter "Name='$Browser.exe'" -ErrorAction SilentlyContinue | Where-Object {
        if ($Browser -eq 'firefox') { $_.CommandLine -match '-contentproc' } else { $_.CommandLine -match '--type=' }
    })
}
function Get-Kind($p) {
    if ($Browser -eq 'firefox') { if ("$($p.CommandLine)" -match '\s(tab|gpu|socket|rdd|utility|gmplugin)\s*$') { return $Matches[1] } else { return 'content' } }
    if ("$($p.CommandLine)" -match '--type=([a-zA-Z-]+)') { return $Matches[1] } else { return 'browser' }
}

$stopId = "web-stop-$PID"
$traced = $false
try { Register-WmiEvent -Query "SELECT * FROM Win32_ProcessStopTrace WHERE ProcessName = '$Browser.exe'" -SourceIdentifier $stopId -ErrorAction Stop | Out-Null; $traced = $true }
catch { Say "NO_STOP_TRACE $($_.Exception.Message)" }

$args0 = if ($Browser -eq 'firefox') { @('-new-window') } else { @('--no-first-run', '--no-default-browser-check', '--new-window') }
if ($Extension) {
    if ($Browser -eq 'firefox') { Say 'EXTENSION_NOT_SUPPORTED firefox has no command-line switch for an unpacked extension'; exit 5 }
    if (-not (Test-Path (Join-Path $Extension 'manifest.json'))) { Say "EXTENSION_NOT_FOUND $Extension"; exit 5 }
    # The extension belongs to the browser process, so a browser that is already running would not load it.
    if (@(Get-Process -Name $Browser -ErrorAction SilentlyContinue).Count) { Say "EXTENSION_NEEDS_FRESH_BROWSER $Browser is already running"; exit 5 }
    $args0 += "--load-extension=$Extension"
}
$first = if ($urls.Count) { $urls[0] } else { 'about:blank' }
$proc = Start-Process -FilePath $exe -ArgumentList ($args0 + $first) -PassThru
Say "START pid $($proc.Id) $first"
Start-Sleep -Seconds 6
for ($i = 1; $i -lt $urls.Count; $i++) {
    $a = if ($Browser -eq 'firefox') { @('-new-tab', $urls[$i]) } else { @($urls[$i]) }
    Start-Process -FilePath $exe -ArgumentList $a | Out-Null
    Start-Sleep -Milliseconds 1500
}
if ($urls.Count -gt 1) { Say "TABS $($urls.Count) opened" }
if (-not @(Get-Process -Name $Browser -ErrorAction SilentlyContinue).Count) { Say 'BROWSER_NOT_RUNNING'; exit 5 }
if ($Extension) {
    # Did the browser really load it? An extension's own process carries --extension-process on its command line.
    $extProc = $null
    for ($w = 0; $w -lt 10 -and -not $extProc; $w++) {
        $extProc = @(Get-CimInstance Win32_Process -Filter "Name='$Browser.exe'" -ErrorAction SilentlyContinue | Where-Object { $_.CommandLine -match '--extension-process' }) | Select-Object -First 1
        if (-not $extProc) { Start-Sleep -Seconds 2 }
    }
    if (-not $extProc) { Say "EXTENSION_NOT_LOADED no process of $Browser carries --extension-process"; exit 5 }
    Say "EXTENSION_LOADED pid $($extProc.ProcessId)"
}

if ($Mode -eq 'debug-url') {
    # A person types the address and presses Enter. The text goes through the clipboard so that the input method
    # (Korean / English) cannot change it.
    Add-Type -AssemblyName System.Windows.Forms
    $shell = New-Object -ComObject WScript.Shell
    Start-Sleep -Seconds ([Math]::Max(2, $StartSec - 6))
    $win = Get-Process -Name $Browser -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
    $act = $false
    if ($win) { $act = $shell.AppActivate($win.Id) }
    Start-Sleep -Milliseconds 700
    if ($Browser -eq 'firefox') {
        # A Firefox profile that was never used opens with a "Welcome to Firefox" box (terms of use) in front of
        # everything; a person presses Continue. Seen in the lab clone on 2026-12-03 (Firefox 161).
        [System.Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep -Seconds 3
    }
    [System.Windows.Forms.Clipboard]::SetText($Url)
    [System.Windows.Forms.SendKeys]::SendWait('^l'); Start-Sleep -Milliseconds 500
    [System.Windows.Forms.SendKeys]::SendWait('^v'); Start-Sleep -Milliseconds 500
    [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
    Say "TYPED $Url (window activated: $act)"
} elseif ($Mode -eq 'tab-hang') {
    # the browser notices a page that does not answer when the person tries to use it: click into the page and type
    Add-Type -AssemblyName System.Windows.Forms
    $shell = New-Object -ComObject WScript.Shell
    Start-Sleep -Seconds ($StartSec + 4)
    $win = Get-Process -Name $Browser -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
    if ($win) { [void]$shell.AppActivate($win.Id) }
    for ($k = 0; $k -lt 6; $k++) { [System.Windows.Forms.SendKeys]::SendWait('{TAB}abc'); Start-Sleep -Seconds 2 }
    Say 'USED_PAGE keys sent to the page that stopped answering'
}
Say 'LOAD_AT'

$deadline = (Get-Date).AddSeconds($StaySec)
$known = @{}
$bad = $null
while ((Get-Date) -lt $deadline) {
    foreach ($p in Get-TabProcs) { $known["$($p.ProcessId)"] = (Get-Kind $p) }
    if ($traced) {
        foreach ($ev in @(Get-Event -SourceIdentifier $stopId -ErrorAction SilentlyContinue)) {
            $n = $ev.SourceEventArgs.NewEvent
            $code = [uint32]$n.ExitStatus
            $kind = $known["$($n.ProcessID)"]; if (-not $kind) { $kind = 'unknown' }
            # Only an exception-class code (0x80000000 and above) counts as "ended abnormally". Small codes are how these
            # browsers end helper processes in ordinary use: Whale 5.41 ended two processes with code 1 within seconds of
            # its start and the first Whale test reported that as the bug (2026-12-03); Firefox's socket process ends with 2.
            if ($code -ge 2147483648) { Say ("ENDED pid {0} kind {1} exit 0x{2:X8}" -f $n.ProcessID, $kind, $code); if (-not $bad) { $bad = "$kind 0x{0:X8}" -f $code } }
            elseif ($code -ne 0) { Say ("ENDED_MINOR pid {0} kind {1} exit 0x{2:X8} (not counted)" -f $n.ProcessID, $kind, $code) }
            Remove-Event -EventIdentifier $ev.EventIdentifier -ErrorAction SilentlyContinue
        }
    }
    $alive = @(Get-Process -Name $Browser -ErrorAction SilentlyContinue).Count
    if (-not $alive) { Say 'BROWSER_GONE'; if (-not $bad) { $bad = 'browser gone' }; break }
    if ($bad -and $WaitFor -eq 'end') { break }
    Start-Sleep -Seconds 2
}
if ($Extension) {
    # What the extension's own process used since it started (the lab's own note of what was injected; not evidence).
    foreach ($p in @(Get-CimInstance Win32_Process -Filter "Name='$Browser.exe'" -ErrorAction SilentlyContinue | Where-Object { $_.CommandLine -match '--extension-process' })) {
        $cpuSec = ([double]$p.KernelModeTime + [double]$p.UserModeTime) / 1e7
        $lived = ((Get-Date) - $p.CreationDate).TotalSeconds
        Say ("EXTENSION_CPU pid {0}: {1:N1} s of CPU in {2:N0} s ({3:N0} % of one core on average)" -f $p.ProcessId, $cpuSec, $lived, $(if ($lived -gt 0) { 100 * $cpuSec / $lived } else { 0 }))
    }
}
$os = Get-CimInstance Win32_OperatingSystem
$fam = @(Get-CimInstance Win32_Process -Filter "Name='$Browser.exe'" -ErrorAction SilentlyContinue)
Say ("STATE processes {0}, working set {1} MB, system free {2} MB, commit {3}/{4} MB" -f $fam.Count, [int](($fam | Measure-Object WorkingSetSize -Sum).Sum / 1MB), [int]($os.FreePhysicalMemory / 1KB), [int](($os.TotalVirtualMemorySize - $os.FreeVirtualMemory) / 1KB), [int]($os.TotalVirtualMemorySize / 1KB))
if ($traced) { Unregister-Event -SourceIdentifier $stopId -ErrorAction SilentlyContinue }
if ($WaitFor -eq 'end') {
    if ($bad) { Say "RESULT happened: $bad"; Start-Sleep -Seconds 5; exit 0 }
    Say 'RESULT nothing ended abnormally'; exit 4
}
Say "RESULT stayed open$(if ($bad) { ", something ended abnormally: $bad" })"
exit 0
