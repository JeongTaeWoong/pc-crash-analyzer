# Level 2 test kit for the lab VMs (2026-12-10). ASCII only. Runs on the host, changes nothing on it besides writing -Out.
#
#   powershell -ExecutionPolicy Bypass -File lab\vm\lv2-test\build.ps1 [-Bundle <unpacked product bundle>] [-Out F:\pca-vm\driver-test\lv2-kit]
#
# Puts into -Out: the three lab programs (PcaLabSvc.exe = a service that does nothing, PcaLabApp.exe = a program that only waits,
# PcaLabCheck.exe = exit 0 while the service runs), ce-exec from the product bundle as a zip, three diagnoses the bundle's own
# engine makes from its example snapshots (their level 2 steps name products the guest does not have: used for refusals and
# "target not found"), the guest script, and versions.txt with the SHA-256 of the executor and the engine.
param(
    [string]$Bundle = 'F:\2026CAU\Capstone2\pc-crash-analyzer\dist\PcCrashAnalyzer-2026.12.09.7-win-x64',
    [string]$Out = 'F:\pca-vm\driver-test\lv2-kit'
)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$repo = (Resolve-Path (Join-Path $here '..\..\..')).Path
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$ceDir = Join-Path $Bundle 'executor\CeExec\bin\Release\net8.0-windows'
$engine = Join-Path $Bundle 'engine\build\Release\crash_engine.exe'
foreach ($p in $csc, (Join-Path $ceDir 'ce-exec.exe'), $engine) { if (-not (Test-Path $p)) { throw "Not found: $p" } }
if (Test-Path $Out) { Remove-Item -Recurse -Force $Out }
New-Item -ItemType Directory -Force -Path $Out | Out-Null

& $csc /nologo /target:exe /reference:System.ServiceProcess.dll ('/out:' + (Join-Path $Out 'PcaLabSvc.exe')) (Join-Path $here 'PcaLabSvc.cs')
if ($LASTEXITCODE -ne 0) { throw 'csc failed: PcaLabSvc' }
& $csc /nologo /target:winexe ('/out:' + (Join-Path $Out 'PcaLabApp.exe')) (Join-Path $here 'PcaLabApp.cs')
if ($LASTEXITCODE -ne 0) { throw 'csc failed: PcaLabApp' }
& $csc /nologo /target:exe /reference:System.ServiceProcess.dll ('/out:' + (Join-Path $Out 'PcaLabCheck.exe')) (Join-Path $here 'PcaLabCheck.cs')
if ($LASTEXITCODE -ne 0) { throw 'csc failed: PcaLabCheck' }

Compress-Archive -Path (Join-Path $ceDir '*') -DestinationPath (Join-Path $Out 'ce-exec.zip') -CompressionLevel Fastest

# diagnoses made by the bundle's engine from its example snapshots (nothing is changed in them)
$samples = Join-Path $repo 'engine\data\samples'
$diagDir = Join-Path $Out 'engine-diag'
New-Item -ItemType Directory -Force -Path $diagDir | Out-Null
foreach ($s in 's1_anticheat_crash', 's2_finsec_input_loss', 's3_av_launch_fail') {
    Copy-Item (Join-Path $samples "$s.json") (Join-Path $diagDir "$s.snapshot.json")
    & $engine diagnose (Join-Path $samples "$s.json") --mode auto --json (Join-Path $diagDir "$s.diag.json") | Out-Null
    if (-not (Test-Path (Join-Path $diagDir "$s.diag.json"))) { throw "the engine wrote no diagnosis for $s" }
}

Copy-Item (Join-Path $here 'guest-lv2-test.ps1') $Out -Force

$pkg = Get-Content (Join-Path $Bundle 'package.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$lines = @("bundle: $($pkg.name)  version $($pkg.version)  built_at $($pkg.built_at)  commit $($pkg.commit)  uncommitted_changes $($pkg.uncommitted_changes)")
foreach ($f in (Join-Path $ceDir 'ce-exec.exe'), (Join-Path $ceDir 'ce-exec.dll'), $engine) {
    $lines += ('{0}  {1}' -f (Get-FileHash $f -Algorithm SHA256).Hash, (Split-Path $f -Leaf))
}
foreach ($f in 'PcaLabSvc.exe', 'PcaLabApp.exe', 'PcaLabCheck.exe', 'ce-exec.zip') {
    $lines += ('{0}  {1}' -f (Get-FileHash (Join-Path $Out $f) -Algorithm SHA256).Hash, $f)
}
[IO.File]::WriteAllLines((Join-Path $Out 'versions.txt'), $lines)
$lines | ForEach-Object { Write-Host $_ }
Write-Host "kit: $Out"
