# The ONE tool of the post-hoc agent comparison (eval\agent_posthoc.py, added 2026-12-03): runs one READ-ONLY
# PowerShell command inside a lab guest and prints what it wrote. ASCII only.
#
# Why this exists: the 11/20 feedback asked how the product compares with "an AI agent that simply looks at the PC"
# (a chat assistant or desktop agent with shell access). This tool is that agent's hands. It is lab code: nothing here
# is collector code and nothing here is part of the product.
#
#   powershell -ExecutionPolicy Bypass -File lab\vm\agent-tool.ps1 -Name office1 -CommandFile <text file> [-TimeoutSec 60]
#   powershell -ExecutionPolicy Bypass -File lab\vm\agent-tool.ps1 -Name office1 -Prepare      # once, before the agent starts
#
# Read-only is enforced in the guest, by code, before anything runs:
#   - the text is parsed; every command in it must be on the list below (Get-*, formatting and filtering cmdlets, and a
#     few query-only system tools whose first argument is checked);
#   - no redirection to a file, no command whose name is not a plain word (& $x, . $x), no script files;
#   - it runs in ConstrainedLanguage mode (no .NET method calls that could write, no Add-Type, no COM);
#   - a time limit and an output limit.
# A refused command is answered with REFUSED and the reason, so the agent can ask differently.
#
# -Prepare removes what the test bench left in the guest (C:\lab with the collector's own records, and the task files
# of an alias run) so that the agent cannot read the product's evidence or the lab's answer. It deletes lab files in a
# throw-away clone only.
param(
    [Parameter(Mandatory = $true)][string]$Name,
    [string]$CommandFile,
    [switch]$Prepare,
    [int]$TimeoutSec = 60,
    [int]$MaxChars = 6000,
    [string]$Root
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)   # the caller (Python) reads UTF-8; guest text may be Korean
. (Join-Path $PSScriptRoot 'VmLib.ps1')
$cfg = Get-VmConfig $Root
$vmName = Get-CloneVmName $cfg $Name
if ((Get-VM -Name $vmName -ErrorAction Stop).State -ne 'Running') { Write-Output "TOOL_ERROR: $vmName is not running"; exit 2 }
$cred = Get-GuestCredential

if ($Prepare) {
    $r = Invoke-Command -VMName $vmName -Credential $cred -ScriptBlock {
        $gone = @()
        Get-Process BlackBox, FaultLab -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
        Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object { $_.TaskName -like 'pca-*' -or $_.TaskName -like 'lab-*' } | ForEach-Object { try { Unregister-ScheduledTask -TaskName $_.TaskName -Confirm:$false; $gone += "task $($_.TaskName)" } catch { } }
        if (Test-Path 'C:\lab') { Remove-Item 'C:\lab' -Recurse -Force -ErrorAction SilentlyContinue; $gone += 'C:\lab' }
        foreach ($f in @(Get-ChildItem 'C:\Program Files', 'C:\Program Files (x86)' -Recurse -Depth 2 -Filter 'task.cfg' -File -ErrorAction SilentlyContinue)) { Remove-Item $f.FullName -Force -ErrorAction SilentlyContinue; $gone += $f.FullName }
        "prepared: removed $($gone -join ', '); C:\lab still there: $(Test-Path 'C:\lab'); time in the guest: $((Get-Date).ToString('yyyy-MM-dd HH:mm:ss'))"
    }
    Write-Output $r
    exit 0
}

if (-not $CommandFile -or -not (Test-Path $CommandFile)) { Write-Output 'TOOL_ERROR: no command file'; exit 2 }
$text = Get-Content $CommandFile -Raw -Encoding UTF8
if (-not "$text".Trim()) { Write-Output 'REFUSED: empty command'; exit 0 }

$out = Invoke-Command -VMName $vmName -Credential $cred -ArgumentList $text, $TimeoutSec, $MaxChars -ScriptBlock {
    param([string]$text, [int]$timeoutSec, [int]$maxChars)
    $tokens = $null; $errs = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseInput($text, [ref]$tokens, [ref]$errs)
    if ($errs.Count) { return "REFUSED: the command does not parse: $($errs[0].Message)" }

    $cmdlets = @('Select-Object', 'Where-Object', 'Sort-Object', 'Group-Object', 'Measure-Object', 'ForEach-Object', 'Format-Table', 'Format-List', 'Format-Wide',
        'Out-String', 'ConvertTo-Json', 'ConvertFrom-Json', 'ConvertTo-Csv', 'ConvertFrom-Csv', 'Select-String', 'Test-Path', 'Resolve-Path', 'Split-Path', 'Join-Path',
        'Compare-Object', 'Write-Output', 'Select-Xml', 'Out-Null', 'Test-Connection', 'Test-NetConnection', 'Resolve-DnsName')
    $aliases = @{ 'select' = 'Select-Object'; 'where' = 'Where-Object'; '?' = 'Where-Object'; 'sort' = 'Sort-Object'; 'group' = 'Group-Object'; 'measure' = 'Measure-Object'
        'foreach' = 'ForEach-Object'; '%' = 'ForEach-Object'; 'ft' = 'Format-Table'; 'fl' = 'Format-List'; 'gci' = 'Get-ChildItem'; 'dir' = 'Get-ChildItem'; 'ls' = 'Get-ChildItem'
        'gc' = 'Get-Content'; 'cat' = 'Get-Content'; 'type' = 'Get-Content'; 'gp' = 'Get-ItemProperty'; 'gps' = 'Get-Process'; 'ps' = 'Get-Process'; 'gsv' = 'Get-Service'
        'gwmi' = 'Get-WmiObject'; 'gcim' = 'Get-CimInstance'; 'sls' = 'Select-String'; 'echo' = 'Write-Output'; 'gi' = 'Get-Item'; 'gm' = 'Get-Member'; 'gcm' = 'Get-Command'; 'ghy' = 'Get-History' }
    $denyGet = @('Get-Credential', 'Get-Clipboard', 'Get-Secret', 'Get-PSSession', 'Get-Job')
    # query-only system tools: name -> the first arguments that are allowed ('*' = any, the tool cannot change anything)
    $native = @{
        'wevtutil' = @('qe', 'query-events', 'gl', 'get-log', 'gli', 'get-log-info', 'el', 'enum-logs', 'ep', 'enum-publishers', 'gp', 'get-publisher')
        'sc' = @('query', 'queryex', 'qc', 'qdescription', 'qfailure', 'qtriggerinfo'); 'schtasks' = @('/query'); 'reg' = @('query')
        'fltmc' = @('', 'filters', 'instances', 'volumes'); 'pnputil' = @('/enum-drivers', '/enum-devices', '/enum-interfaces'); 'powercfg' = @('/a', '/l', '/list', '/q', '/query', '/getactivescheme')
        'bcdedit' = @('/enum')
        'tasklist' = @('*'); 'systeminfo' = @('*'); 'driverquery' = @('*'); 'ipconfig' = @('', '/all', '/displaydns'); 'whoami' = @('*'); 'hostname' = @('*'); 'netstat' = @('*')
        'findstr' = @('*'); 'where.exe' = @('*'); 'quser' = @('*'); 'query' = @('*'); 'vssadmin' = @('list'); 'verifier' = @('/query', '/querysettings')
    }
    foreach ($r in $ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.FileRedirectionAst] }, $true)) { return 'REFUSED: writing to a file is not allowed (read-only tool)' }
    foreach ($c in $ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandAst] }, $true)) {
        $n = $c.GetCommandName()
        if (-not $n) { return 'REFUSED: a command name must be a plain word (no & $variable, no script block call)' }
        if ($c.InvocationOperator -eq 'Dot') { return 'REFUSED: dot-sourcing is not allowed' }
        $leaf = ($n -replace '^.*[\\/]', '') -replace '\.exe$', ''
        if ($n -match '[\\/]' -and -not $native.ContainsKey($leaf.ToLower())) { return "REFUSED: starting a program by path is not allowed ($n)" }
        if ($aliases.ContainsKey($n.ToLower())) { $n = $aliases[$n.ToLower()] }
        if ($n -like 'Get-*') { if ($denyGet -contains $n) { return "REFUSED: $n is not allowed" }; continue }
        if ($cmdlets -contains $n) { continue }
        $key = $leaf.ToLower(); if ($n -ieq 'where.exe') { $key = 'where.exe' }
        if ($native.ContainsKey($key)) {
            $allowed = $native[$key]
            if ($allowed -contains '*') { continue }
            $first = ''
            if ($c.CommandElements.Count -gt 1) { $first = "$($c.CommandElements[1].Extent.Text)".Trim('"', "'").ToLower() }
            if ($allowed -contains $first) { continue }
            return "REFUSED: '$leaf $first' is not allowed - only the query forms of $leaf ($(($allowed | Where-Object { $_ }) -join ', '))"
        }
        return "REFUSED: '$n' is not on the read-only list. Allowed: Get-* cmdlets, Select/Where/Sort/Group/Measure/ForEach-Object, Format-*, Select-String, ConvertTo-Json, Test-Path, and the query forms of wevtutil, sc, schtasks, reg, fltmc, pnputil, powercfg, tasklist, systeminfo, driverquery, ipconfig, netstat, whoami."
    }

    # run it: its own runspace, ConstrainedLanguage, time limit
    $iss = [System.Management.Automation.Runspaces.InitialSessionState]::CreateDefault()
    $iss.LanguageMode = [System.Management.Automation.PSLanguageMode]::ConstrainedLanguage
    $rs = [System.Management.Automation.Runspaces.RunspaceFactory]::CreateRunspace($iss)
    $rs.Open()
    $ps = [System.Management.Automation.PowerShell]::Create()
    $ps.Runspace = $rs
    [void]$ps.AddScript($text).AddCommand('Out-String').AddParameter('Width', 220)
    $t0 = Get-Date
    $h = $ps.BeginInvoke()
    $res = ''
    if (-not $h.AsyncWaitHandle.WaitOne($timeoutSec * 1000)) {
        try { $ps.Stop() } catch { }
        $res = "TIMEOUT: the command did not finish in $timeoutSec s and was stopped. Ask for less (a shorter time range, -First N, -MaxEvents N)."
    } else {
        try { $res = (@($ps.EndInvoke($h)) -join '') } catch { $res = "ERROR: $($_.Exception.Message)" }
        $errText = (@($ps.Streams.Error | Select-Object -First 5 | ForEach-Object { "ERROR: $($_.Exception.Message)" }) -join "`n")
        if ($errText) { $res = ($res.TrimEnd() + "`n" + $errText).Trim() }
    }
    try { $ps.Dispose(); $rs.Dispose() } catch { }
    $res = "$res".Trim()
    if (-not $res) { $res = '(no output)' }
    $total = $res.Length
    if ($total -gt $maxChars) { $res = $res.Substring(0, $maxChars) + "`n... (cut: $total characters in all, the first $maxChars are shown - narrow the command to see the rest)" }
    return $res + "`n[took $([int]((Get-Date) - $t0).TotalSeconds) s]"
}
Write-Output $out
exit 0
