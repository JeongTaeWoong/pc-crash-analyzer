# Builds the demo-apps folder for the real-bug stations (Blender, Notepad++, Python - 2026-12-09) from the lab's packages.
# Every program is an official build that was downloaded for the lab scenarios (lab/vm/packages.json: official URL and SHA-256 of each).
#
#   powershell -ExecutionPolicy Bypass -File tools\make-demo-apps.ps1 -Out <folder>\demo-apps [-Packages F:\pca-vm\payload\packages] [-Only blender,npp,python]
#
# Layout (Services/DemoApps.cs): demo-apps\<id>\buggy\  fixed\  work\  [driver.ps1]  installed.txt
# Nothing is installed; the folders are plain copies. The app's demo update only rewrites installed.txt.
param(
    [Parameter(Mandatory = $true)][string]$Out,
    [string]$Packages = 'F:\pca-vm\payload\packages',
    [string[]]$Only = @('blender', 'npp', 'python')
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
function Step([string]$m) { Write-Host ("[{0}] {1}" -f (Get-Date).ToString('HH:mm:ss'), $m) }

function Copy-Dir([string]$from, [string]$to) {
    New-Item -ItemType Directory -Force $to | Out-Null
    # debug symbols (*.pdb) and link libraries (*.lib) are not needed to run - Blender's alone are about 300 MB.
    # *.pem: Blender's own Python carries public CA bundles (certifi); the package check refuses .pem files and the render does not need them
    & robocopy.exe $from $to /E /XF *.pdb *.lib *.pem /R:1 /W:1 /NJH /NJS /NFL /NDL /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy $from -> $to failed ($LASTEXITCODE)" }
}
function Expand-Inner([string]$zip, [string]$inner, [string]$to) {
    # the lab packages hold Tools\<name>\...; take that folder's content
    $tmp = Join-Path $env:TEMP ("demoapps_" + [IO.Path]::GetFileNameWithoutExtension($zip))
    if (Test-Path $tmp) { Remove-Item -Recurse -Force $tmp }
    Expand-Archive $zip $tmp -Force
    Copy-Dir (Join-Path $tmp $inner) $to
    Remove-Item -Recurse -Force $tmp
}
function Assert-Signed([string]$file, [string]$who) {
    $sig = Get-AuthenticodeSignature $file
    if ($sig.Status -ne 'Valid') { Write-Host "  note: $file signature $($sig.Status) (expected $who)" } else { Write-Host "  signed: $($sig.SignerCertificate.Subject -replace ',.*$', '')" }
}

New-Item -ItemType Directory -Force $Out | Out-Null
if ($Only -contains 'blender') {
    Step 'blender 5.1.0 / 5.1.1'
    $d = Join-Path $Out 'blender'
    Copy-Dir (Join-Path $Packages 'src\blender-5.1.0') (Join-Path $d 'buggy')
    Copy-Dir (Join-Path $Packages 'src\blender-5.1.1') (Join-Path $d 'fixed')
    New-Item -ItemType Directory -Force (Join-Path $d 'work') | Out-Null
    Copy-Item (Join-Path $Packages 'src\blender-scene\interior-shot.blend') (Join-Path $d 'work') -Force
    Set-Content (Join-Path $d 'installed.txt') '5.1.0' -NoNewline -Encoding ascii
    Assert-Signed (Join-Path $d 'buggy\blender.exe') 'Blender Foundation'
}
if ($Only -contains 'npp') {
    Step 'notepad++ 8.6.7 / 8.6.8'
    $d = Join-Path $Out 'npp'
    Expand-Inner (Join-Path $Packages 'npp-8.6.7.zip') 'Tools\Notepad++' (Join-Path $d 'buggy')
    Expand-Inner (Join-Path $Packages 'npp-8.6.8.zip') 'Tools\Notepad++' (Join-Path $d 'fixed')
    Copy-Item (Join-Path $repo 'collector\experiments\repro\gui-npp-column.ps1') (Join-Path $d 'driver.ps1') -Force
    Set-Content (Join-Path $d 'installed.txt') '8.6.7' -NoNewline -Encoding ascii
    Assert-Signed (Join-Path $d 'buggy\notepad++.exe') 'Notepad++'
}
if ($Only -contains 'python') {
    Step 'python 3.13.5 / 3.13.6 (official embeddable builds)'
    $d = Join-Path $Out 'python'
    Expand-Inner (Join-Path $Packages 'python-3.13.5.zip') 'Tools\Python313' (Join-Path $d 'buggy')
    Expand-Inner (Join-Path $Packages 'python-3.13.6.zip') 'Tools\Python313' (Join-Path $d 'fixed')
    Set-Content (Join-Path $d 'installed.txt') '3.13.5' -NoNewline -Encoding ascii
    Assert-Signed (Join-Path $d 'buggy\python.exe') 'Python Software Foundation'
}
$mb = [math]::Round(((Get-ChildItem $Out -Recurse -File | Measure-Object Length -Sum).Sum) / 1MB)
Step "done: $Out ($mb MB)"
