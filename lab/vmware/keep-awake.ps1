# 노트북이 시험 도중 절전에 들어가지 않게 붙잡는다(골드셋을 만드는 동안은 화면도 켜 둔다 - 12/01 추가). host-autorun.ps1 이 10분마다 켜 주고, 하나만 돈다.
# 붙잡는 조건: VM 이 켜져 있거나, (할 일 next.txt/loop.txt 가 있고 전원이 연결돼 있을 때). 조건이 풀리면 스스로 끝나고 평소대로 절전한다.
# 방법: SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED) - 유휴 절전과 화면 꺼짐을 막는다. 덮개를 닫는 절전은 막지 못한다.
# 12/01 추가: 이 노트북은 화면이 꺼지면 저전력 대기(S0)로 들어가 VM 이 일시 중단됐다(12/01 14:57, 15:24). 그래서 화면 꺼짐도 막는다.
#   예전 판(화면 꺼짐 허용)과 동시에 돌 수 있게 뮤텍스 이름을 바꿨다. 되돌리려면 keep-awake.ps1.bak-20261201 로 바꾸면 된다.
param([string]$Vmx = 'C:\VMs\win11-test\win11-test.vmx')
$created = $false
$m = New-Object System.Threading.Mutex($true, 'Local\PcaKeepAwake2', [ref]$created)
if (-not $created) { exit }   # 이미 돌고 있음
Add-Type -TypeDefinition 'using System.Runtime.InteropServices; public static class PcaPower { [DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint f); }'
$repo = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path))
$auto = Join-Path $repo 'vm-out\auto'
$vmrun = @("$env:ProgramFiles\VMware\VMware Workstation\vmrun.exe", "${env:ProgramFiles(x86)}\VMware\VMware Workstation\vmrun.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
while ($true) {
    $vmOn = $false
    if ($vmrun) { $vmOn = ((& $vmrun -T ws list 2>&1 | Out-String) -match [regex]::Escape($Vmx)) }
    $work = (Test-Path (Join-Path $auto 'next.txt')) -or (Test-Path (Join-Path $auto 'loop.txt'))
    $onBattery = @(Get-CimInstance Win32_Battery -ErrorAction SilentlyContinue | Where-Object { $_.BatteryStatus -eq 1 }).Count -gt 0
    $projectOn = (Get-Date) -lt [datetime]'2026-12-21'   # 12/01 송민석 요청: 12/20까지는 어떤 경우에도 화면이 안 꺼지게(배터리 절약 모드가 설정을 바꿔도 화면 유지 요청이 이김)
    if (-not ($projectOn -or $vmOn -or ($work -and -not $onBattery))) { break }   # 배터리일 때는 VM 이 도는 동안만 붙잡음(시험이 없으면 평소처럼 절전)
    [void][PcaPower]::SetThreadExecutionState([uint32]2147483651)   # 0x80000003 = ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED
    Start-Sleep -Seconds 60
}
[void][PcaPower]::SetThreadExecutionState([uint32]2147483648)       # 0x80000000 = ES_CONTINUOUS (붙잡기 해제)
$m.ReleaseMutex()
