# PC Crash Analyzer - per-user install of this package folder. ASCII only.
#
#   Install.bat                     copies this folder to %LOCALAPPDATA%\Programs\PcCrashAnalyzer and makes shortcuts
#   Uninstall.bat                   removes the shortcuts and that folder (records included)
#   powershell -ExecutionPolicy Bypass -File Install.ps1 [-Target <folder>] [-NoDesktop] [-Uninstall] [-RemoveUserData]
#
# What it does NOT do: no administrator rights, no registry entry, no service, no autostart, no download.
# Records the collector wrote (collector\BlackBox\dumps, logs) are kept when a newer package is installed over an old one.
# Settings made in the app live elsewhere and are left alone unless -RemoveUserData is given:
#   %LOCALAPPDATA%\PcCrashAnalyzer   (the encrypted API key ai-key.bin, the executor journal, settings)
param(
    [string]$Target = (Join-Path $env:LOCALAPPDATA 'Programs\PcCrashAnalyzer'),
    [switch]$NoDesktop,
    [switch]$Uninstall,
    [switch]$RemoveUserData
)
$ErrorActionPreference = 'Stop'
$src = $PSScriptRoot
$menu = Join-Path ([Environment]::GetFolderPath('Programs')) 'PC Crash Analyzer'
$desk = Join-Path ([Environment]::GetFolderPath('Desktop')) 'PC Crash Analyzer.lnk'
$exeNames = 'CrashAnalyzerUI', 'BlackBox', 'FaultLab', 'ce-ai'

function Get-RunningFrom([string]$dir) {
    $full = [IO.Path]::GetFullPath($dir).TrimEnd('\') + '\'
    @(Get-Process -Name $exeNames -ErrorAction SilentlyContinue | Where-Object { "$($_.Path)" -like "$full*" })
}
function New-Shortcut([string]$lnk, [string]$exe, [string]$workDir, [string]$description, [switch]$AsAdmin) {
    $sh = New-Object -ComObject WScript.Shell
    $s = $sh.CreateShortcut($lnk)
    $s.TargetPath = $exe
    $s.WorkingDirectory = $workDir
    $s.Description = $description
    $s.Save()
    if ($AsAdmin) {
        # documented layout of a .lnk file: byte 0x15 of the header, bit 0x20 = "run as administrator" (Windows still asks: UAC)
        $b = [IO.File]::ReadAllBytes($lnk)
        $b[0x15] = $b[0x15] -bor 0x20
        [IO.File]::WriteAllBytes($lnk, $b)
    }
}

if ($Uninstall) {
    $busy = Get-RunningFrom $Target
    if ($busy.Count) { Write-Host "Close the app first: $(@($busy | ForEach-Object { $_.Name }) -join ', ') is running from $Target"; exit 2 }
    if (Test-Path $menu) { Remove-Item -Recurse -Force $menu }
    if (Test-Path $desk) { Remove-Item -Force $desk }
    if (Test-Path $Target) {
        if (-not (Test-Path (Join-Path $Target 'app\CrashAnalyzerUI.exe'))) { Write-Host "Not removed: $Target does not look like an installed PC Crash Analyzer."; exit 3 }
        Remove-Item -Recurse -Force $Target
        Write-Host "Removed $Target (program and its records)."
    } else { Write-Host "Nothing installed at $Target." }
    $data = Join-Path $env:LOCALAPPDATA 'PcCrashAnalyzer'
    if ($RemoveUserData) {
        if (Test-Path $data) { Remove-Item -Recurse -Force $data; Write-Host "Removed $data (API key, executor journal, settings)." }
    } elseif (Test-Path $data) { Write-Host "Kept: $data (API key, executor journal, settings). Run Install.ps1 -Uninstall -RemoveUserData to delete it too." }
    exit 0
}

if (-not (Test-Path (Join-Path $src 'app\CrashAnalyzerUI.exe'))) { Write-Host "Run this from the unpacked package folder (app\CrashAnalyzerUI.exe is missing next to Install.ps1)."; exit 1 }
if ([IO.Path]::GetFullPath($src).TrimEnd('\') -ieq [IO.Path]::GetFullPath($Target).TrimEnd('\')) { Write-Host 'This folder is already the installed copy.'; exit 0 }
$busy = Get-RunningFrom $Target
if ($busy.Count) { Write-Host "Close the app first: $(@($busy | ForEach-Object { $_.Name }) -join ', ') is running from $Target"; exit 2 }

New-Item -ItemType Directory -Force -Path $Target | Out-Null
# /MIR removes files of an older version; the folders named dumps and logs (the user's records) are left as they are.
& robocopy.exe $src $Target /MIR /XD dumps logs game-project /XF installed.txt install.json /R:2 /W:2 /NJH /NJS /NFL /NDL /NP | Out-Null
if ($LASTEXITCODE -ge 8) { Write-Host "Copy failed (robocopy $LASTEXITCODE)."; exit 4 }

$exe = Join-Path $Target 'app\CrashAnalyzerUI.exe'
New-Item -ItemType Directory -Force -Path $menu | Out-Null
New-Shortcut (Join-Path $menu 'PC Crash Analyzer.lnk') $exe $Target 'PC Crash Analyzer'
New-Shortcut (Join-Path $menu 'PC Crash Analyzer (Administrator).lnk') $exe $Target 'PC Crash Analyzer - the collector also records process starts and module loads' -AsAdmin
if (-not $NoDesktop) { New-Shortcut $desk $exe $Target 'PC Crash Analyzer' }

$pkg = $null
try { $pkg = Get-Content (Join-Path $src 'package.json') -Raw -Encoding UTF8 | ConvertFrom-Json } catch { }
[ordered]@{ installed_at = (Get-Date).ToString('o'); version = $(if ($pkg) { $pkg.version } else { $null }); commit = $(if ($pkg) { $pkg.commit } else { $null }); target = '%LOCALAPPDATA%\Programs\PcCrashAnalyzer' } |
    ConvertTo-Json | Set-Content -Path (Join-Path $Target 'install.json') -Encoding UTF8
Write-Host "Installed $(if ($pkg) { $pkg.version }) to $Target"
Write-Host 'Start menu: PC Crash Analyzer  /  PC Crash Analyzer (Administrator)'
Write-Host 'Nothing starts by itself: open the app and press the collector start button when you want it to record.'
exit 0
