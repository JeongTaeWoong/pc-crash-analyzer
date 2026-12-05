# PCA test driver kit - lab VMs only (2026-12-05). ASCII only.
#
#   powershell -ExecutionPolicy Bypass -File lab\vm\driver-test\build.ps1 [-Out F:\pca-vm\driver-test]
#
# Builds two INF-only driver packages for the virtual device ROOT\PCATEST (v1 = 1.0.0.0, v2 = 2.0.0.0), each with a catalog
# signed by a lab test certificate (CN=PCA Lab Driver Test, kept in CurrentUser\My of this account, never exported with its key),
# and the two lab tools (PcaDevTool.exe creates the device, PcaDeviceApp.exe is the program that crashes with driver 2.x).
# Only the guest trusts the certificate (guest-setup.ps1 imports the .cer there). Nothing is installed on this PC.
param([string]$Out = 'F:\pca-vm\driver-test')
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$sdk = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin' -Directory | Where-Object { Test-Path (Join-Path $_.FullName 'x64\makecat.exe') } |
    Sort-Object Name -Descending | Select-Object -First 1
if (-not $sdk) { throw 'Windows SDK (makecat.exe, signtool.exe) not found' }
$makecat = Join-Path $sdk.FullName 'x64\makecat.exe'
$signtool = Join-Path $sdk.FullName 'x64\signtool.exe'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
New-Item -ItemType Directory -Force -Path $Out | Out-Null

$subject = 'CN=PCA Lab Driver Test (lab VMs only)'
$cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -eq $subject } | Select-Object -First 1
if (-not $cert) {
    $cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject $subject -CertStoreLocation Cert:\CurrentUser\My -KeyExportPolicy NonExportable -NotAfter (Get-Date).AddYears(1)
}
Export-Certificate -Cert $cert -FilePath (Join-Path $Out 'pca-lab-driver-test.cer') -Force | Out-Null

foreach ($v in @(@{ Name = 'v1'; Version = '1.0.0.0'; Date = '11/01/2026' }, @{ Name = 'v2'; Version = '2.0.0.0'; Date = '12/01/2026' })) {
    $dir = Join-Path $Out ('pkg\' + $v.Name)
    if (Test-Path $dir) { Remove-Item -Recurse -Force $dir }
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $inf = (Get-Content (Join-Path $here 'pcatest.inf.template') -Raw -Encoding UTF8).Replace('{VERSION}', $v.Version).Replace('{DATE}', $v.Date)
    # INF files are read as UTF-16 LE with BOM when they carry non-ASCII comments
    [IO.File]::WriteAllText((Join-Path $dir 'pcatest.inf'), $inf, (New-Object Text.UnicodeEncoding($false, $true)))
    $cdf = @"
[CatalogHeader]
Name=pcatest.cat
ResultDir=$dir
PublicVersion=0x0000001
EncodingType=0x00010001
CATATTR1=0x10010001:OSAttr:2:10.0
[CatalogFiles]
<hash>pcatest.inf=$dir\pcatest.inf
<hash>pcatest.infATTR1=0x10010001:File:pcatest.inf
"@
    $cdfPath = Join-Path $dir 'pcatest.cdf'
    [IO.File]::WriteAllText($cdfPath, $cdf, [Text.Encoding]::ASCII)
    & $makecat -v $cdfPath | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "makecat failed for $($v.Name)" }
    Remove-Item $cdfPath
    & $signtool sign /q /fd SHA256 /sha1 $cert.Thumbprint /s My (Join-Path $dir 'pcatest.cat') | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "signtool failed for $($v.Name)" }
    Write-Host "package $($v.Name) $($v.Version): $dir"
}

$toolOut = '/out:' + (Join-Path $Out 'PcaDevTool.exe')
& $csc /nologo /target:exe $toolOut (Join-Path $here 'PcaDevTool.cs')
if ($LASTEXITCODE -ne 0) { throw 'csc failed: PcaDevTool' }
$appOut = '/out:' + (Join-Path $Out 'PcaDeviceApp.exe')
& $csc /nologo /target:exe /reference:System.Management.dll $appOut (Join-Path $here 'PcaDeviceApp.cs')
if ($LASTEXITCODE -ne 0) { throw 'csc failed: PcaDeviceApp' }
Copy-Item (Join-Path $here 'guest-setup.ps1') $Out -Force
Write-Host "tools: $Out\PcaDevTool.exe, $Out\PcaDeviceApp.exe"
Write-Host "certificate (public part only): $Out\pca-lab-driver-test.cer  thumbprint $($cert.Thumbprint)"
