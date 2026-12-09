# Create the GitHub release demo-<version> and upload the files of the USB folder (tools\repack-parts.ps1). ASCII only.
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\upload-release.ps1 -Dir dist\PCA-<version> -BodyFile <notes.md> -Tag demo-<version> -Commit <sha> -Title <title>
# A release that exists already only gets the files it does not have. This PC has no gh CLI (2026-12-09).
# The token comes from Git Credential Manager (the credential git already uses for github.com) and stays in memory:
# it is never printed or written to a file. The release is public as soon as it is made - only on the owner's word.
# 2026-12-09: demo-2026.12.09.6 (on the owner's word), notes in docs/handoff.md section 0 (73).
# 2026-12-09 late: demo-2026.12.09.7 (owner: no USB, deliver through GitHub) - tag at 6981770, built from local 9a67107; section 0 (74).
param(
    [Parameter(Mandatory = $true)][string]$Dir,
    [Parameter(Mandatory = $true)][string]$BodyFile,
    [string]$Repo = 'JeongTaeWoong/pc-crash-analyzer',
    [string]$Tag = 'demo-2026.12.09.6',
    [string]$Commit = '6981770',
    [string]$Title = 'PC Crash Analyzer 2026.12.09.6 - demo package (USB parts)'
)
$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
Add-Type -AssemblyName System.Net.Http
function Say([string]$m) { Write-Host ("[{0}] {1}" -f (Get-Date).ToString('HH:mm:ss'), $m) }

$full = (& git -c safe.directory=* -C (Split-Path -Parent $Dir) rev-parse $Commit).Trim()
# the query (no secret in it) goes to git from a file through cmd: a PowerShell pipe and .NET's redirected stdin both put a
# UTF-8 BOM in front of it and git then reports "credential missing protocol field"
$q = Join-Path $env:TEMP ("pca-credq-{0}.txt" -f $PID)
[IO.File]::WriteAllText($q, "protocol=https`nhost=github.com`n`n", (New-Object Text.UTF8Encoding($false)))
try { $cred = cmd /c "git credential fill < `"$q`"" } finally { Remove-Item -Force $q }
$line = @($cred | Where-Object { $_ -like 'password=*' }) | Select-Object -First 1
if (-not $line) { throw 'git credential fill gave no github.com credential' }
$h = New-Object System.Net.Http.HttpClient
try {
    $h.Timeout = [TimeSpan]::FromHours(3)
    $h.DefaultRequestHeaders.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $line.Substring(9))
    $line = $null; $cred = $null
    [void]$h.DefaultRequestHeaders.UserAgent.TryParseAdd('pca-release-upload')
    [void]$h.DefaultRequestHeaders.Accept.TryParseAdd('application/vnd.github+json')

    $r = $h.GetAsync("https://api.github.com/repos/$Repo/releases/tags/$Tag").Result
    if ([int]$r.StatusCode -eq 200) {
        $rel = $r.Content.ReadAsStringAsync().Result | ConvertFrom-Json
        Say "release $Tag exists (id $($rel.id)) - adding the files it does not have"
    } elseif ([int]$r.StatusCode -eq 404) {
        $body = [IO.File]::ReadAllText($BodyFile, [Text.Encoding]::UTF8)
        $json = [ordered]@{ tag_name = $Tag; target_commitish = $full; name = $Title; body = $body; draft = $false; prerelease = $true } | ConvertTo-Json
        $c = New-Object System.Net.Http.StringContent($json, [Text.Encoding]::UTF8, 'application/json')
        $r = $h.PostAsync("https://api.github.com/repos/$Repo/releases", $c).Result
        if (-not $r.IsSuccessStatusCode) { throw "creating the release: $([int]$r.StatusCode) $($r.Content.ReadAsStringAsync().Result)" }
        $rel = $r.Content.ReadAsStringAsync().Result | ConvertFrom-Json
        Say "release created: $($rel.html_url) (tag $Tag at $($full.Substring(0, 7)))"
    } else { throw "reading the release: $([int]$r.StatusCode) $($r.Content.ReadAsStringAsync().Result)" }

    $have = @($rel.assets | ForEach-Object { $_.name })
    $files = @(Get-ChildItem $Dir -File | Sort-Object Length)        # the small files first, Blender last
    foreach ($f in $files) {
        if ($have -contains $f.Name) { Say "  already there: $($f.Name)"; continue }
        $type = switch ($f.Extension) { '.zip' { 'application/zip' } '.txt' { 'text/plain' } default { 'application/octet-stream' } }
        $fs = [IO.File]::OpenRead($f.FullName)
        try {
            $sc = New-Object System.Net.Http.StreamContent($fs, 1048576)
            $sc.Headers.ContentType = New-Object System.Net.Http.Headers.MediaTypeHeaderValue($type)
            $sc.Headers.ContentLength = $f.Length
            $url = "https://uploads.github.com/repos/$Repo/releases/$($rel.id)/assets?name=$([Uri]::EscapeDataString($f.Name))"
            Say ("  uploading {0} ({1:N0} MB) ..." -f $f.Name, ($f.Length / 1MB))
            $sw = [Diagnostics.Stopwatch]::StartNew()
            $r = $h.PostAsync($url, $sc).Result
            if (-not $r.IsSuccessStatusCode) { throw "uploading $($f.Name): $([int]$r.StatusCode) $($r.Content.ReadAsStringAsync().Result)" }
            $a = $r.Content.ReadAsStringAsync().Result | ConvertFrom-Json
            if ([long]$a.size -ne $f.Length) { throw "$($f.Name): GitHub holds $($a.size) bytes, the file has $($f.Length)" }
            Say ("  done {0} in {1:N0} s" -f $f.Name, $sw.Elapsed.TotalSeconds)
        } finally { $fs.Dispose() }
    }
    $r = $h.GetAsync("https://api.github.com/repos/$Repo/releases/$($rel.id)").Result
    $rel = $r.Content.ReadAsStringAsync().Result | ConvertFrom-Json
    Say "release: $($rel.html_url)"
    foreach ($a in $rel.assets) { Say ("  {0}  {1:N1} MB  {2}" -f $a.name, ($a.size / 1MB), $a.state) }
} finally { $h.Dispose() }
