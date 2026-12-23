# PC Crash Analyzer - unpack the package parts next to this file into <Dest>\PCA. ASCII only.
#
#   Unpack.bat                 the core part only (every PC: stations 1, 3-10 and the presentation PC)
#   Unpack-Blender.bat         the core part and the Blender part (only the PC that runs station 2)
#   Unpack.bat D:\             the same into D:\PCA (a short path, or a drive that a restore program does not reset)
#   powershell -NoProfile -ExecutionPolicy Bypass -File Unpack.ps1 [-Dest <folder>] [-Blender] [-NoHash]
#
# Why not Explorer's "Extract All": it unpacks 13,000 Blender files slowly and, by default, into a folder named after the zip,
# which made the paths of the 2026.12.09.6 zip longer than Windows' 260 characters. This script checks the sha256 of each part,
# checks that no path gets too long, and unpacks all parts into one folder. Nothing is installed, nothing is started.
param(
    [string]$Dest = [Environment]::GetFolderPath('Desktop'),
    [switch]$Blender,
    [switch]$NoHash
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$here = $PSScriptRoot
$rootName = 'PCA'
$exeNames = 'CrashAnalyzerUI', 'BlackBox', 'FaultLab', 'PrintQueueHelper', 'ce-ai', 'ce-exec', 'crash_engine'

function Stop-With([string]$m) { Write-Host ''; Write-Host "STOPPED: $m" -ForegroundColor Red; exit 1 }

$all = @(Get-ChildItem $here -Filter 'PCA-*.zip' | Sort-Object Name)
$core = @($all | Where-Object { $_.Name -like '*-core.zip' })
$blend = @($all | Where-Object { $_.Name -like '*-blender.zip' })
$parts = @($core)
if ($Blender) {
    if (-not $blend.Count) { Stop-With "no PCA-*-blender.zip next to this file ($here)" }
    $parts += $blend
}
if (-not $parts.Count) { Stop-With "no PCA-*-core.zip next to this file ($here)" }

$Dest = [IO.Path]::GetFullPath($Dest)
$target = Join-Path $Dest $rootName
Write-Host "Unpacking into $target"
if (-not (Test-Path $Dest)) { New-Item -ItemType Directory -Force -Path $Dest | Out-Null }

# the app or the collector running from that folder would keep files locked
$busy = @(Get-Process -Name $exeNames -ErrorAction SilentlyContinue | Where-Object { "$($_.Path)" -like "$target\*" })
if ($busy.Count) { Stop-With "close the app first: $(@($busy | ForEach-Object { $_.Name }) -join ', ') is running from $target" }

# sha256 of each part against SHA256SUMS.txt (a damaged USB copy is found here, not halfway through the demo)
$sums = @{}
$sumFile = Join-Path $here 'SHA256SUMS.txt'
if (Test-Path $sumFile) {
    foreach ($l in Get-Content $sumFile) { if ($l -match '^([0-9A-Fa-f]{64})\s+\*?(\S.*)$') { $sums[$matches[2].Trim()] = $matches[1].ToUpperInvariant() } }
}
foreach ($p in $parts) {
    if ($NoHash) { break }
    if (-not $sums.ContainsKey($p.Name)) { Write-Host "  (no sha256 for $($p.Name) in SHA256SUMS.txt - not checked)"; continue }
    Write-Host "  checking $($p.Name) ($([math]::Round($p.Length / 1MB)) MB) ..."
    $h = (Get-FileHash $p.FullName -Algorithm SHA256).Hash
    if ($h -ne $sums[$p.Name]) { Stop-With "$($p.Name) is damaged (sha256 differs). Copy it to the USB stick again." }
}

# path length: Windows programs stop at 260 characters
$limit = 250
foreach ($p in $parts) {
    $z = [IO.Compression.ZipFile]::OpenRead($p.FullName)
    try {
        $longest = ($z.Entries | ForEach-Object { $_.FullName.Length } | Measure-Object -Maximum).Maximum
        if ($Dest.TrimEnd('\').Length + 1 + $longest -gt $limit) {
            Stop-With "paths in $($p.Name) would reach $($Dest.TrimEnd('\').Length + 1 + $longest) characters under $Dest. Use a shorter folder: Unpack.bat C:\ or Unpack.bat D:\"
        }
    } finally { $z.Dispose() }
}

$destFull = $Dest.TrimEnd('\') + '\'
$targetFull = $target.TrimEnd('\') + '\'
$sw = [Diagnostics.Stopwatch]::StartNew()
foreach ($p in $parts) {
    $z = [IO.Compression.ZipFile]::OpenRead($p.FullName)
    try {
        $n = 0; $files = @($z.Entries | Where-Object { -not $_.FullName.EndsWith('/') -and -not $_.FullName.EndsWith('\') })
        Write-Host "  unpacking $($p.Name): $($files.Count) files ..."
        foreach ($e in $files) {
            $out = [IO.Path]::GetFullPath($destFull + $e.FullName.Replace('/', '\'))
            if (-not $out.StartsWith($targetFull, [StringComparison]::OrdinalIgnoreCase)) { Stop-With "unexpected entry $($e.FullName) (outside $rootName\)" }
            $dir = [IO.Path]::GetDirectoryName($out)
            if (-not [IO.Directory]::Exists($dir)) { [void][IO.Directory]::CreateDirectory($dir) }
            [IO.Compression.ZipFileExtensions]::ExtractToFile($e, $out, $true)
            $n++
            if ($n % 1000 -eq 0) { Write-Host ("    {0} / {1}" -f $n, $files.Count) }
        }
    } finally { $z.Dispose() }
}
Write-Host ("Done in {0:N0} s: {1}" -f $sw.Elapsed.TotalSeconds, $target) -ForegroundColor Green
Write-Host ''
Write-Host 'Next, in that folder:'
Write-Host '  1. Check.bat       - two OK lines (FAIL: do not use this PC)'
Write-Host '  2. Start.bat       - [AI settings]: enter the API key, close the app'
Write-Host '  3. the start file of this PC''s number (Station-1 ... Station-8, Hardware-*) - see README-USB.txt'
if (-not $Blender -and $blend.Count) { Write-Host '  (Blender was not unpacked - only the station-2 PC needs it: Unpack-Blender.bat)' }
exit 0
