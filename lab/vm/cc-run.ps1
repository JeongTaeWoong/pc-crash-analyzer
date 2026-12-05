# Runs the REAL Claude Code (the user's own claude.exe, headless) inside a running lab guest and brings back what it did
# (added 2026-12-06). ASCII only.
#
# Why: the owner asked that the presentation compare three ways of finding a cause for the same incident - telling an
# LLM the symptom, "Claude Code installed on the PC" investigating after the fact, and the product. The comparison of
# 2026-12-03 (agent-tool.ps1 + eval\agent_posthoc.py) used an API loop with one read-only tool, not Claude Code itself.
# This is the real thing: the binary is copied into the guest, the person's sentence is given on standard input and the
# whole stream (every command it ran and what came back) is saved.
#
#   powershell -ExecutionPolicy Bypass -File lab\vm\cc-run.ps1 -Name office1 -PromptFile <utf-8 text> -OutDir <host folder>
#                                                               [-Model claude-sonnet-5-5] [-MaxTurns 40] [-TimeoutSec 600]
#
# - Lab code: runs only in a throw-away clone that is put back to its checkpoint afterwards. Nothing here is collector or
#   product code.
# - The API key is read from the host user's environment and handed to the guest as an argument of the remote session
#   (memory only): it is not written to any file on the host or in the guest, and not printed.
# - Claude Code runs with its permission prompts off (there is nobody in the guest to answer them). It may run any
#   command; the prompt asks it to look only. Web search stays on - a person's Claude Code has it too.
# - PAID: the cost Claude Code reports (total_cost_usd) is printed in the last line; eval\cc_posthoc.py puts it in the ledger.
param(
    [Parameter(Mandatory = $true)][string]$Name,
    [Parameter(Mandatory = $true)][string]$PromptFile,
    [Parameter(Mandatory = $true)][string]$OutDir,
    [string]$Model = 'claude-sonnet-5-5',
    [int]$MaxTurns = 40,
    [int]$TimeoutSec = 600,
    [string]$ClaudeExe = (Join-Path $env:USERPROFILE '.local\bin\claude.exe'),
    [string]$Root
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
. (Join-Path $PSScriptRoot 'VmLib.ps1')
$cfg = Get-VmConfig $Root
$vmName = Get-CloneVmName $cfg $Name
if ((Get-VM -Name $vmName -ErrorAction Stop).State -ne 'Running') { Write-Output "CC_ERROR: $vmName is not running"; exit 2 }
if (-not (Test-Path $ClaudeExe)) { Write-Output "CC_ERROR: no Claude Code binary at $ClaudeExe"; exit 2 }
$key = [Environment]::GetEnvironmentVariable('ANTHROPIC_API_KEY', 'User')
if (-not $key) { $key = $env:ANTHROPIC_API_KEY }
if (-not $key) { Write-Output 'CC_ERROR: no API key in the host environment'; exit 2 }
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$cred = Get-GuestCredential
$s = New-PSSession -VMName $vmName -Credential $cred
try {
    $g = Invoke-Command -Session $s -ScriptBlock {
        $bin = Join-Path $env:USERPROFILE '.local\bin'
        $work = Join-Path $env:TEMP 'cc-run'
        New-Item -ItemType Directory -Force -Path $bin, $work | Out-Null
        Get-ChildItem $work -File -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
        [pscustomobject]@{ Exe = (Join-Path $bin 'claude.exe'); Work = $work; Have = (Test-Path (Join-Path $bin 'claude.exe')) }
    }
    if (-not $g.Have) { Copy-Item -ToSession $s -Path $ClaudeExe -Destination $g.Exe -Force }
    Copy-Item -ToSession $s -Path $PromptFile -Destination (Join-Path $g.Work 'prompt.txt') -Force
    $r = Invoke-Command -Session $s -ArgumentList $key, $g.Exe, $g.Work, $Model, $MaxTurns, $TimeoutSec -ScriptBlock {
        param($k, $exe, $work, $model, $maxTurns, $timeoutSec)
        $env:ANTHROPIC_API_KEY = $k
        $env:DISABLE_AUTOUPDATER = '1'
        Set-Location $env:USERPROFILE
        $ver = (& $exe --version 2>&1 | Select-Object -First 1) -as [string]
        # cmd does the redirection: bytes in, bytes out - PowerShell 5.1 would re-encode the Korean text
        $line = "`"$exe`" -p --model $model --output-format stream-json --verbose --max-turns $maxTurns --dangerously-skip-permissions < `"$work\prompt.txt`" > `"$work\out.jsonl`" 2> `"$work\err.txt`""
        $t0 = Get-Date
        # /s: cmd takes off exactly the first and the last quote, so the line inside keeps its own quotes
        $p = Start-Process -FilePath $env:ComSpec -ArgumentList ('/d /s /c "' + $line + '"') -PassThru -WindowStyle Hidden
        $done = $p.WaitForExit($timeoutSec * 1000)
        if (-not $done) { & taskkill.exe /PID $p.Id /T /F 2>&1 | Out-Null }
        $env:ANTHROPIC_API_KEY = $null
        [pscustomobject]@{ Version = $ver; TimedOut = (-not $done); ExitCode = $(if ($done) { $p.ExitCode } else { -1 }); Seconds = [math]::Round(((Get-Date) - $t0).TotalSeconds, 1) }
    }
    Copy-Item -FromSession $s -Path (Join-Path $g.Work 'out.jsonl') -Destination (Join-Path $OutDir 'stream.jsonl') -Force -ErrorAction SilentlyContinue
    Copy-Item -FromSession $s -Path (Join-Path $g.Work 'err.txt') -Destination (Join-Path $OutDir 'stderr.txt') -Force -ErrorAction SilentlyContinue
    Invoke-Command -Session $s -ArgumentList $g.Work -ScriptBlock { param($w) Remove-Item $w -Recurse -Force -ErrorAction SilentlyContinue }
    Write-Output ("CC_DONE " + (ConvertTo-Json ([pscustomobject]@{ version = $r.Version; timed_out = $r.TimedOut; exit_code = $r.ExitCode; seconds = $r.Seconds; model = $Model; max_turns = $MaxTurns }) -Compress))
} finally {
    Remove-PSSession $s
}
