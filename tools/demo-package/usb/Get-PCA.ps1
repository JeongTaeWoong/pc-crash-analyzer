# PC Crash Analyzer {VERSION} - download the package from this GitHub release and unpack it into <Desktop>\PCA. ASCII only.
# For a PC without the USB stick (e.g. the presentation PC). Nothing is installed: no administrator rights, no registry,
# nothing starts by itself. Each part is checked against the sha256 written below before it is unpacked.
#
# One line in Windows PowerShell:
#   [Net.ServicePointManager]::SecurityProtocol='Tls12'; iex (irm 'https://github.com/{REPO}/releases/download/{TAG}/Get-PCA.ps1')
# or download this file and run:
#   powershell -NoProfile -ExecutionPolicy Bypass -File Get-PCA.ps1 [-Dest D:\] [-Blender]
#   (-Blender: also the Blender part, 1.7 GB unpacked - only the PC that runs station 2 needs it)
param(
    [string]$Dest = [Environment]::GetFolderPath('Desktop'),
    [switch]$Blender
)
$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$base = 'https://github.com/{REPO}/releases/download/{TAG}/'
$parts = @(@{ Name = '{CORE_ZIP}'; Sha = '{CORE_SHA}' })
if ($Blender) { $parts += @{ Name = '{BLENDER_ZIP}'; Sha = '{BLENDER_SHA}' } }
$rootName = 'PCA'
$exeNames = 'CrashAnalyzerUI', 'BlackBox', 'FaultLab', 'PrintQueueHelper', 'ce-ai', 'ce-exec', 'crash_engine'

$Dest = [IO.Path]::GetFullPath($Dest)
$target = Join-Path $Dest $rootName
$busy = @(Get-Process -Name $exeNames -ErrorAction SilentlyContinue | Where-Object { "$($_.Path)" -like "$target\*" })
if ($busy.Count) { throw "close the app first: $(@($busy | ForEach-Object { $_.Name }) -join ', ') is running from $target" }
$cache = Join-Path $env:TEMP 'pca-download'
New-Item -ItemType Directory -Force -Path $cache, $Dest | Out-Null
$curl = Join-Path $env:SystemRoot 'System32\curl.exe'

foreach ($p in $parts) {
    $f = Join-Path $cache $p.Name
    if ((Test-Path $f) -and (Get-FileHash $f -Algorithm SHA256).Hash -eq $p.Sha) { Write-Host "already downloaded: $($p.Name)"; continue }
    Write-Host "downloading $($p.Name) from github.com ..."
    if (Test-Path $curl) {
        # its own process: curl's progress goes to stderr, which Windows PowerShell 5.1 turns into an error when it is redirected
        $pr = Start-Process -FilePath $curl -ArgumentList @('-L', '--fail', '--retry', '3', '-o', "`"$f`"", ($base + $p.Name)) -NoNewWindow -Wait -PassThru
        if ($pr.ExitCode -ne 0) { throw "download failed (curl $($pr.ExitCode)): $($base + $p.Name)" }
    } else {
        $ProgressPreference = 'SilentlyContinue'      # the progress bar of Windows PowerShell 5.1 makes the download many times slower
        Invoke-WebRequest -UseBasicParsing -Uri ($base + $p.Name) -OutFile $f
    }
    if ((Get-FileHash $f -Algorithm SHA256).Hash -ne $p.Sha) { Remove-Item -Force $f; throw "$($p.Name): sha256 differs - the download is damaged. Run this again." }
}

$destFull = $Dest.TrimEnd('\') + '\'
$targetFull = $target.TrimEnd('\') + '\'
foreach ($p in $parts) {
    $z = [IO.Compression.ZipFile]::OpenRead((Join-Path $cache $p.Name))
    try {
        $files = @($z.Entries | Where-Object { -not $_.FullName.EndsWith('/') -and -not $_.FullName.EndsWith('\') })
        $longest = ($files | ForEach-Object { $_.FullName.Length } | Measure-Object -Maximum).Maximum
        if ($destFull.Length + $longest -gt 250) { throw "paths would reach $($destFull.Length + $longest) characters under $Dest - run again with -Dest C:\ or -Dest D:\" }
        Write-Host "unpacking $($p.Name): $($files.Count) files into $target ..."
        $n = 0
        foreach ($e in $files) {
            $out = [IO.Path]::GetFullPath($destFull + $e.FullName.Replace('/', '\'))
            if (-not $out.StartsWith($targetFull, [StringComparison]::OrdinalIgnoreCase)) { throw "unexpected entry $($e.FullName) (outside $rootName\)" }
            $dir = [IO.Path]::GetDirectoryName($out)
            if (-not [IO.Directory]::Exists($dir)) { [void][IO.Directory]::CreateDirectory($dir) }
            [IO.Compression.ZipFileExtensions]::ExtractToFile($e, $out, $true)
            $n++
            if ($n % 1000 -eq 0) { Write-Host ("  {0} / {1}" -f $n, $files.Count) }
        }
    } finally { $z.Dispose() }
    Remove-Item -Force (Join-Path $cache $p.Name)
}
Write-Host "Done: $target" -ForegroundColor Green
Write-Host 'Next, in that folder: Check.bat (two OK lines) -> Start.bat ([AI settings]: API key) -> the start file you need.'
