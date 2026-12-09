# 노트북(호스트)에서 로그온 1분 뒤 + 그 뒤 10분마다 실행된다. VM 이 쉬고 있을 때:
#   1) vm-out\auto\next.txt 가 있으면 그것을 한 번 돌리고
#   2) 없으면 vm-out\auto\loop.txt 의 묶음('---' 로 구분)을 차례로 하나 골라 next.txt 로 만들어 돌린다(전원이 연결돼 있을 때만).
#   묶음 안에 '@snapshot 이름' 줄이 있으면 그 스냅샷으로 되돌린다(기본 03-autologon-ready). 멈추려면 loop.txt 를 지운다.
#   '@save 이름' 줄이 있으면 그 시험이 끝나 VM 이 꺼진 뒤 다음 차례에 그 이름으로 스냅샷을 찍는다(예: 보안 프로그램 설치 상태 저장).
# VM 안에서는 자동 로그인 -> 예약 작업 PcaAutoTest -> boot.ps1 이 시험·기록 복사·VM 끄기를 한다.
#   등록:        powershell -ExecutionPolicy Bypass -File host-autorun.ps1 -Register
#   암호 저장:   powershell -ExecutionPolicy Bypass -File host-autorun.ps1 -SetPassword   (VM 암호화 비밀번호, 이 노트북 계정만 풀 수 있게 저장)
#   지금 실행:   powershell -ExecutionPolicy Bypass -File host-autorun.ps1
#   해제:        powershell -ExecutionPolicy Bypass -File host-autorun.ps1 -Unregister
param([switch]$Register, [switch]$Unregister, [switch]$SetPassword)
$ErrorActionPreference = 'Continue'
$vmx = 'C:\VMs\win11-test\win11-test.vmx'
$snapshot = '03-autologon-ready'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$repo = Split-Path -Parent (Split-Path -Parent $here)
$auto = Join-Path $repo 'vm-out\auto'
$logFile = Join-Path $auto 'host.log'
$secDir = Join-Path $env:LOCALAPPDATA 'pca-vmware'
$secFile = Join-Path $secDir 'vm-password.txt'
$taskName = 'PcaVmAutoRun'
function Log([string]$m) { $l = '{0}  {1}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $m; Write-Host $l; Add-Content -Path $logFile -Value $l -Encoding UTF8 }

# 12/01 송민석 요청: 프로젝트 기간(12/20까지)에는 어떤 경우에도 화면이 꺼지지 않게 - 삼성 설정 앱 등이 값을 되돌려도 10분마다 다시 맞춘다.
#   화면 끄기·절전·최대 절전 = 안 함(전원·배터리), 덮개 닫기 = 아무것도 안 함(전원·배터리)
# 12/21 부터는 한 번만 원래대로: 화면 끄기 30분(유지 요청), 절전 3분·3분, 덮개 닫기 절전·절전
if ((Get-Date) -lt [datetime]'2026-12-21') {
    foreach ($a in 'monitor-timeout-ac', 'monitor-timeout-dc', 'standby-timeout-ac', 'standby-timeout-dc', 'hibernate-timeout-ac', 'hibernate-timeout-dc') { $null = & powercfg.exe /change $a 0 2>&1 }
    $null = & powercfg.exe /setacvalueindex SCHEME_CURRENT SUB_BUTTONS LIDACTION 0 2>&1
    $null = & powercfg.exe /setdcvalueindex SCHEME_CURRENT SUB_BUTTONS LIDACTION 0 2>&1
    $null = & powercfg.exe /setactive SCHEME_CURRENT 2>&1
} else {
    $restored = Join-Path $env:LOCALAPPDATA 'pca-vmware\power-restored.txt'
    if (-not (Test-Path $restored)) {
        $null = & powercfg.exe /change monitor-timeout-ac 30 2>&1; $null = & powercfg.exe /change monitor-timeout-dc 30 2>&1
        $null = & powercfg.exe /change standby-timeout-ac 3 2>&1; $null = & powercfg.exe /change standby-timeout-dc 3 2>&1
        $null = & powercfg.exe /setacvalueindex SCHEME_CURRENT SUB_BUTTONS LIDACTION 1 2>&1
        $null = & powercfg.exe /setdcvalueindex SCHEME_CURRENT SUB_BUTTONS LIDACTION 1 2>&1
        $null = & powercfg.exe /setactive SCHEME_CURRENT 2>&1
        New-Item -ItemType Directory -Force -Path (Split-Path $restored) | Out-Null
        Set-Content -Path $restored -Value (Get-Date -Format 'yyyy-MM-dd HH:mm')
        Log '프로젝트 기간이 끝나 전원 설정을 원래대로 돌림(화면 끄기 30분, 절전 3분, 덮개 닫기 절전)'
    }
}

function Register-Task {
    $act = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$PSCommandPath`""   # 함수 안에서는 $MyInvocation 이 함수를 가리키므로 $PSCommandPath
    $trg = New-ScheduledTaskTrigger -AtLogOn -User "$env:USERDOMAIN\$env:USERNAME"
    $trg.Delay = 'PT1M'
    $rep = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(10) -RepetitionInterval (New-TimeSpan -Minutes 10)
    $set = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Minutes 10) -MultipleInstances IgnoreNew
    Register-ScheduledTask -TaskName $taskName -Action $act -Trigger @($trg, $rep) -Settings $set -Force | Out-Null
    Write-Host "등록했어요: 로그온 1분 뒤 + 10분마다 $taskName (VM 이 쉬고 있고 할 일이 있을 때만 켬)" -ForegroundColor Green
}
if ($Register) { Register-Task; return }
if ($Unregister) { Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue; Write-Host '해제했어요.'; return }
if ($SetPassword) {
    New-Item -ItemType Directory -Force -Path $secDir | Out-Null
    Read-Host 'VM 암호화 비밀번호' -AsSecureString | ConvertFrom-SecureString | Set-Content -Path $secFile
    Write-Host "저장했어요: $secFile (이 노트북의 이 계정만 풀 수 있음)" -ForegroundColor Green
    return
}

# 11/23 전에 등록한 작업(로그온 때 한 번만)이면 30분 반복을 스스로 추가한다 - 다시 등록하러 bat 을 누를 필요 없게
try {
    $t = Get-ScheduledTask -TaskName $taskName -ErrorAction Stop
    # 11/26: 반복 간격 30분 -> 10분(시험이 끝난 뒤 VM 이 쉬는 시간을 줄여 기록을 더 많이)
    $rep = @($t.Triggers | Where-Object { $_.Repetition.Interval }) | Select-Object -First 1
    if (@($t.Triggers).Count -lt 2 -or -not $rep -or $rep.Repetition.Interval -ne 'PT10M') { Register-Task; Log '예약 작업을 10분 반복으로 다시 등록함' }
} catch { }
# 시험 중 노트북이 유휴 절전에 들어가지 않게(11/26): keep-awake.ps1 이 하나만 돌며, VM 이 켜져 있거나 할 일이 있고 전원이 연결돼 있는 동안 붙잡는다
try { Start-Process powershell.exe -ArgumentList '-NoProfile', '-WindowStyle', 'Hidden', '-ExecutionPolicy', 'Bypass', '-File', "`"$(Join-Path $here 'keep-awake.ps1')`"" -WindowStyle Hidden | Out-Null } catch { }
$vmrun = @("$env:ProgramFiles\VMware\VMware Workstation\vmrun.exe", "${env:ProgramFiles(x86)}\VMware\VMware Workstation\vmrun.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $vmrun) { Log '실패: vmrun.exe 를 못 찾음'; return }
$running = & $vmrun -T ws list 2>&1 | Out-String
$vmOn = $running -match [regex]::Escape($vmx)   # VM 이 시험 중이면 아래 멈춤 검사만 하고 다음 차례에

$vp = @()
if (Test-Path $secFile) {
    $sec = Get-Content $secFile | ConvertTo-SecureString
    $b = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($sec)
    try { $vp = @('-vp', [Runtime.InteropServices.Marshal]::PtrToStringBSTR($b)) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($b) }
}
# 암호화된 VM 은 -vp 없이 부르면 vmrun 이 비밀번호 입력을 기다리며 멈춘다(11/23) -> 미리 막는다
if ($vp.Count -eq 0 -and (Select-String -Path $vmx -Pattern '^encryption\.' -Quiet)) {
    Log '실패: 암호화된 VM 인데 저장된 비밀번호가 없음 -> import-vm-password.bat 을 한 번 실행'
    return
}

# VM 이 켜져 있으면: 시험 기록(run.log)이 75분 넘게 그대로면 멈춘 것으로 보고 강제로 끈다(11/26).
# 예: 충돌 조치로 보안 드라이버를 끄고 재부팅했는데 Windows 가 안 뜨는 경우 - 이것도 '예상 밖 문제'로 vm-out\conflicts.log 에 남긴다
# 11/29: 노트북 C: 가 꽉 차서(0바이트) VM 이 멈춤. VM 의 변경분 디스크(되돌린 뒤 쌓이는 vmdk)가 한 번에 18GB 까지 커졌음.
#        -> 남은 공간이 3GB 아래로 내려가면 VM 을 끄고 03 으로 되돌려 변경분을 버리고, 15GB 가 안 되면 새로 시작하지 않는다(11/30: 20 -> 15, 켜진 VM 의 메모리 파일 8GB 는 끄면 돌아옴).
$freeGb = [math]::Round((Get-PSDrive -Name C).Free / 1GB, 1)
$lowFlag = Join-Path $auto 'disk-low.txt'
$bat0 = @(Get-CimInstance Win32_Battery -ErrorAction SilentlyContinue) | Select-Object -First 1
# 11/29 송민석 요청: '오늘만' 배터리 15% 이하(충전 안 함)면 VM 이 안 돌아도 노트북을 끈다 -> 11/30 06:00 까지만.
#       그 뒤로는 원래대로: 시험 중(VM 켜짐) 15% 미만이면 VM 만 끈다.
$shutToday = (Get-Date) -lt [datetime]'2026-11-30 06:00'
if ($bat0 -and $bat0.BatteryStatus -eq 1 -and -not $shutToday -and $vmOn -and $bat0.EstimatedChargeRemaining -lt 15) {
    $null = & $vmrun -T ws @vp stop $vmx hard 2>&1
    Log "배터리 $($bat0.EstimatedChargeRemaining)% (충전 안 함) - 노트북이 꺼지기 전에 VM 을 끔(이 묶음은 버림)"
    return
}
if ($shutToday -and $bat0 -and $bat0.BatteryStatus -eq 1 -and $bat0.EstimatedChargeRemaining -le 15) {
    if ($vmOn) { $null = & $vmrun -T ws @vp stop $vmx hard 2>&1 }
    Log "배터리 $($bat0.EstimatedChargeRemaining)% (충전 안 함) - $(if ($vmOn) { '실험을 끝내고(VM 끔, 이 묶음은 버림) ' })1분 뒤 노트북을 끔"
    # 11/29 송민석 요청: 배터리 15% 가 되면 실험 종료 + 노트북 끄기. 1분 여유(취소: 명령 프롬프트에서 shutdown /a)
    $null = & shutdown.exe /s /t 60 /c "PC 블랙박스 VM 시험: 배터리 15% 이하라 1분 뒤 노트북을 끕니다(시험 중이면 시험도 끝냄). 취소하려면 shutdown /a" 2>&1
    return
}
if ($vmOn -and $freeGb -lt 3) {
    $null = & $vmrun -T ws @vp stop $vmx hard 2>&1
    $null = & $vmrun -T ws @vp revertToSnapshot $vmx '03-autologon-ready' 2>&1
    Log "C: 남은 공간 $freeGb GB - VM 을 강제로 끄고 03 으로 되돌려 변경분을 버림"
    try { Add-Content -Path (Join-Path $repo 'vm-out\conflicts.log') -Value ('{0}  -  [노트북] C: 공간 부족({1} GB)으로 VM 강제 종료' -f (Get-Date -Format 'yyyy-MM-dd HH:mm'), $freeGb) -Encoding UTF8 } catch { }
    return
}
if ($vmOn) {
    $lastLog = Get-ChildItem (Join-Path $repo 'vm-out\results') -Directory -ErrorAction SilentlyContinue | Sort-Object Name | Select-Object -Last 1 | ForEach-Object { Join-Path $_.FullName 'run.log' }
    if ($lastLog -and (Test-Path $lastLog)) {
        $idle = ((Get-Date) - (Get-Item $lastLog).LastWriteTime).TotalMinutes
        if ($idle -gt 75) {
            $tail = (Get-Content $lastLog -Encoding UTF8 | Select-Object -Last 1)
            $rs = & $vmrun -T ws @vp stop $vmx hard 2>&1 | Out-String
            Log ("VM 이 {0:N0}분째 기록이 없어 강제로 끔(마지막 줄: {1}) {2}" -f $idle, $tail, $rs.Trim())
            $why = if ($tail -match '재부팅') { '재부팅 뒤 로그온까지 못 감(부팅 실패 가능)' } else { '시험 도중 멈춤' }
            try { Add-Content -Path (Join-Path $repo 'vm-out\conflicts.log') -Value ('{0}  {1}  [VM] {2} · 마지막 줄: {3}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm'), (Split-Path (Split-Path $lastLog) -Leaf), $why, $tail) -Encoding UTF8 } catch { }
        }
    }
    return
}

if ($freeGb -lt 15) {
    if (-not (Test-Path $lowFlag)) {
        $null = & $vmrun -T ws @vp revertToSnapshot $vmx '03-autologon-ready' 2>&1   # 지난 시험의 변경분 디스크를 버려 공간을 돌려받음
        Set-Content -Path $lowFlag -Value $freeGb
        Log "C: 남은 공간 $freeGb GB(15GB 미만) - 03 으로 되돌려 변경분만 버리고, 공간이 생길 때까지 시험을 쉼"
    }
    return
}
if (Test-Path $lowFlag) { Remove-Item $lowFlag -Force; Log "C: 남은 공간 $freeGb GB - 시험을 다시 시작" }

# 지난 시험이 '@save 이름' 을 남겼으면, VM 이 꺼진 지금 스냅샷을 찍는다
$pendingSave = Join-Path $auto 'pending-save.txt'
# 11/25: 11/23 설치 도중 노트북을 꺼서 VM 이 '일시 중단'된 채로 남았고, 그 상태가 04 로 저장돼 버렸다(되돌릴 때마다 설치가 다시 이어짐).
#        -> 일시 중단 상태(.vmss)이거나, 마지막 시험 기록이 'VM 을 끕니다' 로 끝나지 않았으면 저장하지 않는다.
$suspended = @(Get-ChildItem -Path (Split-Path $vmx) -Filter *.vmss -ErrorAction SilentlyContinue).Count -gt 0
if ($suspended) { Log 'VM 이 일시 중단 상태(시험 도중 노트북이 꺼졌던 것으로 보임) - 이번 차례에 스냅샷으로 되돌리며 버림' }
if (Test-Path $pendingSave) {
    $saveName = (Get-Content $pendingSave -Raw).Trim()
    Remove-Item $pendingSave -Force
    $lastLog = Get-ChildItem (Join-Path $repo 'vm-out\results') -Directory -ErrorAction SilentlyContinue | Sort-Object Name | Select-Object -Last 1 | ForEach-Object { Join-Path $_.FullName 'run.log' }
    $finished = $lastLog -and (Test-Path $lastLog) -and ((Get-Content $lastLog -Encoding UTF8 | Select-Object -Last 1) -match 'VM 을 끕니다')
    if ($suspended -or -not $finished) {
        Log "스냅샷 저장 안 함($saveName): 지난 시험이 끝까지 가지 않았음. 그 시험을 다시 해야 함"
    } else {
        $rs = & $vmrun -T ws @vp snapshot $vmx $saveName 2>&1 | Out-String
        if ($LASTEXITCODE -eq 0) { Log "스냅샷 저장: $saveName" } else { Log "스냅샷 저장 실패($saveName): $($rs.Trim())" }
    }
}

$next = Join-Path $auto 'next.txt'
$loop = Join-Path $auto 'loop.txt'
if (-not (Test-Path $next)) {
    if (-not (Test-Path $loop)) { return }   # 할 일이 없으면 조용히 끝
    # 11/29: 충전 중이 아니어도 돈다. 다만 배터리가 40% 미만이면 새로 시작하지 않는다(도중에 꺼져 VM 이 일시 중단되는 것 막기)
    $bat = @(Get-CimInstance Win32_Battery -ErrorAction SilentlyContinue) | Select-Object -First 1
    if ($bat -and $bat.BatteryStatus -eq 1 -and $bat.EstimatedChargeRemaining -lt 40) { Log "배터리 $($bat.EstimatedChargeRemaining)% (충전 안 함) - 40% 미만이라 새 시험을 쉼"; return }
    $blocks = New-Object System.Collections.ArrayList   # 배열의 배열(묶음이 하나여도 펼쳐지지 않게 ArrayList)
    foreach ($chunk in ((Get-Content $loop -Raw -Encoding UTF8) -split '(?m)^\s*---\s*$')) {
        $ls = @($chunk -split '\r?\n' | ForEach-Object { ($_ -replace '#.*$', '').Trim() } | Where-Object { $_ })
        if ($ls.Count -gt 0) { [void]$blocks.Add($ls) }
    }
    if ($blocks.Count -eq 0) { return }
    $stateFile = Join-Path $auto 'loop-state.txt'
    $idx = 0
    if (Test-Path $stateFile) { [int]::TryParse((Get-Content $stateFile -Raw).Trim(), [ref]$idx) | Out-Null }
    # 11/30: 지난 묶음이 끝까지 못 갔으면(노트북을 끄거나 공간·배터리로 VM 을 껐으면) 그 묶음을 다시 한다. 같은 묶음은 최대 3번까지
    $lastFile = Join-Path $auto 'loop-last.txt'
    if (Test-Path $lastFile) {
        $lt = @(Get-Content $lastFile)
        $lastIdx = [int]$lt[0]; $tries = if ($lt.Count -gt 1) { [int]$lt[1] } else { 1 }
        $lastLog = Get-ChildItem (Join-Path $repo 'vm-out\results') -Directory -ErrorAction SilentlyContinue | Sort-Object Name | Select-Object -Last 1 | ForEach-Object { Join-Path $_.FullName 'run.log' }
        $done = $lastLog -and (Test-Path $lastLog) -and ((Get-Content $lastLog -Encoding UTF8 | Select-Object -Last 1) -match 'VM 을 끕니다')
        if (-not $done -and $tries -lt 3 -and $lastIdx -lt $blocks.Count) { $idx = $lastIdx; Log "지난 묶음($($lastIdx + 1))이 끝까지 못 가서 다시 함($($tries + 1)번째)"; $tries++ } else { $tries = 1 }
    } else { $tries = 1 }
    $idx = $idx % $blocks.Count
    Set-Content -Path $lastFile -Value @($idx, $tries)
    $block = @($blocks[$idx])
    if ($block -notcontains 'shutdown') { $block += 'shutdown' }
    Set-Content -Path $next -Value $block -Encoding UTF8
    Set-Content -Path $stateFile -Value (($idx + 1) % $blocks.Count)
    Log ("반복 묶음 {0}/{1}: {2}" -f ($idx + 1), $blocks.Count, ($block -join ' | '))
}
# 이번에 돌릴 목록에 '@snapshot 이름' 이 있으면 그 스냅샷을 쓴다
$snapLine = @(Get-Content $next -Encoding UTF8 | Where-Object { $_ -match '^\s*@snapshot\s+(\S+)' }) | Select-Object -First 1
if ($snapLine -and ($snapLine -match '^\s*@snapshot\s+(\S+)')) { $snapshot = $Matches[1] }

$saveLine = @(Get-Content $next -Encoding UTF8 | Where-Object { $_ -match '^\s*@save\s+(\S+)' }) | Select-Object -First 1
if ($saveLine -and ($saveLine -match '^\s*@save\s+(\S+)')) { Set-Content -Path $pendingSave -Value $Matches[1] }
Log "next.txt 있음 -> 스냅샷 $snapshot 로 되돌리고 켬"
$r1 = & $vmrun -T ws @vp revertToSnapshot $vmx $snapshot 2>&1 | Out-String
if ($LASTEXITCODE -ne 0) { Log "되돌리기 실패: $($r1.Trim())  (암호화 비밀번호가 필요하면 -SetPassword)"; return }
$r2 = & $vmrun -T ws @vp start $vmx nogui 2>&1 | Out-String
if ($LASTEXITCODE -ne 0) { Log "켜기 실패: $($r2.Trim())"; return }
Log 'VM 켬 (창 없음). 결과는 vm-out\results 에 쌓이고 VM 은 스스로 꺼짐'
