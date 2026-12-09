# Split a package zip made by tools\package-demo.ps1 into parts under a short root folder, for USB copies and slow PCs. ASCII only.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\repack-parts.ps1 -Zip dist\PcCrashAnalyzer-2026.12.09.6-win-x64.zip
#
# Why (2026-12-09, package 2026.12.09.6): the one zip held 15,407 files under 'PcCrashAnalyzer-<version>-win-x64\' (37 characters).
# Blender's bundled Python has files 166 characters deep inside the package (site-packages\pkg_resources\tests\data\...), so
# unpacking with Explorer - which by default unpacks into a folder named after the zip and so repeats those 37 characters - passed
# Windows' 260-character limit and failed. Blender (5.1.0 and 5.1.1, for station 2 only) is also 1.76 GB of the 2.69 GB unpacked.
# The result, in dist\PCA-<version>\ (dist\ is not committed):
#   PCA-<version>-core.zip      everything but Blender under PCA\ : app, engine, collector, executor, AI tool, Godot, Notepad++,
#                               Python, launchers - every test PC and the presentation PC
#   PCA-<version>-blender.zip   PCA\demo-apps\blender\ - only the PC that runs station 2
#   Unpack.bat / Unpack-Blender.bat / Unpack.ps1   unpack the parts next to them into <Desktop>\PCA (sha256 and path length first)
#   Get-PCA.ps1                 the same from a GitHub release (tag demo-<version>), for a PC without the USB stick
#   SHA256SUMS.txt, README-USB.txt (Korean: which PC needs which part, what to run on each station)
# The files are copied out of the zip unchanged: the zip is what package-demo.ps1 checked, while the dist folder beside it may
# hold records made later by running the app from it. Entry names get forward slashes (the zip specification; the zips that
# Windows PowerShell 5.1 writes use backslashes).
param(
    [Parameter(Mandatory = $true)][string]$Zip,
    [string]$Out,
    [string]$GitHubRepo = 'JeongTaeWoong/pc-crash-analyzer'
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$root = Split-Path -Parent $PSScriptRoot
$tpl = Join-Path $PSScriptRoot 'demo-package\usb'
$rootName = 'PCA'
function Step([string]$m) { Write-Host ("[{0}] {1}" -f (Get-Date).ToString('HH:mm:ss'), $m) }
function Write-Crlf([string]$path, [string]$text, [Text.Encoding]$enc) { [IO.File]::WriteAllText($path, $text.Replace("`r`n", "`n").Replace("`n", "`r`n"), $enc) }

$zipFull = (Resolve-Path $Zip).Path
$src = [IO.Compression.ZipFile]::OpenRead($zipFull)
try {
    $pj = @($src.Entries | Where-Object { $_.FullName -match '^[^\\/]+[\\/]package\.json$' })
    if ($pj.Count -ne 1) { throw "no <folder>\package.json in ${zipFull}: not a package made by tools\package-demo.ps1" }
    $r = New-Object IO.StreamReader($pj[0].Open()); $pkg = $r.ReadToEnd() | ConvertFrom-Json; $r.Dispose()
    $version = "$($pkg.version)"
    if ($version -notmatch '^[0-9][0-9.]*$') { throw "unexpected version in package.json: $version" }
    if (-not $Out) { $Out = Join-Path $root "dist\PCA-$version" }
    if (Test-Path $Out) { Remove-Item -Recurse -Force $Out }
    New-Item -ItemType Directory -Force -Path $Out | Out-Null
    $names = [ordered]@{ core = "PCA-$version-core.zip"; blender = "PCA-$version-blender.zip" }
    $stat = @{}
    $arc = @{}
    foreach ($k in $names.Keys) {
        $fs = [IO.File]::Open((Join-Path $Out $names[$k]), [IO.FileMode]::CreateNew)
        $arc[$k] = New-Object IO.Compression.ZipArchive($fs, [IO.Compression.ZipArchiveMode]::Create)
        $stat[$k] = @{ files = 0; bytes = [long]0; longest = 0 }
    }
    try {
        $all = @($src.Entries)
        Step "$($all.Count) entries in $(Split-Path -Leaf $zipFull) (version $version)"
        $n = 0
        foreach ($e in $all) {
            $name = $e.FullName.Replace('\', '/')
            $i = $name.IndexOf('/')
            $rel = $(if ($i -ge 0) { $name.Substring($i + 1) } else { '' })
            if ($rel -eq '' -or $rel.EndsWith('/')) { continue }                  # folder entries: the files make their folders
            $segs = $rel.Split('/')
            $leaf = $segs[-1]
            if (@($segs | Where-Object { $_ -in 'dumps', 'logs' }).Count -or $leaf -in 'engine-snapshot.json', 'ai-key.bin' -or
                [IO.Path]::GetExtension($leaf) -in '.dmp', '.etl', '.pem', '.apikey') { throw "the package holds a file that must not travel: $rel" }
            $k = $(if ($rel.StartsWith('demo-apps/blender/', [StringComparison]::OrdinalIgnoreCase)) { 'blender' } else { 'core' })
            $newName = "$rootName/$rel"
            $ne = $arc[$k].CreateEntry($newName, [IO.Compression.CompressionLevel]::Optimal)
            $ne.LastWriteTime = $e.LastWriteTime
            $in = $e.Open(); $o = $ne.Open()
            try { $in.CopyTo($o) } finally { $o.Dispose(); $in.Dispose() }
            $stat[$k].files++; $stat[$k].bytes += $e.Length
            if ($newName.Length -gt $stat[$k].longest) { $stat[$k].longest = $newName.Length }
            $n++
            if ($n % 2000 -eq 0) { Step "  $n files" }
        }
    } finally { foreach ($a in $arc.Values) { $a.Dispose() } }
} finally { $src.Dispose() }

# the parts must hold every file of the package, once
$sum = 0; foreach ($k in $names.Keys) { $sum += $stat[$k].files }
$z = [IO.Compression.ZipFile]::OpenRead($zipFull)
try { $want = @($z.Entries | Where-Object { -not ($_.FullName.EndsWith('\') -or $_.FullName.EndsWith('/')) }).Count } finally { $z.Dispose() }
if ($sum -ne $want) { throw "the parts hold $sum files, the package $want" }
foreach ($k in $names.Keys) {
    $z = [IO.Compression.ZipFile]::OpenRead((Join-Path $Out $names[$k]))
    try { if ($z.Entries.Count -ne $stat[$k].files) { throw "$($names[$k]): $($z.Entries.Count) entries read back, $($stat[$k].files) written" } } finally { $z.Dispose() }
}

$hash = @{}; $mb = @{}
$lines = foreach ($k in $names.Keys) {
    $f = Join-Path $Out $names[$k]
    $hash[$k] = (Get-FileHash $f -Algorithm SHA256).Hash
    $mb[$k] = [math]::Round((Get-Item $f).Length / 1MB)
    "$($hash[$k])  $($names[$k])"
}
Write-Crlf (Join-Path $Out 'SHA256SUMS.txt') (($lines -join "`n") + "`n") ([Text.Encoding]::ASCII)

$tag = "demo-$version"
$fill = {
    param([string]$t)
    $t.Replace('{VERSION}', $version).Replace('{TAG}', $tag).Replace('{REPO}', $GitHubRepo).
      Replace('{CORE_ZIP}', $names.core).Replace('{CORE_SHA}', $hash.core).Replace('{CORE_MB}', "$($mb.core)").
      Replace('{CORE_UNPACKED_MB}', "$([math]::Round($stat.core.bytes / 1MB))").
      Replace('{BLENDER_ZIP}', $names.blender).Replace('{BLENDER_SHA}', $hash.blender).Replace('{BLENDER_MB}', "$($mb.blender)").
      Replace('{BLENDER_UNPACKED_MB}', "$([math]::Round($stat.blender.bytes / 1MB))")
}
$ascii = [Text.Encoding]::ASCII
foreach ($f in 'Unpack.bat', 'Unpack-Blender.bat', 'Unpack.ps1') { Write-Crlf (Join-Path $Out $f) ([IO.File]::ReadAllText((Join-Path $tpl $f), $ascii)) $ascii }
Write-Crlf (Join-Path $Out 'Get-PCA.ps1') (& $fill ([IO.File]::ReadAllText((Join-Path $tpl 'Get-PCA.ps1'), $ascii))) $ascii
Write-Crlf (Join-Path $Out 'README-USB.txt') (& $fill ([IO.File]::ReadAllText((Join-Path $tpl 'README-USB.txt'), [Text.Encoding]::UTF8))) (New-Object Text.UTF8Encoding($true))
foreach ($f in 'Get-PCA.ps1', 'README-USB.txt') {
    $t = [IO.File]::ReadAllText((Join-Path $Out $f))
    if ($t -match '\{[A-Z_]+\}') { throw "$f still holds a placeholder: $($matches[0])" }
    if ($t.IndexOf($env:USERNAME, [StringComparison]::OrdinalIgnoreCase) -ge 0) { throw "$f names this PC's user" }
}

foreach ($k in $names.Keys) {
    Step ("{0}: {1} MB, {2} files, {3:N0} MB unpacked, longest path inside {4} characters, sha256 {5}" -f $names[$k], $mb[$k], $stat[$k].files, ($stat[$k].bytes / 1MB), $stat[$k].longest, $hash[$k].Substring(0, 16))
}
Step "done: $Out"
