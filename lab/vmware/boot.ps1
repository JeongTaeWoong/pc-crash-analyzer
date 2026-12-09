# PC 블랙박스 VMware 자동 시험 - VM 안에서 로그온 때 실행된다(C:\autotest\start.ps1 이 부름).
# 노트북의 vm-out\auto\next.txt 에 적힌 줄을 차례로 실행하고, 새로 생긴 블랙박스 기록을 vm-out\results\<시각>\ 로 복사한다.
# next.txt 는 실행하자마자 next.done-<시각>.txt 로 이름을 바꾼다(다시 켰을 때 또 돌지 않게).
#
# next.txt 에 쓸 수 있는 줄 (# 뒤는 주석):
#   warmup 120     블랙박스가 켜진 뒤 첫 시나리오까지 기다릴 초(기본 120, 사고 전 5분 기록을 채우려면 길게)
#   gap 60         시나리오 사이에 기다릴 초(기본 60)
#   failfast       .NET FailFast 로 종료 (예외 0x80131623, 11/18 수동 시험과 같음)
#   av             잘못된 메모리 접근으로 종료 (예외 0xc0000005)
#   stackoverflow  무한 재귀로 종료 (예외 0xc00000fd)
#   hotkey         Ctrl+Shift+F12 수동 마킹(블랙박스가 증상을 묻는 창을 띄울 수 있음)
#   cpu 60         모든 코어를 60초 동안 바쁘게 하고, 중간에 Ctrl+Shift+F12 ("느려요" 사례)
#   mem 60         메모리의 약 60%를 60초 동안 잡고, 중간에 Ctrl+Shift+F12 ("느려요" 사례)
#   burst          failfast 를 3초 간격으로 3번 (같은 프로그램이 연달아 죽는 사례)
#   install bank   은행 보안 프로그램 묶음(또는 모듈 하나, 예: install astx)을 내려받아 전자서명 확인 후 설치. 목록은 vm-out\auto\installers.json
#   reboot         VM 을 다시 시작하고, 로그온 뒤 남은 줄을 이어서 한다(보안 프로그램 드라이버가 켜지게)
#   bug <id>       실험실(lab/vm)의 실제 버그 재현. 예: bug real-python-setlocale. 목록은 vm-out\auto\bugs.json(make-bugs.py 가 만듦)
#                  프로그램은 공식 주소에서 받아 체크섬(없으면 전자서명)을 확인한 뒤 C:\Tools 에 푼다
#   fault <id>     실험실의 넣은 문제(FaultLab: crash-start, hang, cpu-hog, mem-leak-mid, disk-hog 등)나 idle(문제 없음).
#                  FaultLab 은 평범한 이름(aliases)으로 바꿔 Program Files 에 두고 인자 없이 task.cfg 로 실행한다(실험실과 같은 방식,
#                  다만 exe 이름만 바꾸므로 폴더 안의 FaultLab.dll 이름은 남는다). .NET 8 데스크톱 런타임은 Microsoft 공식 설치본을 받아 설치
#   fixcheck bug <고장 판 id> update <고친 판 id>   진단 -> 조치 -> 다시 확인(11/26). 예: fixcheck bug real-git-maintenance update fixed-git-maintenance
#   fixcheck fault <id> remove                       넣은 문제를 재현하고, 범인 프로그램을 지운 뒤 같은 작업을 다시 해서 문제가 다시 생기는지 본다
#                  결과: <라벨>-fixcheck.json (before/after 의 종료 코드·기록·문제 여부, resolved = 조치 전엔 문제가 있었고 조치 뒤엔 없음)
#   wait 30        그냥 30초 기다림
#   solve bug <id> | solve fault <id>   해결 방안 여러 개를 하나씩 시도해 보고 어느 것이 듣는지 기록(11/26, 우리 앱이 방안을 추천하듯이)
#                  다시 실행 / 호환성 모드 / 같은 판 다시 설치 / 임시 파일 정리 / 고친 판으로 업데이트 / 은행 보안 끄기(은행 VM) / 프로그램 지우기
#                  방안마다 같은 문제 작업을 다시 해서 문제가 다시 생기는지 본다. 되돌릴 수 있는 방안부터, 되돌리기 어려운 것은 맨 뒤.
#                  기록: 결과 폴더 solve-<id>.json + 노트북 vm-out\solutions\solutions.csv(누적, 엑셀로 열림)
#   gold <id>      골드셋 사례(11/29): C(원인 없음 -> 정상)·I(원인 넣음 -> 증상)·F(해결 -> 정상)를 3번씩, 단계마다 수동 기록.
#                  사례: 건호 골드와 같은 PCL-001~009·PCS-032 + 실제 버그 VM-BUG-* + 넣은 문제 VM-FAULT-*. 정의는 vm-out\auto\gold.ps1
#                  결과: 결과 폴더 gold-<id>.json -> 노트북에서 lab\vmware\make-gold.py 로 gold_dataset.jsonl
#   (자동) 예상 밖 문제 감시(11/26): 시나리오마다 그 시간 동안의 Windows 기록을 보고, 시나리오 범인이 아닌 프로그램의 꺼짐·멈춤,
#          서비스 비정상 종료, 블루스크린, 은행 보안 모듈이 언급된 오류, 고친 판인데 꺼진 경우를 '예상 밖 문제'로 남긴다.
#          -> 결과 폴더 conflicts.json + vm-out\conflicts.log(누적). 그리고 바로 뒤에 아래 3줄을 끼워 넣어 해결을 시도한다(한 번 실행에 최대 2건):
#   conflict-repro c1   같은 시나리오를 다시 해서 같은 문제가 또 생기는지(우연인지) 확인
#   conflict-fix c1     또 생겼고 은행 보안 모듈이 관련돼 있으면 그 모듈의 서비스·드라이버를 끄고(사용 안 함) 재부팅
#   conflict-verify c1  같은 시나리오를 다시 해서 문제가 사라졌는지 확인 -> resolved
#   shutdown       끝나면 VM 끄기(맨 끝에 한 번)
$ErrorActionPreference = 'Continue'
$share = '\\vmware-host\Shared Folders\vm-out'
$nextFile = Join-Path $share 'auto\next.txt'
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'

$resumeFile = 'C:\autotest\resume.txt'   # reboot 줄이 남긴 "이어서 할 일" (첫 줄은 결과 폴더 이름)
$resumed = $false
if (Test-Path $resumeFile) {
    $r = @(Get-Content $resumeFile -Encoding UTF8)
    Remove-Item $resumeFile -Force
    $stamp = $r[0]
    $lines = @($r | Select-Object -Skip 1 | Where-Object { $_ })
    $resumed = $true
} else {
    if (-not (Test-Path $nextFile)) { Write-Host '할 일이 없어요(next.txt 없음). 평소처럼 쓰면 됩니다.'; return }
    $lines = @(Get-Content $nextFile -Encoding UTF8 | ForEach-Object { ($_ -replace '#.*$', '').Trim() } | Where-Object { $_ -and $_ -notmatch '^@' })   # '@snapshot' 같은 줄은 노트북 쪽 설정
    Rename-Item -Path $nextFile -NewName "next.done-$stamp.txt" -ErrorAction SilentlyContinue
}
if ($lines.Count -eq 0) { Write-Host '할 일 목록이 비어 있어요.'; return }
$ProgressPreference = 'SilentlyContinue'

$outDir = Join-Path $share "results\$stamp"
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$logFile = Join-Path $outDir 'run.log'
function Log([string]$msg) {
    $line = '{0}  {1}' -f (Get-Date -Format 'HH:mm:ss'), $msg
    Write-Host $line
    Add-Content -Path $logFile -Value $line -Encoding UTF8
}
if ($resumed) { Log "재부팅 뒤 이어서: $($lines -join ' | ')" } else { Log "시작: $($lines -join ' | ')" }
Log "PC: $env:COMPUTERNAME  사용자: $env:USERNAME  관리자: $(([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators'))"

# 11/29: 한 번 시험에 VM 변경분 디스크가 18GB 까지 커져 노트북 C: 가 꽉 참 -> 시험 중에는 Windows 업데이트·전송 최적화를 끈다(스냅샷으로 되돌리면 원래대로)
foreach ($sv in 'wuauserv', 'UsoSvc', 'DoSvc', 'BITS', 'WaaSMedicSvc') {
    try { Stop-Service -Name $sv -Force -ErrorAction Stop } catch { }
    $null = & sc.exe config $sv start= disabled 2>&1
}
# ---- 블랙박스가 켜질 때까지 ----
# 자동 켜기(작업 스케줄러 \PcBlackBox\Autostart-<SID>)가 있으면 최대 3분 기다리고, 없으면 바로 직접 켠다.
# 11/18: 스냅샷 01 에는 자동 켜기가 없고 C:\PC블랙박스 도 없었다 - 블랙박스를 공유 폴더 PcBlackBox 에서 직접 켜 썼다.
$exeCandidates = @(
    "$env:ProgramFiles\PcBlackBox\PcBlackBox.exe",
    'C:\PC블랙박스\PcBlackBox.exe',
    '\\vmware-host\Shared Folders\PcBlackBox\PC블랙박스\PcBlackBox.exe',
    '\\vmware-host\Shared Folders\PcBlackBox\PcBlackBox.exe')
$hasAutostart = @(Get-ScheduledTask -TaskPath '\PcBlackBox\' -ErrorAction SilentlyContinue).Count -gt 0
if ($hasAutostart) {
    Log '블랙박스 자동 켜기 작업이 있어 최대 3분 기다림'
    $deadline = (Get-Date).AddMinutes(3)
    while (-not (Get-Process -Name PcBlackBox -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) { Start-Sleep -Seconds 5 }
} else { Log '블랙박스 자동 켜기 작업이 없음 - 직접 켬' }
if (-not (Get-Process -Name PcBlackBox -ErrorAction SilentlyContinue)) {
    $exe = $exeCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $exe) {
        $exe = Get-ChildItem "$env:USERPROFILE\Desktop", "$env:USERPROFILE\Downloads", "$env:USERPROFILE\OneDrive" -Recurse -Filter PcBlackBox.exe -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName
    }
    if ($exe) { Log "블랙박스 켬: $exe"; Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe -Parent) | Out-Null; Start-Sleep -Seconds 20 }
    else { Log ('PcBlackBox.exe 를 못 찾음. 찾아본 곳: ' + ($exeCandidates -join ', ') + ', 바탕 화면, 다운로드') }
}
$bb = Get-Process -Name PcBlackBox -ErrorAction SilentlyContinue
if (-not $bb) { Log '실패: 블랙박스(PcBlackBox)를 찾지 못했어요. 중단.'; return }
Log "블랙박스 실행 중 (PID $(@($bb)[0].Id))"

$dataDir = Get-ChildItem 'C:\ProgramData\PcBlackBox' -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -like 'S-1-5-*' } | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $dataDir) { Log '실패: C:\ProgramData\PcBlackBox\<SID> 기록 폴더가 없어요(관리자 실행이 아님?). 중단.'; return }
$dumpRoot = Join-Path $dataDir.FullName 'dumps'
Log "기록 폴더: $dumpRoot"
try {
    $st = Get-Content (Join-Path $dataDir.FullName 'participant.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($st.uploadsPaused) { Log '전송 일시중지: 켜짐(좋음)' } else { Log '경고: 전송 일시중지가 꺼져 있어 시험 기록이 서버로 갈 수 있어요.' }
} catch { Log "participant.json 을 읽지 못함: $($_.Exception.Message)" }

# ---- 도구 ----
function Run-Child([string]$name, [string]$code) {
    [void]$script:expected.Add('powershell')
    $f = Join-Path $env:TEMP "pca-$name.ps1"
    Set-Content -Path $f -Value $code -Encoding UTF8
    $p = Start-Process powershell.exe -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$f`"" -PassThru -WindowStyle Minimized
    if (-not $p.WaitForExit(60000)) { Log "  60초가 지나도 안 끝나서 강제 종료"; try { $p.Kill() } catch { } }
    try { Log ('  종료 코드 0x{0:x8}' -f $p.ExitCode) } catch { }
}
function Run-Load([string]$name, [int]$sec, [string]$code) {
    [void]$script:expected.Add('powershell')
    # 부하를 $sec 초 동안 걸고, 부하가 걸린 지 절반쯤 지났을 때 Ctrl+Shift+F12 로 수동 마킹한다
    $f = Join-Path $env:TEMP "pca-$name.ps1"
    Set-Content -Path $f -Value ($code -creplace 'SEC', [string]$sec)   # -creplace: 대소문자 구분(C# 코드의 sec 는 건드리지 않음) -Encoding UTF8
    $p = Start-Process powershell.exe -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$f`"" -PassThru -WindowStyle Minimized
    $half = [int]($sec / 2)
    Start-Sleep -Seconds ([math]::Max(10, $half))
    Send-Hotkey
    Log "  부하 $sec 초 중 $half 초쯤에 Ctrl+Shift+F12 보냄"
    if (-not $p.WaitForExit(($sec + 120) * 1000)) { Log '  부하가 안 끝나서 강제 종료'; try { $p.Kill() } catch { } }
    try { Log ('  종료 코드 0x{0:x8}' -f $p.ExitCode) } catch { }
}
function Send-Hotkey {
    if (-not ('PcaKeys' -as [type])) {
        Add-Type -TypeDefinition 'using System.Runtime.InteropServices; public static class PcaKeys { [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, System.UIntPtr extra); }'
    }
    $keys = 0x11, 0x10, 0x7B   # Ctrl, Shift, F12
    for ($i = 0; $i -lt $keys.Count; $i++) { [PcaKeys]::keybd_event([byte]$keys[$i], 0, 0, [UIntPtr]::Zero) }
    for ($i = $keys.Count - 1; $i -ge 0; $i--) { [PcaKeys]::keybd_event([byte]$keys[$i], 0, 2, [UIntPtr]::Zero) }
}
function Collect-Dumps([datetime]$since, [string]$label, [int]$settle = 0, [int]$maxWait = 150) {
    # 블랙박스는 사고 뒤 30초까지 기록하므로 덤프는 30초 남짓 뒤에 생긴다. 최대 150초 기다린다.
    # $settle: 덤프가 여러 개 생길 수 있는 시나리오(burst)는 이만큼 먼저 기다린 뒤 한꺼번에 모은다
    if ($settle -gt 0) { Start-Sleep -Seconds $settle }
    $script:lastDumps = @()
    $deadline = (Get-Date).AddSeconds($maxWait)
    $found = @()
    while ((Get-Date) -lt $deadline) {
        $found = @(Get-ChildItem $dumpRoot -Directory -ErrorAction SilentlyContinue | Where-Object { $_.CreationTime -ge $since.AddSeconds(-5) -and (Test-Path (Join-Path $_.FullName 'meta.json')) })
        if ($found.Count -gt 0) { break }
        Start-Sleep -Seconds 5
    }
    if ($found.Count -eq 0) { Log "  결과: 기록 없음 ($maxWait 초 안에 새 덤프가 안 생김)"; return 0 }
    Start-Sleep -Seconds 5   # 마지막 파일 쓰기 여유
    for ($i = 0; $i -lt $found.Count; $i++) {
        $d = $found[$i]
        Copy-Item -Path $d.FullName -Destination (Join-Path $outDir "$label--$($d.Name)") -Recurse -Force
        Log "  결과: 기록 생김 -> $($d.Name)"
        $script:lastDumps += $d.Name
    }
    return $found.Count
}

function Get-SysState {
    $apps = @()
    foreach ($k in 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*') {
        $apps += @(Get-ItemProperty $k -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName } | ForEach-Object { $_.DisplayName })
    }
    return @{
        services = @(Get-Service | ForEach-Object { $_.Name })
        drivers  = @(Get-CimInstance Win32_SystemDriver | ForEach-Object { $_.Name })
        apps     = $apps
    }
}
function Install-One([string]$id, $m) {
    $dl = 'C:\autotest\dl'
    New-Item -ItemType Directory -Force -Path $dl | Out-Null
    $file = Join-Path $dl "$id.exe"
    Log "  [$id] $($m.name) 내려받기: $($m.url)"
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        Invoke-WebRequest -Uri $m.url -OutFile $file -UseBasicParsing -UserAgent 'Mozilla/5.0 (Windows NT 10.0; Win64; x64)' -TimeoutSec 300
    } catch { Log "  [$id] 내려받기 실패: $($_.Exception.Message)"; return }
    $size = (Get-Item $file).Length
    $sig = Get-AuthenticodeSignature $file
    $subj = if ($sig.SignerCertificate) { $sig.SignerCertificate.Subject } else { '(서명 없음)' }
    Log ("  [$id] {0:N0} 바이트, 서명 {1}: {2}" -f $size, $sig.Status, $subj)
    # 은행 보안 프로그램을 흉내 낸 악성코드가 실제로 돈다 -> 유효한 서명 + 알려진 제조사일 때만 실행
    if ($sig.Status -ne 'Valid' -or $subj -notmatch $m.signer) { Log "  [$id] 서명이 기대($($m.signer))와 달라 설치하지 않음"; return }
    $t = Get-Date
    if ($m.args) { $p = Start-Process -FilePath $file -ArgumentList $m.args -PassThru } else { $p = Start-Process -FilePath $file -PassThru }
    $ac = Join-Path $share 'auto\auto-click.ps1'
    if (Test-Path $ac) {
        Start-Process powershell.exe -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$ac`"", '-ProcessId', $p.Id, '-TimeoutSec', '300', '-LogFile', "`"$(Join-Path $outDir "autoclick-$id.log")`"", '-ShotDir', "`"$outDir`"" -WindowStyle Minimized | Out-Null
    }
    if (-not $p.WaitForExit(330000)) { Log "  [$id] 5분이 지나도 설치가 안 끝나서 강제 종료"; try { $p.Kill() } catch { } }
    try { Log ("  [$id] 설치 프로그램 종료 코드 {0}, {1:N0}초" -f $p.ExitCode, ((Get-Date) - $t).TotalSeconds) } catch { }
}
function Install-Set([string]$name) {
    $cfg = Get-Content (Join-Path $share 'auto\installers.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    # @(...) 로 감싼다: if 식의 결과가 원소 하나면 문자열로 풀려서 $ids[0] 이 첫 글자가 된다(11/25 'install nprotect' 가 [n] 으로 실패)
    $ids = @(if ($cfg.bundles.$name) { $cfg.bundles.$name } elseif ($cfg.modules.$name) { $name })
    if ($ids.Count -eq 0) { Log "  installers.json 에 '$name' 이 없음"; return }
    $before = Get-SysState
    for ($j = 0; $j -lt $ids.Count; $j++) { Install-One $ids[$j] $cfg.modules.($ids[$j]) }
    $after = Get-SysState
    $diff = [ordered]@{}
    foreach ($k in 'services', 'drivers', 'apps') {
        $added = @($after[$k] | Where-Object { $before[$k] -notcontains $_ } | Sort-Object -Unique)
        $diff[$k] = $added
        Log ("  새로 생긴 {0}: {1}" -f $k, $(if ($added.Count) { $added -join ', ' } else { '(없음)' }))
    }
    $diff | ConvertTo-Json | Set-Content -Path (Join-Path $outDir "install-$name.json") -Encoding UTF8
}

function Install-Package([string]$id, $pk) {
    # 같은 dest 에 이미 이 패키지가 있으면 건너뛴다(고친 판과 버그 판은 같은 폴더를 쓴다 - 다르면 지우고 새로 푼다)
    $dest = 'C:\' + ($pk.dest -replace '/', '\')
    $markDir = 'C:\autotest\pkg'; New-Item -ItemType Directory -Force -Path $markDir | Out-Null
    $mark = Join-Path $markDir (($pk.dest -replace '[\\/]', '_') + '.txt')
    if ((Test-Path $mark) -and ((Get-Content $mark -Raw).Trim() -eq $id) -and (Test-Path $dest)) { Log "  [$id] 이미 있음"; return $true }
    $dl = 'C:\autotest\dl'; New-Item -ItemType Directory -Force -Path $dl | Out-Null
    $zip = Join-Path $dl "$id.zip"
    Log "  [$id] $($pk.product) $($pk.version) 내려받기: $($pk.url)"
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        Invoke-WebRequest -Uri $pk.url -OutFile $zip -UseBasicParsing -UserAgent 'Mozilla/5.0 (Windows NT 10.0; Win64; x64)' -TimeoutSec 600
    } catch { Log "  [$id] 내려받기 실패: $($_.Exception.Message)"; return $false }
    if ($pk.sha256) {
        $h = (Get-FileHash $zip -Algorithm SHA256).Hash
        if ($h -ne $pk.sha256) { Log "  [$id] SHA-256 이 다름($h) - 쓰지 않음"; return $false }
        Log "  [$id] SHA-256 일치"
    }
    $tmp = Join-Path $dl "$id-x"
    if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force }
    Expand-Archive -Path $zip -DestinationPath $tmp -Force
    $items = @(Get-ChildItem $tmp -Force)
    $root = if ($items.Count -eq 1 -and $items[0].PSIsContainer) { $items[0].FullName } else { $tmp }   # 압축 안에 폴더 하나만 있으면 그 안이 뿌리
    if ($pk.verify -eq 'https-official') {
        # 체크섬·서명이 공개되지 않은 공식 배포본(SQLite 등): 공식 https 주소에서 받은 것만 쓰고, 받은 파일의 SHA-256 을 남긴다
        Log "  [$id] 공개된 SHA-256·서명이 없음 - 공식 https 주소에서 받음, SHA-256 $((Get-FileHash $zip -Algorithm SHA256).Hash)"
    }
    if ($pk.signer) {
        $sig = Get-AuthenticodeSignature (Join-Path $root $pk.signer.file)
        $subj = if ($sig.SignerCertificate) { $sig.SignerCertificate.Subject } else { '(서명 없음)' }
        if ($sig.Status -ne 'Valid' -or $subj -notmatch [regex]::Escape($pk.signer.subject)) { Log "  [$id] 서명 확인 실패: $($sig.Status) $subj"; return $false }
        Log "  [$id] 서명 확인: $subj"
    }
    if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $dest | Out-Null
    Copy-Item -Path (Join-Path $root '*') -Destination $dest -Recurse -Force
    $utf8 = New-Object Text.UTF8Encoding($false)
    foreach ($f in @($pk.files)) {
        $to = 'C:\' + ($f.dest -replace '/', '\')
        New-Item -ItemType Directory -Force -Path (Split-Path $to) | Out-Null
        [IO.File]::WriteAllLines($to, [string[]]@($f.lines), $utf8)
    }
    Set-Content -Path $mark -Value $id
    Log "  [$id] 준비됨: $dest"
    return $true
}
function Quote-Arg([string]$a) {
    if ($a -notmatch '[\s"]') { return $a }
    return '"' + ($a -replace '(\\*)"', '$1$1\"' -replace '(\\+)$', '$1$1') + '"'
}
function Run-Bug([string]$id, [string]$label) {
    $cfg = Get-Content (Join-Path $share 'auto\bugs.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $b = $cfg.bugs.$id
    if (-not $b) { Log "  bugs.json 에 '$id' 가 없음"; return -1 }
    # 변수 이름을 $pid 로 하면 안 된다(PowerShell 의 읽기 전용 자동 변수)
    foreach ($pkid in @($b.packages)) { if (-not (Install-Package $pkid $cfg.packages.$pkid)) { Log '  준비 실패 - 건너뜀'; return -1 } }
    $cwd = if ($b.cwd) { $b.cwd } else { Split-Path $b.exe }
    New-Item -ItemType Directory -Force -Path $cwd | Out-Null
    $argLine = (@($b.args) | ForEach-Object { Quote-Arg $_ }) -join ' '
    [void]$script:expected.Add([IO.Path]::GetFileNameWithoutExtension($b.exe).ToLower())
    if ($b.culprit) { [void]$script:expected.Add([IO.Path]::GetFileNameWithoutExtension([string]$b.culprit).ToLower()) }   # cmd.exe 로 띄우는 git·sqlite 도 범인으로(11/29 c1 오탐)
    Log "  실행: $($b.exe) $argLine"
    $t0 = Get-Date
    $p = if ($argLine) { Start-Process -FilePath $b.exe -ArgumentList $argLine -WorkingDirectory $cwd -PassThru } else { Start-Process -FilePath $b.exe -WorkingDirectory $cwd -PassThru }
    $marked = $false
    if ($b.mark_after_sec) {
        # 프로그램이 도는 중에 사용자가 '느려요'를 누르는 사례(예: 방송 프로그램 녹화 중)
        if (-not $p.WaitForExit([int]$b.mark_after_sec * 1000)) { Send-Hotkey; $marked = $true; Log "  실행 $($b.mark_after_sec) 초에 수동 기록: Ctrl+Shift+F12 보냄" }
    }
    if ($b.run_sec) {
        # 정해진 시간만 쓰고 닫는 프로그램(창이 있는 앱): 시간이 지나면 끈다
        $left = [math]::Max(1, [int]$b.run_sec - [int]$b.mark_after_sec)
        if (-not $p.WaitForExit($left * 1000)) { Log "  $($b.run_sec) 초 동안 써서 끔(강제 종료)"; try { $p.Kill() } catch { } }
    } elseif (-not $p.WaitForExit([int]$b.timeout_sec * 1000)) { Log "  $($b.timeout_sec) 초가 지나도 안 끝나서 강제 종료"; try { $p.Kill() } catch { } }
    $code = -1; try { $code = $p.ExitCode } catch { }
    if ($b.expect_ok -and $code -lt -1) { $script:deviation = [pscustomobject]@{ kind = 'unexpected-result'; app = (Split-Path $b.exe -Leaf); module = ''; detail = ('고친 판인데 예외로 꺼짐: {0} 0x{1:x8}' -f $id, $code); bank = (Find-Bank ''); sig = ('result:{0}:{1}' -f $id, $code) } }
    Log ('  종료 코드 0x{0:x8} ({1:N0}초) · 기대: {2}' -f $code, ((Get-Date) - $t0).TotalSeconds, $(if ($b.expect_ok) { '정상 종료(고친 판)' } else { "꺼짐, 범인 $($b.culprit)" }))
    if ($b.expect_dump_kind -eq 'manual' -and -not $marked) {
        # Windows 가 크래시 기록을 남기지 않는 종류(또는 고친 판) - 실험실처럼 사용자가 단추를 누른 것으로 한다
        Start-Sleep -Seconds 5; Send-Hotkey; Log '  수동 기록: Ctrl+Shift+F12 보냄'
    }
    return $code
}

function Ensure-DotNet8 {
    if (Test-Path 'C:\Program Files\dotnet\shared\Microsoft.WindowsDesktop.App\8.*') { return $true }
    $f = 'C:\autotest\dl\windowsdesktop-runtime-8-x64.exe'
    New-Item -ItemType Directory -Force -Path (Split-Path $f) | Out-Null
    Log '  .NET 8 데스크톱 런타임 내려받기(Microsoft 공식)'
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        Invoke-WebRequest -Uri 'https://aka.ms/dotnet/8.0/windowsdesktop-runtime-win-x64.exe' -OutFile $f -UseBasicParsing -TimeoutSec 600
    } catch { Log "  런타임 내려받기 실패: $($_.Exception.Message)"; return $false }
    $sig = Get-AuthenticodeSignature $f
    $subj = if ($sig.SignerCertificate) { $sig.SignerCertificate.Subject } else { '(서명 없음)' }
    if ($sig.Status -ne 'Valid' -or $subj -notmatch 'O=Microsoft Corporation') { Log "  런타임 서명이 Microsoft 가 아님: $($sig.Status) $subj"; return $false }
    $p = Start-Process -FilePath $f -ArgumentList '/install /quiet /norestart' -PassThru
    if (-not $p.WaitForExit(600000)) { try { $p.Kill() } catch { } }
    $ok = Test-Path 'C:\Program Files\dotnet\shared\Microsoft.WindowsDesktop.App\8.*'
    Log "  .NET 8 런타임 설치: $(if ($ok) { '됨' } else { "실패(종료 코드 $($p.ExitCode))" })"
    return $ok
}
function Run-Fault([string]$id) {
    $cfg = Get-Content (Join-Path $share 'auto\bugs.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $f = $cfg.faults.$id
    if (-not $f) { Log "  bugs.json 의 faults 에 '$id' 가 없음"; return }
    if ($f.kind -eq 'idle') {
        Log "  문제 없음 사례: $($f.idle_sec) 초 동안 아무것도 하지 않고 지켜본 뒤 수동 기록"
        Start-Sleep -Seconds ([int]$f.idle_sec); Send-Hotkey; Log '  수동 기록: Ctrl+Shift+F12 보냄'; return
    }
    if (-not (Ensure-DotNet8)) { Log '  .NET 8 런타임이 없어 건너뜀'; return }
    # 돌려주는 값: 범인 폴더·exe·종료 코드 (fixcheck 가 '프로그램 지우기' 조치에 씀)
    $a = @($cfg.aliases) | Get-Random
    if ($script:pinAlias) { $pin = @($cfg.aliases) | Where-Object { $_.exe -eq $script:pinAlias } | Select-Object -First 1; if ($pin) { $a = $pin } }   # solve: 방안마다 같은 이름·경로로
    $dir = Join-Path $env:ProgramFiles ($a.dir -replace '/', '\')
    if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    Copy-Item -Path (Join-Path $share 'auto\faultlab\*') -Destination $dir -Force
    $exe = Join-Path $dir "$($a.exe).exe"
    [void]$script:expected.Add(([string]$a.exe).ToLower())
    Rename-Item -Path (Join-Path $dir 'FaultLab.exe') -NewName "$($a.exe).exe"
    $fargs = @($f.mode)
    if ($f.mem_percent) {
        $memMb = [int]((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory / 1MB)
        $fargs += [int]($memMb * [int]$f.mem_percent / 100); $fargs += @($f.args_after_mb)
    } else { $fargs += @($f.args) }
    Set-Content -Path (Join-Path $dir 'task.cfg') -Value @("run=$($fargs -join ' ')", "title=$($a.title)") -Encoding ASCII
    $flog = "C:\autotest\fault-$id.log"
    Log "  $($a.exe).exe ($($a.dir)) <- $($fargs -join ' ') · 정답: $($f.truth.cause_category), 범인 $($a.exe).exe"
    $p = Start-Process -FilePath $exe -WorkingDirectory $dir -RedirectStandardOutput $flog -PassThru
    $null = $p.Handle
    $timeout = [math]::Max([int]$f.timeout_sec, [int]$script:faultTimeoutMin)   # 12/02: 골드에서는 .NET 설치 직후 첫 실행이 2분 넘게 걸려 늘림
    $seen = $false
    if ($f.mark -and $f.mark.wait_for) {
        $until = (Get-Date).AddSeconds($timeout)
        while ((Get-Date) -lt $until -and -not $p.HasExited) {
            if ((Test-Path $flog) -and (Select-String -Path $flog -SimpleMatch "$($f.mark.wait_for)=" -Quiet)) { $seen = $true; break }
            Start-Sleep -Seconds 2
        }
        if ($seen) { Start-Sleep -Seconds ([int]$f.mark.after_sec); Send-Hotkey; Log "  부하가 걸린 뒤 $($f.mark.after_sec) 초에 수동 기록('$($f.mark.text)')" }
        else { Log "  $($f.mark.wait_for) 표식을 못 봄 - 수동 기록 안 함" }
    }
    if (-not $p.WaitForExit($timeout * 1000)) { Log "  $timeout 초가 지나도 안 끝나서 강제 종료"; try { $p.Kill() } catch { } }
    $code = -1; try { $code = $p.ExitCode; Log ('  종료 코드 0x{0:x8}' -f $code) } catch { }
    try { Copy-Item $flog (Join-Path $outDir "fault-$id.log") -Force } catch { }
    return [pscustomobject]@{ dir = $dir; exe = $exe; code = $code; mode = $f.mode; truth = $f.truth; seen = $seen; alias = $a.exe }
}

function Test-Problem($names, [int]$code, [bool]$manualIsProblem) {
    # 문제가 있었나: 꺼짐·멈춤 기록이 있거나, 종료 코드가 예외 코드(음수, 0xC.../0xE...)이거나,
    # 느려짐처럼 수동 기록 자체가 문제 신고인 경우 수동 기록이 있을 때
    $kinds = @($names | ForEach-Object { if ($_ -match '-(crash|hang)-\d+$') { $Matches[1] } elseif ($_ -match '-manual') { 'manual' } })
    if ($kinds -contains 'crash' -or $kinds -contains 'hang') { return $true }
    if ($code -lt -1) { return $true }
    if ($manualIsProblem -and $kinds -contains 'manual') { return $true }
    return $false
}
function Run-FixCheck([string[]]$p, [string]$label) {
    # 진단 -> 조치 -> 다시 확인. 한 VM(같은 PC)에서 이어서 하고, 조치 전·후 기록을 나눠 모은다.
    $kind = $p[1]; $id = $p[2]; $how = $p[3]; $fixArg = if ($p.Count -gt 4) { $p[4] } else { '' }
    $res = [ordered]@{ problem = "$kind $id"; fix = ("$how $fixArg").Trim(); before = $null; after = $null; resolved = $false }
    $n = 0
    # 1) 문제 재현
    Log "  [1/3] 문제 재현: $kind $id"
    $t1 = Get-Date; $info = $null; $code = -1
    if ($kind -eq 'bug') { $code = Run-Bug $id "$label-1" }
    else { $info = Run-Fault $id; if ($info) { $code = $info.code } }
    $n += Collect-Dumps $t1 "$label-1before"
    $slow = ($kind -eq 'fault' -and $info -and @('cpu', 'leak', 'disk') -contains $info.mode)
    $res.before = [ordered]@{ exit_code = ('0x{0:x8}' -f $code); dumps = @($script:lastDumps); problem_seen = (Test-Problem $script:lastDumps $code $slow) }
    Log "  조치 전 문제: $(if ($res.before.problem_seen) { '있음' } else { '없음(재현 안 됨)' })"
    # 조치 전 기록 창(사고 전 5분)과 겹치지 않게 기다림
    Log "  조치 전 기록과 겹치지 않게 $gap 초 기다림"; Start-Sleep -Seconds $gap
    # 2) 조치 + 3) 같은 작업 다시
    $t2 = Get-Date; $code2 = 0; $after = @()
    if ($how -eq 'update') {
        Log "  [2/3] 조치: 고친 판으로 업데이트 ($fixArg)"
        Log "  [3/3] 다시 확인: 같은 작업을 고친 판으로 실행"
        $code2 = Run-Bug $fixArg "$label-2"
    } elseif ($how -eq 'remove' -and $info) {
        Log "  [2/3] 조치: 범인 프로그램 지우기 -> $($info.dir)"
        Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $info.exe } | ForEach-Object { try { $_.Kill() } catch { } }
        Start-Sleep -Seconds 2
        Remove-Item $info.dir -Recurse -Force -ErrorAction SilentlyContinue
        Log "  지움: $(if (Test-Path $info.dir) { '실패(폴더 남음)' } else { '됨' })"
        Log "  [3/3] 다시 확인: 같은 작업(범인 실행)을 다시 시도하고 60 초 지켜본 뒤 수동 기록"
        if (Test-Path $info.exe) { $q = Start-Process -FilePath $info.exe -WorkingDirectory $info.dir -PassThru; if (-not $q.WaitForExit(120000)) { try { $q.Kill() } catch { } }; $code2 = $q.ExitCode; Log ('  종료 코드 0x{0:x8}' -f $code2) }
        else { Log '  실행할 파일이 없음 -> 같은 문제가 생길 수 없음' }
        Start-Sleep -Seconds 60; Send-Hotkey; Log '  수동 기록(조치 뒤 상태): Ctrl+Shift+F12 보냄'
    } else { Log "  조치 방법을 모름: $how (bug 는 update, fault 는 remove)"; return $n }
    $n += Collect-Dumps $t2 "$label-2after"
    # 조치 뒤 수동 기록은 '상태 확인용'이라 문제로 세지 않는다
    $res.after = [ordered]@{ exit_code = ('0x{0:x8}' -f $code2); dumps = @($script:lastDumps); problem_seen = (Test-Problem $script:lastDumps $code2 $false) }
    $res.resolved = ($res.before.problem_seen -and -not $res.after.problem_seen)
    Log "  조치 뒤 문제: $(if ($res.after.problem_seen) { '다시 생김' } else { '없음' }) -> 해결: $(if ($res.resolved) { '됨' } else { '안 됨/판단 불가' })"
    $res | ConvertTo-Json -Depth 4 | Set-Content -Path (Join-Path $outDir "$label-fixcheck.json") -Encoding UTF8
    return $n
}

# ---- 예상 밖 문제(충돌) 감시와 해결 시도 (11/26) ----
# 은행 보안 모듈별 서비스·드라이버(11/23·11/26 설치 전후 비교 install-*.json 에서 확인). HSBDrv64 는 ASTx 계열 11개 중 하나로 봄(확인 필요)
$bankMap = [ordered]@{
    astx     = @('SafeTransactionSVC', 'AhnRghNt', 'AMonCDW8', 'AntiStealth_SafeTransaction', 'AntiStealth_SafeTransactionF', 'ATamptNt_SafeTransaction', 'MeDCoreD_SafeTransaction', 'MeDVpDrv_SafeTransaction', 'TNFwNt_SafeTransaction', 'TNNipsNt_SafeTransaction', 'TSFltDrv_SafeTransaction', 'HSBDrv64')
    nxkey    = @('Cdm2DrNt', 'JRSKD24', 'Mkd2Bthf', 'Mkd2Nadr', 'Mkd3kfNt')
    anysign  = @('AnySign4PC Launcher')
    nprotect = @('nossvc', 'TKFsAvM', 'TKFsFtM', 'TKPcFt', 'TKRgAc', 'TKRgFt')
    ipinside = @()
    veraport = @()
}
$bankWords = [ordered]@{ astx = 'AhnLab|SafeTransaction|ASTx'; nxkey = 'TouchEn|nxKey|RaonSecure'; anysign = 'AnySign'; nprotect = 'nProtect|INCA Internet|nossvc'; ipinside = 'IPinside|Interezen|I3GProc'; veraport = 'Veraport|Wizvera' }
$bankVm = [bool](Get-Service -Name 'SafeTransactionSVC', 'nossvc', 'AnySign4PC Launcher' -ErrorAction SilentlyContinue)
$script:expected = New-Object System.Collections.ArrayList
$script:deviation = $null
$script:seenSigs = New-Object System.Collections.ArrayList
$script:conflictCount = 0
$conflictFile = Join-Path $outDir 'conflicts.json'
$conflictLog = Join-Path $share 'conflicts.log'

function Find-Bank([string]$text) {
    if (-not $text) { return $null }
    foreach ($m in $bankMap.Keys) {
        foreach ($c in $bankMap[$m]) { if ($text -match ('(?<![A-Za-z0-9])' + [regex]::Escape($c) + '(?![A-Za-z0-9])')) { return [pscustomobject]@{ module = $m; component = $c } } }
    }
    foreach ($m in $bankWords.Keys) { if ($text -match $bankWords[$m]) { return [pscustomobject]@{ module = $m; component = '' } } }
    return $null
}
function First-Line([string]$t) { if (-not $t) { return '' }; return (($t -split "`r?`n")[0]).Trim() }
function Get-Unexpected([datetime]$since) {
    # 시나리오 범인(기대한 프로세스)이 아닌 문제, 또는 은행 보안 모듈이 언급된 문제만 고른다
    $exp = @($script:expected) + @('powershell')
    $out = @()
    $q = @{ LogName = 'Application'; Id = 1000, 1002; StartTime = $since }
    foreach ($e in @(Get-WinEvent -FilterHashtable $q -ErrorAction SilentlyContinue)) {
        $app = [string]$e.Properties[0].Value
        $mod = if ($e.Id -eq 1000 -and $e.Properties.Count -gt 3) { [string]$e.Properties[3].Value } else { '' }
        $appN = [IO.Path]::GetFileNameWithoutExtension($app).ToLower()
        $bk = Find-Bank "$app $mod $($e.Message)"
        if ($exp -contains $appN -and -not $bk) { continue }
        $out += [pscustomobject]@{ kind = $(if ($e.Id -eq 1000) { 'app-crash' } else { 'app-hang' }); app = $app; module = $mod; detail = "Application $($e.Id): $(First-Line $e.Message)"; bank = $bk; sig = ('{0}:{1}:{2}' -f $e.Id, $appN, $mod.ToLower()) }
    }
    $q = @{ LogName = 'Application'; Id = 1001; StartTime = $since }
    foreach ($e in @(Get-WinEvent -FilterHashtable $q -ErrorAction SilentlyContinue)) {
        $bk = Find-Bank $e.Message
        if (-not $bk) { continue }   # 오류 보고(1001)는 잡음이 많아 은행 모듈이 보일 때만
        $out += [pscustomobject]@{ kind = 'wer-report'; app = ''; module = ''; detail = "WER 1001: $(First-Line $e.Message)"; bank = $bk; sig = ('1001:{0}:{1}' -f $bk.module, $bk.component) }
    }
    $q = @{ LogName = 'System'; Id = 7031, 7034, 7000, 7009, 7023, 7026, 41, 6008; StartTime = $since }
    foreach ($e in @(Get-WinEvent -FilterHashtable $q -ErrorAction SilentlyContinue)) {
        $name = if ($e.Properties.Count -gt 0) { [string]$e.Properties[0].Value } else { '' }
        $bk = Find-Bank "$name $($e.Message)"
        if (@(7000, 7009, 7023, 7026) -contains $e.Id -and -not $bk) { continue }   # 시작 실패 계열은 은행 모듈일 때만
        $kind = if (@(41, 6008) -contains $e.Id) { 'system-crash' } else { 'service-failure' }
        $out += [pscustomobject]@{ kind = $kind; app = $name; module = ''; detail = "System $($e.Id): $(First-Line $e.Message)"; bank = $bk; sig = ('{0}:{1}' -f $e.Id, $name.ToLower()) }
    }
    $q = @{ LogName = 'System'; ProviderName = 'Microsoft-Windows-WER-SystemErrorReporting'; StartTime = $since }
    foreach ($e in @(Get-WinEvent -FilterHashtable $q -ErrorAction SilentlyContinue)) {
        $out += [pscustomobject]@{ kind = 'bluescreen'; app = ''; module = ''; detail = "BugCheck: $(First-Line $e.Message)"; bank = (Find-Bank $e.Message); sig = 'bugcheck' }
    }
    if ($script:deviation) { $out += $script:deviation }
    return $out
}
function Load-Conflicts {
    if (-not (Test-Path $conflictFile)) { return @() }
    $v = Get-Content $conflictFile -Raw -Encoding UTF8 | ConvertFrom-Json
    return @($v)
}
function Save-Conflicts($list) { ConvertTo-Json -InputObject @($list) -Depth 5 | Set-Content -Path $conflictFile -Encoding UTF8 }
function Conflict-Log([string]$msg) {
    try { Add-Content -Path $conflictLog -Value ('{0}  {1}  {2}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm'), $stamp, $msg) -Encoding UTF8 } catch { }
}
function Insert-Lines([int]$at, [string[]]$new) {
    # $at 줄 바로 뒤에 끼워 넣는다(실행 중인 for 문이 그대로 이어서 읽음)
    $head = @($script:lines[0..$at])
    $tail = if ($at + 1 -lt $script:lines.Count) { @($script:lines[($at + 1)..($script:lines.Count - 1)]) } else { @() }
    $script:lines = @($head + $new + $tail)
}
function Check-Unexpected([datetime]$since, [string]$label, [string]$line, [int]$idx) {
    $found = @(Get-Unexpected $since)
    if ($found.Count -eq 0) { return }
    $list = [System.Collections.ArrayList]@(Load-Conflicts)
    $cmd0 = ($line -split '\s+')[0].ToLower()
    $repeatable = @('failfast', 'av', 'stackoverflow', 'cpu', 'mem', 'burst', 'bug', 'fault', 'fixcheck') -contains $cmd0
    foreach ($f in $found) {
        if ($script:seenSigs -contains $f.sig) { continue }
        [void]$script:seenSigs.Add($f.sig)
        $id = 'c{0}' -f ($list.Count + 1)
        $rec = [pscustomobject][ordered]@{
            id = $id; time = (Get-Date).ToString('o'); run = $stamp; label = $label; scenario = $line; bank_vm = $bankVm
            kind = $f.kind; app = $f.app; module = $f.module; detail = $f.detail
            bank_module = $(if ($f.bank) { $f.bank.module } else { '' }); bank_component = $(if ($f.bank) { $f.bank.component } else { '' })
            sig = $f.sig; reproduced = $null; fix = ''; fix_applied = $false; disabled = @(); after_fix = $null; resolved = $null
        }
        [void]$list.Add($rec)
        $bankTxt = if ($rec.bank_module) { " · 은행 보안 관련: $($rec.bank_module) $($rec.bank_component)" } else { '' }
        Log "  ★ 예상 밖 문제 [$id] $($f.kind) $($f.app) $($f.module)$bankTxt"
        Log "    $($f.detail)"
        Conflict-Log "[$id] 발견 · 은행6종 VM:$(if ($bankVm) { '예' } else { '아니오' }) · 시나리오 '$line' · $($f.kind) $($f.app) $($f.module)$bankTxt · $($f.detail)"
        if ($repeatable -and $script:conflictCount -lt 2) {
            Insert-Lines $idx @("conflict-repro $id", "conflict-fix $id", "conflict-verify $id")
            $script:conflictCount++
            Log "    -> 다시 재현해 보고, 은행 보안 모듈이 관련되면 끄고 다시 확인합니다"
        }
    }
    Save-Conflicts $list
}
function Handle-Conflict([string]$cmd, [string]$id, [int]$idx) {
    $list = [System.Collections.ArrayList]@(Load-Conflicts)
    $c = $list | Where-Object { $_.id -eq $id } | Select-Object -First 1
    if (-not $c) { Log "[$cmd $id] 기록을 못 찾음 - 건너뜀"; return }
    if ($cmd -eq 'conflict-fix') {
        if (-not $c.reproduced) { Log "[$id] 다시 해 보니 안 생김(우연) -> 조치 안 함"; $c.fix = '안 함(재현 안 됨)'; Save-Conflicts $list; Conflict-Log "[$id] 재현 안 됨 -> 조치 안 함"; return }
        $comps = if ($c.bank_module) { @($bankMap[$c.bank_module]) } else { @() }
        if (-not $c.bank_module) { Log "[$id] 은행 보안 모듈과 관련이 안 보임 -> 자동 조치 없음(기록만)"; $c.fix = '없음(은행 모듈 관련 아님)'; Save-Conflicts $list; Conflict-Log "[$id] 재현됨 · 은행 모듈 관련 아님 -> 기록만"; return }
        if ($comps.Count -eq 0) { Log "[$id] $($c.bank_module) 은 끌 서비스·드라이버 정보가 없음 -> 기록만"; $c.fix = "없음($($c.bank_module) 서비스·드라이버 모름)"; Save-Conflicts $list; Conflict-Log "[$id] 재현됨 · $($c.bank_module) 끌 대상 모름 -> 기록만"; return }
        Log "[$id] 조치: $($c.bank_module) 의 서비스·드라이버 끄기 -> $($comps -join ', ')"
        $done = @()
        foreach ($x in $comps) {
            $null = & sc.exe stop "$x" 2>&1
            $r = & sc.exe config "$x" start= disabled 2>&1 | Out-String
            if ($LASTEXITCODE -eq 0) { $done += $x } else { Log "  $x 끄기 실패: $(($r -split "`r?`n" | Where-Object { $_ })[-1])" }
        }
        $c.fix = "$($c.bank_module) 서비스·드라이버 사용 안 함 + 재부팅"; $c.fix_applied = ($done.Count -gt 0); $c.disabled = @($done)
        Save-Conflicts $list
        Conflict-Log "[$id] 조치: $($c.bank_module) 끄기($($done -join ', ')) 후 재부팅"
        if ($c.fix_applied) { Insert-Lines $idx @('reboot') }   # 드라이버는 재부팅해야 완전히 빠진다
        return
    }
    if ($cmd -eq 'conflict-verify' -and -not $c.fix_applied) { return }
    $what = if ($cmd -eq 'conflict-repro') { '다시 재현해 보기' } else { '조치 뒤 다시 확인' }
    Log "[$id] $what : $($c.scenario) ($gap 초 뒤)"
    Start-Sleep -Seconds $gap
    $t = Get-Date
    $script:expected = New-Object System.Collections.ArrayList
    $p2 = $c.scenario -split '\s+'
    $null = Run-Scenario $p2 ("{0}-{1}-{2}" -f $c.label, $id, $(if ($cmd -eq 'conflict-repro') { 'repro' } else { 'afterfix' })) $t
    $hit = @(Get-Unexpected $t | Where-Object { $_.sig -eq $c.sig }).Count -gt 0
    if ($cmd -eq 'conflict-repro') {
        $c.reproduced = $hit
        Log "[$id] 같은 문제: $(if ($hit) { '또 생김(재현됨)' } else { '안 생김' })"
        Conflict-Log "[$id] 다시 해 봄 -> $(if ($hit) { '재현됨' } else { '재현 안 됨' })"
    } else {
        $still = @($c.disabled | Where-Object { (& sc.exe query "$_" 2>&1 | Out-String) -match 'RUNNING' })
        $c.after_fix = [pscustomobject]@{ problem_seen = $hit; still_running = $still }
        $c.resolved = -not $hit
        Log "[$id] 조치 뒤 같은 문제: $(if ($hit) { '또 생김 -> 해결 안 됨' } else { '없음 -> 해결됨' })$(if ($still.Count) { " (아직 도는 것: $($still -join ', '))" })"
        Conflict-Log "[$id] 조치 뒤 -> $(if ($hit) { '해결 안 됨' } else { '해결됨' })"
    }
    Save-Conflicts $list
}
# ---- 해결 방안 여러 개 시도 (11/26) ----
$solDir = Join-Path $share 'solutions'
$solCsv = Join-Path $solDir 'solutions.csv'
$candText = [ordered]@{
    baseline = '원래 상태(문제 재현)'; retry = '다시 실행'; compat = '호환성 모드(Windows 8)로 실행'; reinstall = '같은 판 다시 설치'
    'clean-temp' = '임시 파일 정리'; update = '고친(최신) 판으로 업데이트'; 'disable-bank-prep' = '은행 보안 프로그램 6종 끄기(재부팅 전)'
    'disable-bank' = '은행 보안 프로그램 6종 끄기 + 재부팅'; remove = '프로그램 지우기'
}
function Csv-Cell([string]$v) { '"' + ($v -replace '"', '""') + '"' }
function Add-SolutionRow($r) {
    New-Item -ItemType Directory -Force -Path $solDir | Out-Null
    if (-not (Test-Path $solCsv)) {
        $h = '시각,실행,VM,문제,정답_원인,정답_범인,방안,방안_설명,문제_다시생김,해결,종료코드,기록,비고'
        [IO.File]::WriteAllText($solCsv, $h + "`r`n", (New-Object Text.UTF8Encoding($true)))   # BOM: 엑셀에서 한글이 안 깨지게
    }
    $cells = @((Get-Date -Format 'yyyy-MM-dd HH:mm'), $stamp, $(if ($bankVm) { '은행6종' } else { '보안없음' }), $r.problem, $r.truth_cause, $r.truth_culprit, $r.candidate, $r.text, $r.problem_seen, $r.resolved, $r.exit_code, ($r.dumps -join ' '), $r.note)
    Add-Content -Path $solCsv -Value (($cells | ForEach-Object { Csv-Cell ([string]$_) }) -join ',') -Encoding UTF8
}
function Save-Trial([string]$id, $r) {
    $f = Join-Path $outDir "solve-$id.json"
    $list = @()
    if (Test-Path $f) { $v = Get-Content $f -Raw -Encoding UTF8 | ConvertFrom-Json; $list = @($v) }
    $list += $r
    ConvertTo-Json -InputObject @($list) -Depth 5 | Set-Content -Path $f -Encoding UTF8
}
function Expand-Solve([string[]]$p, [int]$idx) {
    # solve <bug|fault> <id> -> trial 줄들로 펼친다(재부팅이 끼어도 이어지게 줄로 남김)
    $kind = $p[1]; $id = $p[2]
    $cfg = Get-Content (Join-Path $share 'auto\bugs.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $c = @('baseline', 'retry', 'compat')
    $pin = ''
    if ($kind -eq 'bug') {
        $c += 'reinstall', 'clean-temp'
        $fx = $id -replace '^real-', 'fixed-'
        if ($fx -ne $id -and $cfg.bugs.$fx) { $c += 'update' }
    } else {
        $c += 'clean-temp'
        $pin = 'alias=' + (@($cfg.aliases) | Get-Random).exe   # 방안마다 같은 프로그램 이름·경로
    }
    $lines2 = @($c | ForEach-Object { "trial $kind $id $_ $pin".Trim() })
    if ($bankVm) { $lines2 += "trial $kind $id disable-bank-prep $pin".Trim(), 'reboot', "trial $kind $id disable-bank $pin".Trim() }
    $lines2 += "trial $kind $id remove $pin".Trim()   # 되돌리기 어려워 맨 뒤
    Insert-Lines $idx $lines2
    $all = @($c); if ($bankVm) { $all += 'disable-bank' }; $all += 'remove'
    Log "[해결 방안 시도] $kind $id : $($all -join ', ')"
}
function Find-CulpritPath($b) {
    $leaf = $b.culprit
    if ((Split-Path $b.exe -Leaf) -ieq $leaf) { return $b.exe }
    $cfg = Get-Content (Join-Path $share 'auto\bugs.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    foreach ($pkid in @($b.packages)) {
        $dest = 'C:\' + ($cfg.packages.$pkid.dest -replace '/', '\')
        $hit = Get-ChildItem $dest -Recurse -Filter $leaf -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($hit) { return $hit.FullName }
    }
    return $null
}
function Run-Trial([string[]]$p, [string]$label) {
    $kind = $p[1]; $id = $p[2]; $cand = $p[3]
    $script:pinAlias = $null
    foreach ($x in $p) { if ($x -like 'alias=*') { $script:pinAlias = $x.Substring(6) } }
    $cfg = Get-Content (Join-Path $share 'auto\bugs.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $b = if ($kind -eq 'bug') { $cfg.bugs.$id } else { $null }
    $f = if ($kind -eq 'fault') { $cfg.faults.$id } else { $null }
    $truthCause = if ($b) { 'app_bug' } elseif ($f) { $f.truth.cause_category } else { '' }
    $truthCulprit = if ($b) { $b.culprit } elseif ($f -and $script:pinAlias) { "$($script:pinAlias).exe" } else { '' }
    $r = [ordered]@{ problem = "$kind $id"; truth_cause = $truthCause; truth_culprit = $truthCulprit; candidate = $cand; text = $candText[$cand]; problem_seen = $null; resolved = $null; exit_code = ''; dumps = @(); note = '' }
    Log "  [방안] $($r.text)"
    $undo = $null; $runId = $id
    switch ($cand) {
        'compat' {
            $path = if ($b) { Find-CulpritPath $b } else { $null }
            if ($f -and $script:pinAlias) {
                $al = @($cfg.aliases) | Where-Object { $_.exe -eq $script:pinAlias } | Select-Object -First 1
                $path = Join-Path (Join-Path $env:ProgramFiles ($al.dir -replace '/', '\')) "$($al.exe).exe"
            }
            if ($path) {
                $key = 'HKCU:\Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers'
                New-Item -Path $key -Force | Out-Null
                New-ItemProperty -Path $key -Name $path -Value '~ WIN8RTM' -PropertyType String -Force | Out-Null
                Log "    호환성 모드 설정: $path"
                $undo = { Remove-ItemProperty -Path $key -Name $path -ErrorAction SilentlyContinue }.GetNewClosure()
            } else { $r.note = '범인 경로를 못 찾음' }
        }
        'reinstall' {
            foreach ($pkid in @($b.packages)) {
                $mark = Join-Path 'C:\autotest\pkg' ((($cfg.packages.$pkid.dest) -replace '[\\/]', '_') + '.txt')
                Remove-Item $mark -Force -ErrorAction SilentlyContinue
            }
            Log '    설치 표시를 지워 다시 내려받아 새로 설치하게 함'
        }
        'clean-temp' {
            Get-ChildItem $env:TEMP -Force -ErrorAction SilentlyContinue | Where-Object { $_.Name -notlike 'pca-*' } | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
            Get-ChildItem 'C:\Windows\Temp' -Force -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
            Log '    사용자·Windows 임시 폴더 비움'
        }
        'update' { $runId = $id -replace '^real-', 'fixed-'; Log "    고친 판으로 실행: $runId" }
        'disable-bank-prep' {
            $done = @()
            foreach ($m in $bankMap.Keys) { foreach ($x in $bankMap[$m]) { $null = & sc.exe stop "$x" 2>&1; $null = & sc.exe config "$x" start= disabled 2>&1; if ($LASTEXITCODE -eq 0) { $done += $x } } }
            Log "    끔(다음 부팅부터): $($done -join ', ')"
            $r.note = "끈 것 $($done.Count)개; 재부팅 뒤 disable-bank 에서 확인"
            Save-Trial $id $r
            return 0
        }
        'remove' {
            if ($b) { foreach ($pkid in @($b.packages)) { Remove-Item ('C:\' + ($cfg.packages.$pkid.dest -replace '/', '\')) -Recurse -Force -ErrorAction SilentlyContinue } }
            if ($f -and $script:pinAlias) { $al = @($cfg.aliases) | Where-Object { $_.exe -eq $script:pinAlias } | Select-Object -First 1; Remove-Item (Join-Path $env:ProgramFiles ($al.dir -replace '/', '\')) -Recurse -Force -ErrorAction SilentlyContinue }
            # 지운 프로그램은 다시 실행할 수 없다 -> 같은 작업을 해도 그 문제는 안 생기지만, 그 프로그램을 못 쓴다
            $r.problem_seen = $false; $r.resolved = $true; $r.note = '문제는 사라지지만 그 프로그램을 쓸 수 없음(대가 큼)'
            Log "    지움 -> 해결(대가: 프로그램을 못 씀)"
            Save-Trial $id $r; Add-SolutionRow ([pscustomobject]$r)
            return 0
        }
    }
    # 같은 문제 작업을 다시 한다
    $t = Get-Date
    $code = -1; $slow = $false; $seen = $false
    if ($b) {
        if ($cand -eq 'update') { $code = Run-Bug $runId $label } else { $code = Run-Bug $id $label }
    } else {
        $info = Run-Fault $id
        if ($info) { $code = $info.code; $seen = [bool]$info.seen; $slow = @('cpu', 'leak', 'disk') -contains $info.mode }
    }
    if ($undo) { & $undo; Log '    호환성 모드 되돌림' }
    $n = Collect-Dumps $t $label
    $prob = if ($slow) { $seen } else { Test-Problem $script:lastDumps $code $false }
    $r.problem_seen = $prob; $r.exit_code = ('0x{0:x8}' -f $code); $r.dumps = @($script:lastDumps)
    if ($cand -eq 'baseline') { $script:solveBase = $prob; $r.resolved = $null; if (-not $prob) { $r.note = '원래 상태에서 문제가 재현 안 됨 - 이 문제의 방안 결과는 판단 불가' } }
    else { $r.resolved = -not $prob }
    Log "    문제 다시 생김: $(if ($prob) { '예' } else { '아니오' })$(if ($cand -ne 'baseline') { " -> $(if ($r.resolved) { '효과 있음' } else { '효과 없음' })" })"
    Save-Trial $id $r; Add-SolutionRow ([pscustomobject]$r)
    return $n
}
$goldFile = Join-Path $share 'auto\gold.ps1'
if (Test-Path $goldFile) { try { . $goldFile } catch { Log "gold.ps1 을 못 읽음(문법 오류?): $($_.Exception.Message)" } }   # 골드셋 사례 정의와 Run-Gold
if (-not (Get-Command Run-Gold -ErrorAction SilentlyContinue)) { function Run-Gold([string]$id, [string]$label) { Log "  [골드 $id] gold.ps1 이 없거나 읽지 못해 건너뜀"; return 0 } }
function Run-Scenario([string[]]$parts, [string]$label, [datetime]$t0) {
    $cmd = $parts[0].ToLower()
    $arg = 0
    if ($parts.Count -gt 1) { [int]::TryParse($parts[1], [ref]$arg) | Out-Null }
    $script:deviation = $null
    $null = switch ($cmd) {
        'failfast'      { Run-Child $cmd "[Environment]::FailFast('pca autotest failfast')" }
        # av: PowerShell 이 처리 안 된 예외를 자체 오류 보고(WER 1001, 유형 PowerShell)로 남기고 종료 코드 2 로 끝난다(11/20 확인). 1001 경로 시험용
        'av'            { Run-Child $cmd "Add-Type -TypeDefinition 'public static class PcaAv { public static void Go() { var t = new System.Threading.Thread(() => System.Runtime.InteropServices.Marshal.WriteInt32(System.IntPtr.Zero, 0)); t.Start(); t.Join(); } }'`n[PcaAv]::Go()" }
        'stackoverflow' { Run-Child $cmd "Add-Type -TypeDefinition 'public static class PcaSo { public static int R(int x) { return R(x + 1) + 1; } }'`n[PcaSo]::R(0)" }
        'hotkey'        { Send-Hotkey; Log '  Ctrl+Shift+F12 보냄' }
        'cpu'           { Run-Load $cmd $(if ($arg -gt 0) { $arg } else { 60 }) "Add-Type -TypeDefinition 'public static class PcaCpu { public static void Burn(int sec) { int n = System.Environment.ProcessorCount; System.DateTime end = System.DateTime.UtcNow.AddSeconds(sec); System.Threading.Thread[] ts = new System.Threading.Thread[n]; for (int i = 0; i < n; i++) { ts[i] = new System.Threading.Thread(() => { double x = 0; while (System.DateTime.UtcNow < end) { x += System.Math.Sqrt(x + 1); } }); ts[i].Start(); } for (int i = 0; i < n; i++) { ts[i].Join(); } } }'`n[PcaCpu]::Burn(SEC)" }
        'mem'           { Run-Load $cmd $(if ($arg -gt 0) { $arg } else { 60 }) "`$mb = [int]((Get-CimInstance Win32_OperatingSystem).TotalVisibleMemorySize / 1024 * 0.6)`nAdd-Type -TypeDefinition 'public static class PcaMem { public static System.Collections.Generic.List<byte[]> Hold = new System.Collections.Generic.List<byte[]>(); public static void Grab(int mb, int sec) { for (int i = 0; i < mb / 100; i++) { byte[] b = new byte[100 * 1024 * 1024]; for (int j = 0; j < b.Length; j += 4096) { b[j] = 1; } Hold.Add(b); } System.Threading.Thread.Sleep(sec * 1000); } }'`n[PcaMem]::Grab(`$mb, SEC)" }
        'burst'         { for ($k = 0; $k -lt 3; $k++) { Run-Child $cmd "[Environment]::FailFast('pca autotest burst')"; Start-Sleep -Seconds 3 } }
        'bug'           { $null = Run-Bug $parts[1] $label }
        'fault'         { $null = Run-Fault $parts[1] }
        'fixcheck'      { $script:fixN = Run-FixCheck $parts $label }
        'trial'         { $script:fixN = Run-Trial $parts $label }
        'gold'          { $script:fixN = Run-Gold $parts[1] $label }
    }
    $settle = if ($cmd -eq 'burst') { 45 } else { 0 }
    if ($cmd -eq 'fixcheck' -or $cmd -eq 'trial' -or $cmd -eq 'gold') { return [int]$script:fixN }
    return [int](Collect-Dumps $t0 $label $settle)
}

# ---- 실행 ----
$warmup = 120; $gap = 60; $shutdown = $false; $first = $true
$summary = New-Object System.Collections.ArrayList
$sumFile = Join-Path $outDir 'summary.json'
if ($resumed -and (Test-Path $sumFile)) { foreach ($x in @(Get-Content $sumFile -Raw -Encoding UTF8 | ConvertFrom-Json)) { [void]$summary.Add($x) } }
for ($i = 0; $i -lt $lines.Count; $i++) {
    $parts = $lines[$i] -split '\s+'
    $cmd = $parts[0].ToLower()
    $arg = 0
    if ($parts.Count -gt 1) { [int]::TryParse($parts[1], [ref]$arg) | Out-Null }
    # 주의: PowerShell 의 switch 안 continue 는 for 가 아니라 switch 에 걸리므로 if 로 쓴다
    if ($cmd -eq 'warmup') { $warmup = $arg; continue }
    if ($cmd -eq 'gap') { $gap = $arg; continue }
    if ($cmd -eq 'shutdown') { $shutdown = $true; continue }
    if ($cmd -eq 'wait') { Log "기다림 $arg 초"; Start-Sleep -Seconds $arg; continue }
    if ($cmd -eq 'reboot') {
        $rest = @("warmup $warmup", "gap $gap")
        if ($shutdown) { $rest += 'shutdown' }
        for ($k = $i + 1; $k -lt $lines.Count; $k++) { $rest += $lines[$k] }
        Set-Content -Path $resumeFile -Value (@($stamp) + $rest) -Encoding UTF8
        $summary | ConvertTo-Json | Set-Content -Path $sumFile -Encoding UTF8
        Log '재부팅합니다. 로그온 뒤 이어서 합니다.'
        Start-Sleep -Seconds 5; Restart-Computer -Force; return
    }
    if ($cmd -like 'conflict-*') { Handle-Conflict $cmd $parts[1] $i; continue }
    if ($cmd -eq 'solve') { Expand-Solve $parts $i; continue }
    if ($cmd -eq 'install') {
        $what = if ($parts.Count -gt 1) { $parts[1] } else { 'bank' }
        Log "[설치] $what"
        $ti = Get-Date
        Install-Set $what
        $n = Collect-Dumps $ti "install-$what" 0 20
        [void]$summary.Add([pscustomobject]@{ step = "install-$what"; started = $ti.ToString('o'); dumps = $n })
        $first = $true   # 설치 뒤 첫 시나리오도 준비 시간을 다시 잰다(블랙박스 기준이라 대개 바로 지나감)
        continue
    }
    if (@('failfast', 'av', 'stackoverflow', 'hotkey', 'cpu', 'mem', 'burst', 'bug', 'fault', 'fixcheck', 'trial', 'gold') -notcontains $cmd) { Log "모르는 줄이라 건너뜀: $($lines[$i])"; continue }
    if ($first) {
        $up = [int]((Get-Date) - @($bb)[0].StartTime).TotalSeconds
        $left = $warmup - $up
        if ($left -gt 0) { Log "준비 시간: 블랙박스가 켜진 지 $up 초, $left 초 더 기다림"; Start-Sleep -Seconds $left }
        $first = $false
    } else { Log "다음 시나리오까지 $gap 초"; Start-Sleep -Seconds $gap }

    $label = '{0:d2}-{1}' -f ($summary.Count + 1), $(if (($cmd -eq 'bug' -or $cmd -eq 'fault') -and $parts.Count -gt 1) { $parts[1] } elseif ($cmd -eq 'fixcheck' -and $parts.Count -gt 2) { "fix-$($parts[2])" } elseif ($cmd -eq 'trial' -and $parts.Count -gt 3) { "sol-$($parts[2])-$($parts[3])" } elseif ($cmd -eq 'gold' -and $parts.Count -gt 1) { "gold-$($parts[1])" } else { $cmd })
    Log "[$label] 시작"
    $t0 = Get-Date
    $script:expected = New-Object System.Collections.ArrayList
    $n = Run-Scenario $parts $label $t0
    [void]$summary.Add([pscustomobject]@{ step = $label; started = $t0.ToString('o'); dumps = $n })
    Check-Unexpected $t0 $label $lines[$i] $i
}
$summary | ConvertTo-Json | Set-Content -Path $sumFile -Encoding UTF8
Log ("끝: 시나리오 {0}개, 기록이 생긴 것 {1}개" -f $summary.Count, @($summary | Where-Object { $_.dumps -gt 0 }).Count)
if ($shutdown) { Log 'VM 을 끕니다.'; Start-Sleep -Seconds 5; Stop-Computer -Force }
