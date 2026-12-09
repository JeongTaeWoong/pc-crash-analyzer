# PC 블랙박스 VMware 자동 시험 - VM 안에서 "관리자 PowerShell"로 한 번만 실행한다.
#   powershell -ExecutionPolicy Bypass -File "\\vmware-host\Shared Folders\vm-out\auto\setup-vm.ps1"
# 하는 일: (1) C:\autotest\start.ps1 만들기 (2) 로그온 때 관리자 권한으로 start.ps1 을 켜는 예약 작업 "PcaAutoTest"
#          (3) 자동 로그인(이 VM 계정 비밀번호를 VM 의 레지스트리에 저장 - 시험용 VM 에서만 쓸 것)
# 끝나면 VM 을 끄고 VMware 에서 스냅샷 "02-autotest-ready" 를 찍는다. 되돌리기: -Remove
param([switch]$Remove)
$ErrorActionPreference = 'Stop'
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) { Write-Host '관리자 PowerShell 에서 실행해 주세요(시작 버튼 오른쪽 클릭 -> 터미널(관리자)).' -ForegroundColor Red; return }
$taskName = 'PcaAutoTest'
$wl = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon'

if ($Remove) {
    Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue
    Set-ItemProperty $wl -Name AutoAdminLogon -Value '0'
    Remove-ItemProperty $wl -Name DefaultPassword -ErrorAction SilentlyContinue
    Write-Host '예약 작업과 자동 로그인을 지웠어요.'
    return
}

# 1) 시작 스크립트: 공유 폴더가 보일 때까지 기다렸다가 노트북 쪽 boot.ps1 을 실행
New-Item -ItemType Directory -Force -Path 'C:\autotest' | Out-Null
$start = @'
$boot = '\\vmware-host\Shared Folders\vm-out\auto\boot.ps1'
Start-Transcript -Path 'C:\autotest\last-start.log' -Force | Out-Null
$deadline = (Get-Date).AddMinutes(3)
while (-not (Test-Path $boot) -and (Get-Date) -lt $deadline) { Start-Sleep -Seconds 5 }
if (Test-Path $boot) { & $boot } else { Write-Host "공유 폴더를 찾지 못했어요: $boot" }
Stop-Transcript | Out-Null
Start-Sleep -Seconds 15
'@
Set-Content -Path 'C:\autotest\start.ps1' -Value $start -Encoding UTF8
Write-Host '[1/3] C:\autotest\start.ps1 만듦'

# 2) 예약 작업: 이 사용자가 로그온하면 20초 뒤 관리자 권한으로(블랙박스 기록 폴더는 관리자만 읽을 수 있음)
$user = "$env:USERDOMAIN\$env:USERNAME"
$act = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument '-NoProfile -ExecutionPolicy Bypass -File "C:\autotest\start.ps1"'
$trg = New-ScheduledTaskTrigger -AtLogOn -User $user
$trg.Delay = 'PT20S'
$prn = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Highest
$set = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Hours 3)
Register-ScheduledTask -TaskName $taskName -Action $act -Trigger $trg -Principal $prn -Settings $set -Force | Out-Null
Write-Host "[2/3] 예약 작업 $taskName 등록 ($user, 관리자 권한)"

# 3) 자동 로그인
$lu = Get-LocalUser -Name $env:USERNAME -ErrorAction SilentlyContinue
if ($lu -and "$($lu.PrincipalSource)" -eq 'MicrosoftAccount') {
    Write-Host '[3/3] 이 계정은 Microsoft 계정이라 자동 로그인을 건너뜀. 켤 때마다 직접 로그인하면 그 뒤는 자동으로 돌아요.' -ForegroundColor Yellow
} else {
    $sec = Read-Host "[3/3] 자동 로그인용: '$env:USERNAME' 계정의 비밀번호(PIN 아님, 없으면 그냥 Enter)" -AsSecureString
    $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($sec)
    try { $plain = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
    Set-ItemProperty $wl -Name AutoAdminLogon -Value '1'
    Set-ItemProperty $wl -Name DefaultUserName -Value $env:USERNAME
    Set-ItemProperty $wl -Name DefaultDomainName -Value $env:COMPUTERNAME
    Set-ItemProperty $wl -Name DefaultPassword -Value $plain
    Remove-ItemProperty $wl -Name AutoLogonCount -ErrorAction SilentlyContinue
    # "Windows Hello 로만 로그인" 이 켜져 있으면 비밀번호 자동 로그인이 막히므로 끈다
    $pl = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\PasswordLess\Device'
    New-Item -Path $pl -Force | Out-Null
    Set-ItemProperty $pl -Name DevicePasswordLessBuildVersion -Value 0 -Type DWord
    Write-Host '[3/3] 자동 로그인 켬'
}
Write-Host ''
Write-Host '끝났어요. 이제 VM 을 끄고(시작 -> 전원 -> 시스템 종료), VMware 에서 스냅샷을 찍어 주세요(02-autotest-ready 또는 자동 로그인을 켰으면 03-autologon-ready).' -ForegroundColor Green
