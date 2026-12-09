# 골드셋 만들기(11/29) - 건호의 engine/data/external/gold-20261125 와 같은 기준을 VM 에서.
# boot.ps1 이 점(.)으로 불러 쓴다. 줄: gold <사례 id>
# 한 사례를 C(대조: 원인 없음 -> 정상) · I(주입: 원인 넣음 -> 증상) · F(해결: 해결책 적용 -> 정상) 단계로 나눠 단계마다 3번 반복한다.
# PCL-007 은 원인이 Windows 기본값이라 건호와 같이 I · F · I2(고친 뒤 되돌리면 재발).
# 단계가 끝날 때마다 Ctrl+Shift+F12 로 수동 기록 -> 블랙박스(0.9.0) 덤프를 단계별로 모은다(건호 골드에는 덤프가 없음).
# 결과: 결과 폴더 gold-<id>.json. 노트북에서 make-gold.py 가 gold_dataset.jsonl 로 묶는다.

$goldRepeat = 3
$goldDir = 'C:\autotest\gold'
$script:goldEnv = @{}      # 주입된 환경 변수(프로브 프로세스에 넘김)
$script:goldEnvDel = @()   # 프로브에서 지울 환경 변수
$script:goldPath = $null   # 프로브의 PATH 를 바꿀 때

function Invoke-Probe([string]$file, [string]$argLine, [int]$timeout = 90) {
    # 사용자가 하는 동작 하나(프로그램 실행)를 흉내 내고 출력·종료 코드를 받는다
    [void]$script:expected.Add([IO.Path]::GetFileNameWithoutExtension($file).ToLower())
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.FileName = $file; $psi.Arguments = $argLine; $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true; $psi.CreateNoWindow = $true
    $psi.WorkingDirectory = $goldDir
    foreach ($k in $script:goldEnv.Keys) { $psi.EnvironmentVariables[$k] = [string]$script:goldEnv[$k] }
    foreach ($k in $script:goldEnvDel) { $psi.EnvironmentVariables.Remove($k) }
    if ($script:goldPath) { $psi.EnvironmentVariables['PATH'] = $script:goldPath }
    try {
        $p = [Diagnostics.Process]::Start($psi)
        $o = $p.StandardOutput.ReadToEndAsync(); $e = $p.StandardError.ReadToEndAsync()
        if (-not $p.WaitForExit($timeout * 1000)) { try { $p.Kill() } catch { }; return [pscustomobject]@{ code = -2; out = 'TIMEOUT' } }
        $txt = (($o.Result + "`n" + $e.Result) -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -First 4) -join ' | '
        return [pscustomobject]@{ code = $p.ExitCode; out = $txt }
    } catch { return [pscustomobject]@{ code = -3; out = "LAUNCH_ERROR $($_.Exception.Message)" } }
}
function Set-UserEnv([string]$n, $v) {
    # 실제 PC 처럼 사용자 환경 변수(레지스트리)에도 남기고, 프로브에는 직접 넘긴다
    [Environment]::SetEnvironmentVariable($n, $v, 'User')
    if ($null -eq $v) { $script:goldEnv.Remove($n); $script:goldEnvDel += $n } else { $script:goldEnv[$n] = $v; $script:goldEnvDel = @($script:goldEnvDel | Where-Object { $_ -ne $n }) }
}
function Refresh-Inet {
    # 프록시 레지스트리를 바꾼 뒤 WinINET 에 알린다(INTERNET_OPTION_SETTINGS_CHANGED=39, REFRESH=37)
    if (-not ('PcaInet' -as [type])) { Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public static class PcaInet { [DllImport("wininet.dll", SetLastError=true)] public static extern bool InternetSetOption(IntPtr h, int o, IntPtr b, int l); }' }
    [void][PcaInet]::InternetSetOption([IntPtr]::Zero, 39, [IntPtr]::Zero, 0)
    [void][PcaInet]::InternetSetOption([IntPtr]::Zero, 37, [IntPtr]::Zero, 0)
}
function Gold-Net([string]$url) {
    # 새 PowerShell 프로세스로 접속(Windows 프록시·hosts 설정을 새로 읽게)
    $c = "try { `$r = Invoke-WebRequest '$url' -UseBasicParsing -TimeoutSec 15; 'NET_OK ' + `$r.StatusCode; exit 0 } catch { 'NET_FAIL ' + `$_.Exception.Message; exit 3 }"
    return Invoke-Probe "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" "-NoProfile -Command `"$c`"" 45
}
function Gold-Pkg([string]$id) {
    $cfg = Get-Content (Join-Path $share 'auto\bugs.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($id -eq 'jdk-21.0.9') {
        # Temurin JDK 21.0.9+10 공식 GitHub 배포본. SHA-256 은 npackd 목록에 적힌 값(Adoptium 공개 체크섬과 같아야 함)
        $pk = [pscustomobject]@{ url = 'https://github.com/adoptium/temurin21-binaries/releases/download/jdk-21.0.9%2B10/OpenJDK21U-jdk_x64_windows_hotspot_21.0.9_10.zip'; dest = 'Tools/Jdk21'; version = '21.0.9+10'; product = 'Eclipse Temurin JDK'; sha256 = '1C67DF516E9795C0B09F5714BFE151DA2E3CC988082042F5BBB60D75E4E63FB5'; files = @() }
        return (Install-Package $id $pk)
    }
    return (Install-Package $id $cfg.packages.$id)
}
function Gold-Files {
    # 12/02 추가 사례가 쓰는 작은 파일들(사용자 프로그램 대신)
    New-Item -ItemType Directory -Force -Path $goldDir, (Join-Path $goldDir 'shadow'), (Join-Path $goldDir 'doc'), (Join-Path $goldDir 'docs'), (Join-Path $goldDir 'conf') | Out-Null
    Set-Content (Join-Path $goldDir 'net.py') @'
import urllib.request as u
try:
    r = u.urlopen('https://example.com', timeout=15)
    print('NET_OK', r.status)
except Exception as e:
    print('NET_FAIL', type(e).__name__, e)
    raise SystemExit(3)
'@ -Encoding ASCII
    Set-Content (Join-Path $goldDir 'save.py') @'
import sys
try:
    open(sys.argv[1], 'w').write('saved')
    print('SAVE_OK')
except Exception as e:
    print('SAVE_FAIL', type(e).__name__, e)
    raise SystemExit(1)
'@ -Encoding ASCII
    Set-Content (Join-Path $goldDir 'port.js') @'
const s = require('net').createServer();
s.on('error', e => { console.log('PORT_FAIL', e.code); process.exit(3); });
s.listen(8080, () => { console.log('PORT_OK'); s.close(); });
'@ -Encoding ASCII
    Set-Content (Join-Path $goldDir 'shadow\json.py') '# 예전 실습에서 남은 같은 이름 파일(진짜 json 모듈을 가림)' -Encoding UTF8
    if (-not (Test-Path (Join-Path $goldDir 'conf\settings.json'))) { Set-Content (Join-Path $goldDir 'conf\settings.json') '{"theme": "light"}' -Encoding ASCII }
    if (-not (Test-Path (Join-Path $goldDir 'doc\report.txt'))) { Set-Content (Join-Path $goldDir 'doc\report.txt') 'report' -Encoding ASCII }
    $true
}
function Gold-Occupy([string]$code) {
    # 다른 프로그램이 자원(포트·파일)을 잡고 있는 상황: 숨은 PowerShell 을 하나 띄워 둔다
    Gold-Release
    $script:goldOcc = Start-Process "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -ArgumentList '-NoProfile', '-WindowStyle', 'Hidden', '-Command', $code -WindowStyle Hidden -PassThru
    Start-Sleep -Seconds 5
}
function Gold-Release {
    if ($script:goldOcc) { try { $script:goldOcc.Kill() } catch { }; Start-Sleep -Seconds 2; $script:goldOcc = $null }
}
function Gold-GitRepo {
    # 12/07: git 사례용 작은 저장소(커밋 하나)
    if (-not (Gold-Pkg 'git-2.47.0.2')) { return $false }
    $r = Join-Path $goldDir 'repo'
    if (-not (Test-Path (Join-Path $r '.git'))) {
        New-Item -ItemType Directory -Force -Path $r | Out-Null
        Set-Content (Join-Path $r 'a.txt') 'first' -Encoding ASCII
        $null = & 'C:\Tools\Git\cmd\git.exe' -C $r init 2>&1
        $null = & 'C:\Tools\Git\cmd\git.exe' -C $r add a.txt 2>&1
        $null = & 'C:\Tools\Git\cmd\git.exe' -C $r -c user.name=pca -c user.email=pca@example.com commit -m first 2>&1
    }
    Test-Path (Join-Path $r '.git')
}
function Gold-PyCopy {
    # 내장형 Python 은 python313._pth 가 있으면 PYTHONHOME 을 무시한다 -> 복사본에서 ._pth 를 빼서 일반 설치처럼
    $d = Join-Path $goldDir 'py'
    if (-not (Test-Path (Join-Path $d 'python.exe'))) {
        if (-not (Gold-Pkg 'python-3.13.6')) { return $null }
        New-Item -ItemType Directory -Force -Path $d | Out-Null
        Copy-Item 'C:\Tools\Python313\*' $d -Recurse -Force
        Get-ChildItem $d -Filter '*._pth' | Remove-Item -Force
        # 11/29: 표준 라이브러리 zip 이 exe 옆에 있으면 PYTHONHOME 과 상관없이 찾아져 증상이 안 남 -> 일반 설치처럼 Lib 폴더로 풀어 둠
        $z = Get-ChildItem $d -Filter 'python3*.zip' | Select-Object -First 1
        if ($z) { Expand-Archive -Path $z.FullName -DestinationPath (Join-Path $d 'Lib') -Force; Remove-Item $z.FullName -Force }
    }
    return (Join-Path $d 'python.exe')
}
$ifeoKey = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\PcaProbe.exe'
$wshKey = 'HKCU:\Software\Microsoft\Windows Script Host\Settings'
$inetKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings'
$hostsFile = "$env:SystemRoot\System32\drivers\etc\hosts"
$lpKey = 'HKLM:\SYSTEM\CurrentControlSet\Control\FileSystem'

# ---- 사례 정의 ----
# 설명 문구(culprit·did·fixed·silver)는 건호의 같은 id 사례를 그대로 따른다. based_on 으로 연결
$goldCases = [ordered]@{
    'PCL-001' = @{ symptom = 'launch_fail'; cause = 'E'; culprit = '_JAVA_OPTIONS 환경 변수(다른 프로그램·이전 설정이 남긴 힙 옵션)'
        did = '게임·런처가 켜지자마자 Java 오류로 종료된다. 런처의 메모리 설정을 바꿔도 같다.'; fixed = '환경 변수에서 _JAVA_OPTIONS 삭제 후 런처에서 메모리 지정'; silver = 'https://hopper.minecraft.net/help/env-vars/'
        prep = { Gold-Pkg 'jdk-21.0.9' }
        probe = { Invoke-Probe 'C:\Tools\Jdk21\bin\java.exe' '-version' }; ok = { param($r) $r.code -eq 0 }
        # 11/29: -Xms16g 는 VM 페이지 파일을 16GB 키워 노트북 디스크를 채움 -> 남은 힙 옵션끼리 어긋나 바로 실패하는 형태로
        inject = { Set-UserEnv '_JAVA_OPTIONS' '-Xms2g -Xmx1g' }; fix = { Set-UserEnv '_JAVA_OPTIONS' $null } }
    'PCL-002' = @{ symptom = 'launch_fail'; cause = 'E'; culprit = 'PYTHONHOME 환경 변수(이전 설치 경로를 가리킴)'
        did = 'Python을 새로 설치했는데 실행하자마자 치명 오류로 종료된다.'; fixed = 'PYTHONHOME·PYTHONPATH 삭제(사용자·시스템 변수 모두 확인)'; silver = 'https://bugs.python.org/issue (건호 PCL-002 와 같은 출처)'
        prep = { [bool](Gold-PyCopy) }
        probe = { Invoke-Probe (Join-Path $goldDir 'py\python.exe') '-c "import encodings; print(''PY_OK'')"' }; ok = { param($r) $r.code -eq 0 -and $r.out -match 'PY_OK' }
        inject = { Set-UserEnv 'PYTHONHOME' 'C:\Python39' }; fix = { Set-UserEnv 'PYTHONHOME' $null } }
    'PCL-003' = @{ symptom = 'launch_fail'; cause = 'E'; culprit = 'NODE_OPTIONS에 남은 --require (VS Code js-debug bootloader.js)'
        did = 'VS Code 디버거를 쓴 뒤 터미널에서 node·npm이 모두 모듈을 못 찾는다며 실패한다.'; fixed = 'NODE_OPTIONS에서 --require 항목 삭제 후 터미널·VS Code 재시작'; silver = 'https://github.com/microsoft/vscode-js-debug (건호 PCL-003 와 같은 출처)'
        prep = { Gold-Pkg 'node-22.6.0' }
        probe = { Invoke-Probe 'C:\Tools\Node22\node.exe' '-e "console.log(''NODE_OK'')"' }; ok = { param($r) $r.code -eq 0 -and $r.out -match 'NODE_OK' }
        inject = { Set-UserEnv 'NODE_OPTIONS' '--require "C:/Users/Public/AppData/Roaming/Code/User/workspaceStorage/0/ms-vscode.js-debug/bootloader.js"' }; fix = { Set-UserEnv 'NODE_OPTIONS' $null } }
    'PCL-004' = @{ symptom = 'launch_fail'; cause = 'E'; culprit = 'PATH에서 C:\Windows\System32 누락'
        did = 'npm start·테스트 도구가 cmd를 띄우지 못하고 바로 실패한다.'; fixed = 'PATH에 C:\Windows\System32 추가(또는 ComSpec 확인)'; silver = '건호 PCL-004 와 같은 출처'
        prep = { Gold-Pkg 'node-22.6.0' }
        probe = { Invoke-Probe 'C:\Tools\Node22\node.exe' ('-e "const c=require(''child_process'').spawn(''cmd'',[''/c'',''echo SPAWN_OK'']);c.on(''error'',e=>{console.log(''SPAWN_FAIL'',e.code,e.message);process.exit(3)});c.stdout.on(''data'',d=>process.stdout.write(d));c.on(''exit'',x=>process.exit(x))"') }
        ok = { param($r) $r.code -eq 0 -and $r.out -match 'SPAWN_OK' }
        inject = { $script:goldPath = (($env:PATH -split ';') | Where-Object { $_ -and $_.TrimEnd('\') -notmatch '\\System32$' -and $_ -notmatch '\\System32\\' }) -join ';' }
        fix = { $script:goldPath = $null } }
    'PCL-005' = @{ net = $true; symptom = 'network_fail'; cause = 'E'; culprit = 'Windows 수동 프록시 설정 잔존(VPN·프록시 도구가 남김)'
        did = '런처·게임이 서버에 접속하지 못한다. 브라우저도 일부 사이트가 안 열린다.'; fixed = 'Windows 설정 > 프록시 > 수동 프록시 끄기(필요하면 netsh winhttp reset proxy)'; silver = '건호 PCL-005 와 같은 출처'
        prep = { $true }
        probe = { Gold-Net 'https://example.com' }; ok = { param($r) $r.code -eq 0 -and $r.out -match 'NET_OK' }
        # 12/01: 첫 시도에서 레지스트리 값만 바꿨더니 끈 뒤에도 프록시가 남아(DefaultConnectionSettings) F 와 다음 사례(PCL-006)까지 막힘
        #        -> 넣고 뺄 때 WinINET 에 '설정 바뀜'을 알리고, 뺄 때는 저장된 연결 설정도 지운다(Windows 설정 앱에서 끄는 것과 같은 효과)
        inject = { Set-ItemProperty $inetKey -Name ProxyEnable -Value 1 -Type DWord; Set-ItemProperty $inetKey -Name ProxyServer -Value '127.0.0.1:9'; Refresh-Inet }
        fix = {
            Set-ItemProperty $inetKey -Name ProxyEnable -Value 0 -Type DWord; Remove-ItemProperty $inetKey -Name ProxyServer -ErrorAction SilentlyContinue
            Remove-ItemProperty (Join-Path $inetKey 'Connections') -Name DefaultConnectionSettings, SavedLegacySettings -ErrorAction SilentlyContinue
            $null = & netsh.exe winhttp reset proxy 2>&1
            Refresh-Inet } }
    'PCL-006' = @{ symptom = 'launch_fail'; cause = 'E'; culprit = 'Windows Script Host 비활성화(…\Windows Script Host\Settings\Enabled=0)'
        did = '설치 프로그램이나 로그인 스크립트가 WSH 비활성 메시지를 띄우고 멈춘다.'; fixed = 'HKCU·HKLM의 Settings\Enabled 값을 1로 하거나 삭제'; silver = '건호 PCL-006 와 같은 출처'
        prep = { New-Item -ItemType Directory -Force -Path $goldDir | Out-Null; Set-Content (Join-Path $goldDir 't.vbs') 'WScript.Echo "WSH_OK"' -Encoding ASCII; $true }
        probe = { Invoke-Probe "$env:SystemRoot\System32\cscript.exe" ('//nologo "' + (Join-Path $goldDir 't.vbs') + '"') }; ok = { param($r) $r.out -match 'WSH_OK' }
        inject = { New-Item -Path $wshKey -Force | Out-Null; Set-ItemProperty $wshKey -Name Enabled -Value 0 -Type DWord }
        fix = { Remove-ItemProperty $wshKey -Name Enabled -ErrorAction SilentlyContinue } }
    'PCL-007' = @{ symptom = 'app_crash'; cause = 'E'; culprit = 'Windows 긴 경로 미지원(LongPathsEnabled=0, 기본값)'; phases = @('I', 'F', 'I2')
        did = 'pip install이 파일을 못 찾는다는 오류로 실패한다.'; fixed = 'HKLM\SYSTEM\CurrentControlSet\Control\FileSystem\LongPathsEnabled=1'; silver = '건호 PCL-007 와 같은 출처'
        prep = { [bool](Gold-PyCopy) }
        probe = {
            $lp = Join-Path $goldDir ('lp\' + ('a' * 120) + '\' + ('b' * 120))
            Remove-Item (Join-Path $goldDir 'lp') -Recurse -Force -ErrorAction SilentlyContinue
            Invoke-Probe (Join-Path $goldDir 'py\python.exe') ("-c ""import os; p=r'$lp'; os.makedirs(p, exist_ok=True); open(os.path.join(p,'x.txt'),'w').write('x'); print('LONGPATH_OK', len(p))""") }
        ok = { param($r) $r.code -eq 0 -and $r.out -match 'LONGPATH_OK' }
        inject = { Set-ItemProperty $lpKey -Name LongPathsEnabled -Value 0 -Type DWord }; fix = { Set-ItemProperty $lpKey -Name LongPathsEnabled -Value 1 -Type DWord } }
    'PCL-008' = @{ net = $true; symptom = 'network_fail'; cause = 'E'; culprit = 'hosts 파일의 리디렉션 항목(다른 프로그램·광고 차단·악성코드가 추가)'
        did = '런처 로그인이 계속 실패한다.'; fixed = 'hosts에서 해당 도메인 줄 삭제 후 DNS 캐시 비우기'; silver = '건호 PCL-008 와 같은 출처'
        prep = { $true }
        probe = { Gold-Net 'https://example.com' }; ok = { param($r) $r.code -eq 0 -and $r.out -match 'NET_OK' }
        inject = { Add-Content -Path $hostsFile -Value "`r`n127.0.0.1 example.com # pca-gold" -Encoding ASCII; $null = & ipconfig.exe /flushdns }
        fix = { $h = @(Get-Content $hostsFile | Where-Object { $_ -notmatch 'pca-gold' }); Set-Content $hostsFile $h -Encoding ASCII; $null = & ipconfig.exe /flushdns } }
    'PCL-009' = @{ symptom = 'launch_fail'; cause = 'E'; culprit = 'Image File Execution Options의 Debugger 값(잘못된 디버거 경로)'
        did = '특정 프로그램만 아무리 눌러도 실행되지 않는다.'; fixed = 'IFEO\<exe> 키의 Debugger 값 삭제'; silver = '건호 PCL-009 와 같은 출처'
        prep = { New-Item -ItemType Directory -Force -Path $goldDir | Out-Null; Copy-Item "$env:SystemRoot\System32\whoami.exe" (Join-Path $goldDir 'PcaProbe.exe') -Force; $true }
        probe = { Invoke-Probe (Join-Path $goldDir 'PcaProbe.exe') '' }; ok = { param($r) $r.code -eq 0 }
        inject = { New-Item -Path $ifeoKey -Force | Out-Null; Set-ItemProperty $ifeoKey -Name Debugger -Value 'C:\Program Files\OldDebugger\dbg.exe' }
        fix = { Remove-Item $ifeoKey -Recurse -Force -ErrorAction SilentlyContinue } }
    'PCS-032' = @{ symptom = 'app_crash'; cause = 'M3'; culprit = 'Windows Defender 제어된 폴더 액세스(CFA)'
        did = '문서 폴더에 세이브 파일을 쓰는 앱을 CFA를 켠 상태로 실행했다. 오류 창 없이 저장만 실패했다.'; fixed = 'Windows 보안 > 랜섬웨어 방지 > 제어된 폴더 액세스를 통해 앱 허용(또는 CFA 끄기)'
        silver = 'https://forums.ageofempires.com/t/unable-to-save-delete-saved-games-or-change-settings-when-windows-10-controlled-folder-access-is-enabled-for-documents-folder/179653'
        prep = {
            New-Item -ItemType Directory -Force -Path $goldDir | Out-Null
            $exe = Join-Path $goldDir 'SaveDummy.exe'
            if (-not (Test-Path $exe)) {
                $src = Join-Path $goldDir 'SaveDummy.cs'
                Set-Content $src 'using System; using System.IO; class P { static int Main() { try { string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PcaSave"); Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(d, "save.dat"), DateTime.Now.ToString("o")); Console.WriteLine("SAVE_OK"); return 0; } catch (Exception e) { Console.WriteLine("SAVE_FAIL " + e.GetType().Name + ": " + e.Message); return 1; } } }' -Encoding ASCII
                $null = & "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /out:$exe $src 2>&1
            }
            Test-Path $exe }
        probe = { Invoke-Probe (Join-Path $goldDir 'SaveDummy.exe') '' }; ok = { param($r) $r.code -eq 0 -and $r.out -match 'SAVE_OK' }
        inject = { Set-MpPreference -EnableControlledFolderAccess Enabled -ErrorAction SilentlyContinue }
        fix = { Add-MpPreference -ControlledFolderAccessAllowedApplications (Join-Path $goldDir 'SaveDummy.exe') -ErrorAction SilentlyContinue }
        cleanup = { Set-MpPreference -EnableControlledFolderAccess Disabled -ErrorAction SilentlyContinue; Remove-MpPreference -ControlledFolderAccessAllowedApplications (Join-Path $goldDir 'SaveDummy.exe') -ErrorAction SilentlyContinue } }
    # ---- 12/02 추가: 건호 사례에 없는 종류(own = 건호 사례를 따른 것이 아님) ----
    # 남은 설정·환경 변수 간섭(E)
    'VM-ENV-01' = @{ own = $true; net = $true; symptom = 'network_fail'; cause = 'E'; culprit = 'HTTPS_PROXY 환경 변수 잔존(프록시·VPN·개발 도구가 남김)'
        did = 'Python으로 만든 도구가 서버에 접속하지 못한다. 브라우저는 된다.'; fixed = '환경 변수에서 HTTPS_PROXY(·HTTP_PROXY) 삭제'; silver = 'https://docs.python.org/3/library/urllib.request.html#urllib.request.getproxies'
        prep = { Gold-Files; [bool](Gold-PyCopy) }
        probe = { Invoke-Probe (Join-Path $goldDir 'py\python.exe') ('"' + (Join-Path $goldDir 'net.py') + '"') }; ok = { param($r) $r.code -eq 0 -and $r.out -match 'NET_OK' }
        inject = { Set-UserEnv 'HTTPS_PROXY' 'http://127.0.0.1:9' }; fix = { Set-UserEnv 'HTTPS_PROXY' $null } }
    'VM-ENV-02' = @{ own = $true; net = $true; symptom = 'network_fail'; cause = 'E'; culprit = 'GIT_SSL_CAINFO 환경 변수가 지워진 인증서 파일을 가리킴(예전 회사·학교 인증서 설정 잔존)'
        did = 'git clone·fetch 가 인증서 오류로 실패한다. 다른 PC에서는 된다.'; fixed = '환경 변수에서 GIT_SSL_CAINFO 삭제(또는 있는 인증서 파일로 고치기)'; silver = 'https://git-scm.com/docs/git-config#Documentation/git-config.txt-httpsslCAInfo'
        prep = { Gold-Pkg 'git-2.47.0.2' }
        probe = { Invoke-Probe 'C:\Tools\Git\cmd\git.exe' 'ls-remote https://github.com/octocat/Hello-World HEAD' 60 }; ok = { param($r) $r.code -eq 0 -and $r.out -match 'HEAD' }
        inject = { Set-UserEnv 'GIT_SSL_CAINFO' 'C:\ProgramData\OldCorp\certs\corp-ca.pem' }; fix = { Set-UserEnv 'GIT_SSL_CAINFO' $null } }
    'VM-ENV-03' = @{ own = $true; symptom = 'app_crash'; cause = 'E'; culprit = 'PYTHONPATH 가 같은 이름의 모듈(json.py)이 있는 폴더를 가리킴'
        did = 'Python 프로그램이 실행하자마자 json 모듈 오류로 멈춘다.'; fixed = 'PYTHONPATH 삭제(또는 그 폴더의 json.py 이름 바꾸기)'; silver = 'https://docs.python.org/3/using/cmdline.html#envvar-PYTHONPATH'
        prep = { Gold-Files; [bool](Gold-PyCopy) }
        probe = { Invoke-Probe (Join-Path $goldDir 'py\python.exe') '-c "import json; print(''PY_OK'', json.dumps({''a'': 1}))"' }; ok = { param($r) $r.code -eq 0 -and $r.out -match 'PY_OK' }
        inject = { Set-UserEnv 'PYTHONPATH' (Join-Path $goldDir 'shadow') }; fix = { Set-UserEnv 'PYTHONPATH' $null } }
    'VM-ENV-04' = @{ own = $true; symptom = 'launch_fail'; cause = 'E'; culprit = 'PATHEXT 에서 .EXE 누락(설치 프로그램·스크립트가 덮어씀)'
        did = '명령 프롬프트에서 whoami·ping 같은 명령을 치면 "내부 또는 외부 명령이 아닙니다"가 나온다.'; fixed = 'PATHEXT 를 기본값(.COM;.EXE;.BAT;.CMD;...)으로 되돌리기'; silver = 'https://learn.microsoft.com/windows-server/administration/windows-commands/start'
        prep = { $true }
        probe = { Invoke-Probe "$env:SystemRoot\System32\cmd.exe" '/c whoami' }; ok = { param($r) $r.code -eq 0 }
        inject = { Set-UserEnv 'PATHEXT' '.BAT;.CMD' }; fix = { [Environment]::SetEnvironmentVariable('PATHEXT', $null, 'User'); $script:goldEnv.Remove('PATHEXT'); $script:goldEnvDel = @($script:goldEnvDel | Where-Object { $_ -ne 'PATHEXT' }) } }
    'VM-ENV-05' = @{ own = $true; symptom = 'app_crash'; cause = 'E'; culprit = 'TEMP·TMP 환경 변수가 없는 폴더를 가리킴(정리 프로그램이 폴더를 지움·이전 설정 잔존)'
        did = '설치 프로그램·앱이 임시 파일을 만들지 못한다며 실패한다.'; fixed = 'TEMP·TMP 를 %USERPROFILE%\AppData\Local\Temp 로 되돌리기'; silver = 'https://learn.microsoft.com/windows/win32/api/fileapi/nf-fileapi-gettemppathw'
        prep = { $true }
        # 12/02: PowerShell 의 GetTempFileName 으로는 증상이 안 났음(I 단계에서 3/3 정상) -> 설치 프로그램처럼 cmd 가 %TEMP% 에 파일을 쓰게
        probe = { Invoke-Probe "$env:SystemRoot\System32\cmd.exe" '/c echo x>%TEMP%\pca-tmp.txt&&echo TMP_OK' }
        ok = { param($r) $r.code -eq 0 -and $r.out -match 'TMP_OK' }
        inject = { Set-UserEnv 'TEMP' 'C:\Users\Public\OldTemp\gone'; Set-UserEnv 'TMP' 'C:\Users\Public\OldTemp\gone' }
        fix = { Set-UserEnv 'TEMP' $env:TEMP; Set-UserEnv 'TMP' $env:TMP } }
    # 프로그램끼리 충돌(자원 다툼)
    'VM-CONF-01' = @{ own = $true; symptom = 'launch_fail'; cause = 'resource_conflict'; culprit = '다른 프로그램이 같은 포트(8080)를 이미 사용'
        did = '개발 서버(node)를 켜면 EADDRINUSE 로 바로 꺼진다.'; fixed = '포트를 잡은 프로그램 끄기(또는 다른 포트로 바꾸기)'; silver = 'https://nodejs.org/api/errors.html#common-system-errors'
        prep = { Gold-Files; Gold-Pkg 'node-22.6.0' }
        probe = { Invoke-Probe 'C:\Tools\Node22\node.exe' ('"' + (Join-Path $goldDir 'port.js') + '"') }; ok = { param($r) $r.code -eq 0 -and $r.out -match 'PORT_OK' }
        # 12/02: IPv4(0.0.0.0)만 잡았더니 node 는 IPv6(::)로 열려 충돌이 안 났음(I 단계 3/3 정상) -> IPv4·IPv6 둘 다 잡는 듀얼 모드로
        inject = { Gold-Occupy '$l = [Net.Sockets.TcpListener]::Create(8080); $l.Start(); Start-Sleep -Seconds 3600' }; fix = { Gold-Release } }
    'VM-CONF-02' = @{ own = $true; symptom = 'app_crash'; cause = 'resource_conflict'; culprit = '다른 프로그램이 파일을 독점으로 열어 둠(동기화·백업·편집 프로그램)'
        did = '문서를 저장하면 "다른 프로세스가 파일을 사용 중"이라며 실패한다.'; fixed = '그 파일을 잡은 프로그램 끄기'; silver = 'https://learn.microsoft.com/windows/win32/debug/system-error-codes--0-499-'
        prep = { Gold-Files; [bool](Gold-PyCopy) }
        probe = { Invoke-Probe (Join-Path $goldDir 'py\python.exe') ('"' + (Join-Path $goldDir 'save.py') + '" "' + (Join-Path $goldDir 'doc\report.txt') + '"') }; ok = { param($r) $r.code -eq 0 -and $r.out -match 'SAVE_OK' }
        inject = { Gold-Occupy ("`$f = [IO.File]::Open('" + (Join-Path $goldDir 'doc\report.txt') + "', 'OpenOrCreate', 'ReadWrite', 'None'); Start-Sleep -Seconds 3600") }; fix = { Gold-Release } }
    'VM-CONF-03' = @{ own = $true; net = $true; symptom = 'network_fail'; cause = 'security_block'; culprit = '방화벽(보안 프로그램)의 나가는 연결 차단 규칙이 이 앱을 막음'
        did = '이 앱만 서버에 접속하지 못한다. 같은 PC의 브라우저·다른 앱은 된다.'; fixed = '방화벽·보안 프로그램에서 그 앱 허용(차단 규칙 삭제)'; silver = 'https://learn.microsoft.com/windows/security/operating-system-security/network-security/windows-firewall/rules'
        prep = { Gold-Files; [bool](Gold-PyCopy) }
        probe = { Invoke-Probe (Join-Path $goldDir 'py\python.exe') ('"' + (Join-Path $goldDir 'net.py') + '"') }; ok = { param($r) $r.code -eq 0 -and $r.out -match 'NET_OK' }
        inject = { New-NetFirewallRule -DisplayName 'pca-gold-block' -Direction Outbound -Program (Join-Path $goldDir 'py\python.exe') -Action Block | Out-Null }
        fix = { Remove-NetFirewallRule -DisplayName 'pca-gold-block' -ErrorAction SilentlyContinue } }
    # 권한
    'VM-PERM-01' = @{ own = $true; symptom = 'app_crash'; cause = 'permission'; culprit = '폴더에 쓰기 거부 권한(Everyone 거부)이 걸림(보안 도구·잘못된 권한 정리)'
        did = '특정 폴더에만 저장이 안 된다. 관리자 권한으로 해도 같다.'; fixed = '폴더 속성 > 보안에서 거부 항목 삭제'; silver = 'https://learn.microsoft.com/windows-server/administration/windows-commands/icacls'
        prep = { Gold-Files; [bool](Gold-PyCopy) }
        probe = { Invoke-Probe (Join-Path $goldDir 'py\python.exe') ('"' + (Join-Path $goldDir 'save.py') + '" "' + (Join-Path $goldDir 'docs\save.txt') + '"') }; ok = { param($r) $r.code -eq 0 -and $r.out -match 'SAVE_OK' }
        inject = { $null = & icacls.exe (Join-Path $goldDir 'docs') /deny '*S-1-1-0:(OI)(CI)(W)' 2>&1 }; fix = { $null = & icacls.exe (Join-Path $goldDir 'docs') /remove:d '*S-1-1-0' 2>&1 } }
    'VM-PERM-02' = @{ own = $true; symptom = 'app_crash'; cause = 'permission'; culprit = '설정 파일에 읽기 전용 속성이 걸림(백업·복사 과정에서)'
        did = '프로그램 설정을 바꿔도 저장이 안 되고 오류가 난다.'; fixed = '파일 속성에서 읽기 전용 해제'; silver = 'https://learn.microsoft.com/windows-server/administration/windows-commands/attrib'
        prep = { Gold-Files; [bool](Gold-PyCopy) }
        probe = { Invoke-Probe (Join-Path $goldDir 'py\python.exe') ('"' + (Join-Path $goldDir 'save.py') + '" "' + (Join-Path $goldDir 'conf\settings.json') + '"') }; ok = { param($r) $r.code -eq 0 -and $r.out -match 'SAVE_OK' }
        inject = { Set-ItemProperty (Join-Path $goldDir 'conf\settings.json') -Name IsReadOnly -Value $true }; fix = { Set-ItemProperty (Join-Path $goldDir 'conf\settings.json') -Name IsReadOnly -Value $false } }
    # ---- 12/07 추가: 보안 정책·시스템 상태·남은 흔적 (own) ----
    'VM-SEC-01' = @{ own = $true; symptom = 'launch_fail'; cause = 'security_block'; culprit = '인터넷에서 받은 파일 표시(Zone.Identifier, MOTW) + 실행 정책 RemoteSigned'
        did = '받은 PowerShell 스크립트를 실행하면 "디지털 서명되지 않았다"며 실행되지 않는다. 직접 만든 스크립트는 된다.'; fixed = '파일 속성에서 차단 해제(Unblock-File)'; silver = 'https://learn.microsoft.com/powershell/module/microsoft.powershell.core/about/about_execution_policies'
        prep = { Gold-Files; New-Item -ItemType Directory -Force -Path (Join-Path $goldDir 'dl') | Out-Null; Set-Content (Join-Path $goldDir 'dl\setup-check.ps1') "'PS_OK'" -Encoding ASCII; $true }
        probe = { Invoke-Probe "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" ('-NoProfile -ExecutionPolicy RemoteSigned -File "' + (Join-Path $goldDir 'dl\setup-check.ps1') + '"') }
        ok = { param($r) $r.code -eq 0 -and $r.out -match 'PS_OK' }
        inject = { Set-Content -Path (Join-Path $goldDir 'dl\setup-check.ps1') -Stream Zone.Identifier -Value "[ZoneTransfer]`r`nZoneId=3`r`nHostUrl=https://example.com/setup-check.ps1" }
        fix = { Unblock-File -Path (Join-Path $goldDir 'dl\setup-check.ps1') -ErrorAction SilentlyContinue } }
    'VM-SEC-02' = @{ own = $true; symptom = 'launch_fail'; cause = 'security_block'; culprit = 'PowerShell 실행 정책이 Restricted(보안 도구·정리 스크립트가 바꿔 둠)'
        did = '모든 PowerShell 스크립트(.ps1)가 "이 시스템에서 스크립트를 실행할 수 없다"며 실행되지 않는다.'; fixed = 'Set-ExecutionPolicy RemoteSigned -Scope CurrentUser'; silver = 'https://learn.microsoft.com/powershell/module/microsoft.powershell.security/set-executionpolicy'
        prep = { Gold-Files; New-Item -ItemType Directory -Force -Path (Join-Path $goldDir 'dl') | Out-Null; Set-Content (Join-Path $goldDir 'dl\mine.ps1') "'PS_OK'" -Encoding ASCII; $true }
        # 이 시험 스크립트는 -ExecutionPolicy Bypass 로 돌아 자식에게 PSExecutionPolicyPreference 가 넘어감 -> 프로브에서는 지워 실제 사용자 설정을 따르게
        probe = { $script:goldEnvDel += 'PSExecutionPolicyPreference'; $r = Invoke-Probe "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" ('-NoProfile -File "' + (Join-Path $goldDir 'dl\mine.ps1') + '"'); $script:goldEnvDel = @($script:goldEnvDel | Where-Object { $_ -ne 'PSExecutionPolicyPreference' }); $r }
        ok = { param($r) $r.code -eq 0 -and $r.out -match 'PS_OK' }
        inject = { Set-ExecutionPolicy -ExecutionPolicy Restricted -Scope CurrentUser -Force -ErrorAction SilentlyContinue }
        fix = { Set-ExecutionPolicy -ExecutionPolicy RemoteSigned -Scope CurrentUser -Force -ErrorAction SilentlyContinue } }
    'VM-SEC-03' = @{ own = $true; symptom = 'launch_fail'; cause = 'security_block'; culprit = '소프트웨어 제한 정책(SRP) 경로 규칙이 그 폴더의 프로그램을 막음(회사·보안 도구 정책 잔존)'
        did = '특정 폴더에 둔 프로그램만 "그룹 정책에 의해 차단되었습니다"라며 실행되지 않는다.'; fixed = '소프트웨어 제한 정책에서 그 경로 규칙 삭제'; silver = 'https://learn.microsoft.com/windows-server/identity/software-restriction-policies/software-restriction-policies'
        prep = { New-Item -ItemType Directory -Force -Path (Join-Path $goldDir 'blocked') | Out-Null; Copy-Item "$env:SystemRoot\System32\whoami.exe" (Join-Path $goldDir 'blocked\PcaTool.exe') -Force; $true }
        probe = { Invoke-Probe (Join-Path $goldDir 'blocked\PcaTool.exe') '' }; ok = { param($r) $r.code -eq 0 }
        inject = {
            $k = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\Safer\CodeIdentifiers'
            New-Item -Path $k -Force | Out-Null
            Set-ItemProperty $k -Name DefaultLevel -Value 0x40000 -Type DWord; Set-ItemProperty $k -Name PolicyScope -Value 0 -Type DWord; Set-ItemProperty $k -Name TransparentEnabled -Value 1 -Type DWord
            Set-ItemProperty $k -Name ExecutableTypes -Value @('EXE', 'BAT', 'CMD', 'COM') -Type MultiString
            $r = "$k\0\Paths\{7c2a1d5e-3b4f-4c6d-9e8a-pca0gold0001}"
            New-Item -Path $r -Force | Out-Null
            Set-ItemProperty $r -Name ItemData -Value (Join-Path $goldDir 'blocked'); Set-ItemProperty $r -Name SaferFlags -Value 0 -Type DWord }
        fix = { Remove-Item 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\Safer\CodeIdentifiers\0\Paths\{7c2a1d5e-3b4f-4c6d-9e8a-pca0gold0001}' -Recurse -Force -ErrorAction SilentlyContinue } }
    'VM-SYS-01' = @{ own = $true; net = $true; symptom = 'network_fail'; cause = 'system_state'; culprit = 'PC 시계가 크게 틀어짐(배터리 방전·시간 동기화 꺼짐) -> 인증서 기간 검사 실패'
        did = '여러 앱이 동시에 서버 연결(HTTPS)에 실패하고 인증서 오류가 난다.'; fixed = 'Windows 시간 동기화 켜고 지금 동기화(시계 맞추기)'; silver = 'https://learn.microsoft.com/windows-server/networking/windows-time-service/windows-time-service-top'
        prep = { Gold-Files; [bool](Gold-PyCopy) }
        probe = { Invoke-Probe (Join-Path $goldDir 'py\python.exe') ('"' + (Join-Path $goldDir 'net.py') + '"') }; ok = { param($r) $r.code -eq 0 -and $r.out -match 'NET_OK' }
        inject = { Stop-Service w32time -Force -ErrorAction SilentlyContinue; $script:clockShift = 3 * 365; Set-Date -Date (Get-Date).AddDays($script:clockShift) | Out-Null }
        fix = { if ($script:clockShift) { Set-Date -Date (Get-Date).AddDays(-$script:clockShift) | Out-Null; $script:clockShift = 0 }; Start-Service w32time -ErrorAction SilentlyContinue } }
    'VM-SYS-02' = @{ own = $true; symptom = 'app_crash'; cause = 'E'; culprit = '문서 폴더 위치(User Shell Folders\Personal)가 없는 폴더를 가리킴(OneDrive 백업을 끈 뒤 남은 경로)'
        did = '앱이 문서 폴더에 저장하지 못한다. 탐색기의 문서 바로 가기도 열리지 않는다.'; fixed = '문서 폴더 속성 > 위치 > 기본값 복원'; silver = 'https://learn.microsoft.com/windows/win32/shell/knownfolderid'
        prep = { $script:docOrig = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders').Personal; [bool]$script:docOrig }
        probe = { Invoke-Probe "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" '-NoProfile -Command "$d = [Environment]::GetFolderPath(''MyDocuments''); if (-not $d) { ''DOC_FAIL 문서 폴더를 찾지 못함''; exit 3 }; try { New-Item -ItemType Directory -Force -Path (Join-Path $d ''PcaSave'') -ErrorAction Stop | Out-Null; Set-Content (Join-Path $d ''PcaSave\s.txt'') ''x'' -ErrorAction Stop; ''DOC_OK '' + $d } catch { ''DOC_FAIL '' + $_.Exception.Message; exit 3 }"' }
        ok = { param($r) $r.code -eq 0 -and $r.out -match 'DOC_OK' }
        inject = { New-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders' -Name Personal -Value '%USERPROFILE%\OneDrive\Documents_backup_off' -PropertyType ExpandString -Force | Out-Null }
        fix = { if ($script:docOrig) { New-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders' -Name Personal -Value $script:docOrig -PropertyType ExpandString -Force | Out-Null } } }
    'VM-SYS-03' = @{ own = $true; symptom = 'app_crash'; cause = 'system_state'; culprit = '인쇄 스풀러 서비스가 꺼져 있음(최적화 도구·보안 권고로 꺼 둠)'
        did = '인쇄·PDF로 저장을 누르면 프린터가 없다거나 오류가 난다.'; fixed = '서비스에서 Print Spooler 를 자동·시작으로'; silver = 'https://learn.microsoft.com/powershell/module/printmanagement/get-printer'
        prep = { $true }
        probe = { Invoke-Probe "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" '-NoProfile -Command "try { $p = @(Get-Printer -ErrorAction Stop); ''PRN_OK '' + $p.Count } catch { ''PRN_FAIL '' + $_.Exception.Message; exit 3 }"' }
        ok = { param($r) $r.code -eq 0 -and $r.out -match 'PRN_OK' }
        inject = { Stop-Service Spooler -Force -ErrorAction SilentlyContinue; Set-Service Spooler -StartupType Disabled -ErrorAction SilentlyContinue }
        fix = { Set-Service Spooler -StartupType Automatic -ErrorAction SilentlyContinue; Start-Service Spooler -ErrorAction SilentlyContinue; Start-Sleep -Seconds 3 } }
    'VM-STATE-01' = @{ own = $true; symptom = 'app_crash'; cause = 'stale_state'; culprit = '꺼진 git(또는 편집기·백업 도구)이 남긴 .git\index.lock'
        did = 'git add·commit 이 "Another git process seems to be running"이라며 실패한다. 실행 중인 git 은 없다.'; fixed = '.git\index.lock 삭제'; silver = 'https://git-scm.com/docs/gitrepository-layout'
        prep = { Gold-GitRepo }
        probe = { Set-Content (Join-Path $goldDir 'repo\a.txt') (Get-Date -Format o) -Encoding ASCII; Invoke-Probe 'C:\Tools\Git\cmd\git.exe' ('-C "' + (Join-Path $goldDir 'repo') + '" add a.txt') }
        ok = { param($r) $r.code -eq 0 }
        inject = { Set-Content (Join-Path $goldDir 'repo\.git\index.lock') '' -Encoding ASCII }
        fix = { Remove-Item (Join-Path $goldDir 'repo\.git\index.lock') -Force -ErrorAction SilentlyContinue } }
    'VM-STATE-02' = @{ own = $true; symptom = 'launch_fail'; cause = 'corrupt_config'; culprit = '사용자 .gitconfig 가 깨짐(편집 중 저장 실패·도구가 잘못 씀)'
        did = 'git 명령이 전부 "bad config line 1"이라며 바로 실패한다.'; fixed = '%USERPROFILE%\.gitconfig 의 잘못된 줄 고치기(또는 파일 다시 만들기)'; silver = 'https://git-scm.com/docs/git-config#_configuration_file'
        prep = { Gold-GitRepo }
        probe = { Invoke-Probe 'C:\Tools\Git\cmd\git.exe' ('-C "' + (Join-Path $goldDir 'repo') + '" status --short') }
        ok = { param($r) $r.code -eq 0 }
        inject = { $g = Join-Path $env:USERPROFILE '.gitconfig'; if ((Test-Path $g) -and -not (Test-Path "$g.pca-bak")) { Copy-Item $g "$g.pca-bak" -Force }; Set-Content $g "[user`r`n`tname = pca`r`n[core" -Encoding ASCII }
        fix = { $g = Join-Path $env:USERPROFILE '.gitconfig'; if (Test-Path "$g.pca-bak") { Move-Item "$g.pca-bak" $g -Force } else { Remove-Item $g -Force -ErrorAction SilentlyContinue } } }
    # ---- 12/07 추가: Windows 를 업데이트하지 않아 다른 프로그램이 실패 (원리 재현, own) ----
    'VM-UPD-01' = @{ own = $true; net = $true; symptom = 'network_fail'; cause = 'outdated_system'; culprit = '루트 인증서가 갱신되지 않음(Windows 루트 인증서 자동 업데이트가 꺼져 새 인증 기관 ISRG Root X1 이 없음)'
        did = '어떤 사이트(Let''s Encrypt 인증서)에만 프로그램들이 "신뢰 관계를 설정할 수 없다"며 연결하지 못한다. 다른 사이트는 된다.'; fixed = 'Windows 업데이트(루트 인증서 업데이트) 켜고 받기 - 시험에서는 빠진 루트 인증서를 다시 넣음'; silver = 'https://learn.microsoft.com/troubleshoot/windows-server/certificates-and-public-key-infrastructure-pki/rootcertificateupdate-component'
        prep = { New-Item -ItemType Directory -Force -Path $goldDir | Out-Null; $true }
        probe = { Invoke-Probe "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" '-NoProfile -Command "try { $r = Invoke-WebRequest -UseBasicParsing -TimeoutSec 20 ''https://valid-isrgrootx1.letsencrypt.org/''; ''NET_OK '' + $r.StatusCode } catch { if ($_.Exception.Response) { ''NET_OK http '' + [int]$_.Exception.Response.StatusCode } else { ''NET_FAIL '' + $_.Exception.Message; exit 3 } }"' }
        ok = { param($r) $r.code -eq 0 -and $r.out -match 'NET_OK' }
        inject = {
            $k = 'HKLM:\SOFTWARE\Policies\Microsoft\SystemCertificates\AuthRoot'
            New-Item -Path $k -Force | Out-Null; Set-ItemProperty $k -Name DisableRootAutoUpdate -Value 1 -Type DWord
            $tp = 'CABD2A79A1076A31F21D253635CB039D4329A5E8'   # ISRG Root X1
            foreach ($st in 'Root', 'AuthRoot') {
                $c = Get-Item "Cert:\LocalMachine\$st\$tp" -ErrorAction SilentlyContinue
                if ($c) { Export-Certificate -Cert $c -FilePath (Join-Path $goldDir "isrg-$st.cer") -Force | Out-Null; Remove-Item "Cert:\LocalMachine\$st\$tp" -Force -ErrorAction SilentlyContinue }
            } }
        fix = {
            Remove-ItemProperty 'HKLM:\SOFTWARE\Policies\Microsoft\SystemCertificates\AuthRoot' -Name DisableRootAutoUpdate -ErrorAction SilentlyContinue
            foreach ($st in 'Root', 'AuthRoot') { $f = Join-Path $goldDir "isrg-$st.cer"; if (Test-Path $f) { Import-Certificate -FilePath $f -CertStoreLocation "Cert:\LocalMachine\$st" | Out-Null; Remove-Item $f -Force } } } }
    'VM-UPD-02' = @{ own = $true; net = $true; symptom = 'network_fail'; cause = 'outdated_system'; culprit = '업데이트되지 않은 .NET 의 옛 TLS 기본값(SystemDefaultTlsVersions·SchUseStrongCrypto 없음 -> TLS 1.0 만 씀)'
        did = '.NET 으로 만든 옛 프로그램(PowerShell 5.1 등)만 "SSL/TLS 보안 채널을 만들 수 없다"며 서버 연결에 실패한다. 브라우저는 된다.'; fixed = 'Windows 업데이트(.NET TLS 업데이트) 설치 - 또는 SystemDefaultTlsVersions·SchUseStrongCrypto = 1'; silver = 'https://learn.microsoft.com/dotnet/framework/network-programming/tls'
        prep = { New-Item -ItemType Directory -Force -Path $goldDir | Out-Null; $true }
        probe = { Invoke-Probe "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" '-NoProfile -Command "try { $r = Invoke-WebRequest -UseBasicParsing -TimeoutSec 20 ''https://github.com/''; ''NET_OK '' + $r.StatusCode } catch { if ($_.Exception.Response) { ''NET_OK http '' + [int]$_.Exception.Response.StatusCode } else { ''NET_FAIL '' + $_.Exception.Message; exit 3 } }"' }
        ok = { param($r) $r.code -eq 0 -and $r.out -match 'NET_OK' }
        inject = {
            $bak = Join-Path $goldDir 'nettls-bak.json'
            $keys = 'HKLM:\SOFTWARE\Microsoft\.NETFramework\v4.0.30319', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\.NETFramework\v4.0.30319'
            if (-not (Test-Path $bak)) {
                $old = @(); foreach ($k in $keys) { $p = Get-ItemProperty $k -ErrorAction SilentlyContinue; $old += [ordered]@{ key = $k; sdt = $p.SystemDefaultTlsVersions; strong = $p.SchUseStrongCrypto } }
                ConvertTo-Json -InputObject $old -Depth 3 | Set-Content $bak -Encoding UTF8 }
            foreach ($k in $keys) { if (Test-Path $k) { Set-ItemProperty $k -Name SystemDefaultTlsVersions -Value 0 -Type DWord; Set-ItemProperty $k -Name SchUseStrongCrypto -Value 0 -Type DWord } } }
        fix = {
            $bak = Join-Path $goldDir 'nettls-bak.json'
            if (Test-Path $bak) {
                foreach ($o in @(Get-Content $bak -Raw -Encoding UTF8 | ConvertFrom-Json)) {
                    if (-not (Test-Path $o.key)) { continue }
                    if ($null -eq $o.sdt) { Remove-ItemProperty $o.key -Name SystemDefaultTlsVersions -ErrorAction SilentlyContinue } else { Set-ItemProperty $o.key -Name SystemDefaultTlsVersions -Value ([int]$o.sdt) -Type DWord }
                    if ($null -eq $o.strong) { Remove-ItemProperty $o.key -Name SchUseStrongCrypto -ErrorAction SilentlyContinue } else { Set-ItemProperty $o.key -Name SchUseStrongCrypto -Value ([int]$o.strong) -Type DWord } }
                Remove-Item $bak -Force } } }
    # 실제 프로그램 버그(공개 이슈): 원인 = 버그 판, C = 고친 판으로 같은 작업, I = 버그 판, F = 고친 판으로 업데이트
    'VM-BUG-PY' = @{ type = 'bug'; real = 'real-python-setlocale'; fixedId = 'fixed-python-setlocale' }
    # 12/01: 꺼진 git 이 설정 잠금 파일(.gitconfig.lock 등)을 남겨 다음 실행이 크래시 대신 오류 128 로 끝남 -> 실행마다 저장소·잠금 파일을 지우고 처음 상태로
    'VM-BUG-GIT' = @{ type = 'bug'; real = 'real-git-maintenance'; fixedId = 'fixed-git-maintenance'
        pre = { Remove-Item 'C:\Work\notes-repo' -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force -Path 'C:\Work\notes-repo' | Out-Null
                foreach ($lk in @("$env:USERPROFILE\.gitconfig.lock", "$env:USERPROFILE\.config\git\config.lock")) { Remove-Item $lk -Force -ErrorAction SilentlyContinue } } }
    'VM-BUG-AHK' = @{ type = 'bug'; real = 'real-ahk-alttab'; fixedId = 'fixed-ahk-alttab' }
    'VM-BUG-SQLITE' = @{ type = 'bug'; real = 'real-sqlite-explain'; fixedId = 'fixed-sqlite-explain' }
    # 넣은 문제(FaultLab, 평범한 이름): C = 그 프로그램 없이 같은 시간, I = 실행, F = 지우기
    'VM-FAULT-CRASH' = @{ type = 'fault'; fault = 'crash-start' }
    'VM-FAULT-HANG' = @{ type = 'fault'; fault = 'hang' }
    'VM-FAULT-CPU' = @{ type = 'fault'; fault = 'cpu-hog' }
}

function Run-Gold([string]$id, [string]$label) {
    $g = $goldCases[$id]
    if (-not $g) { Log "  골드 사례 '$id' 가 없음"; return 0 }
    New-Item -ItemType Directory -Force -Path $goldDir | Out-Null
    $cfg = Get-Content (Join-Path $share 'auto\bugs.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $type = if ($g.type) { $g.type } else { 'env' }
    $phases = if ($g.phases) { @($g.phases) } else { @('C', 'I', 'F') }
    $rec = [ordered]@{ id = $id; type = $type; based_on = $(if ($type -eq 'env' -and -not $g.own) { $id } else { '' }); run = $stamp; vm = $(if ($bankVm) { '은행6종' } else { '보안없음' })
        date = (Get-Date -Format 'yyyy-MM-dd'); repeat = $goldRepeat; phases = @(); meta = $null; gold = $false; note = '' }
    $pin = $null
    if ($type -eq 'bug') {
        $b = $cfg.bugs.($g.real)
        $rec.meta = [ordered]@{ symptom = 'app_crash'; cause_category = 'app_bug'; culprit = $b.culprit; what_user_did = $b.title; what_fixed_it = "업데이트: $($b.known_issue.product) $($b.known_issue.fixed_in)"; silver_source = $b.known_issue.source; bug = $g.real; fixed = $g.fixedId }
    } elseif ($type -eq 'fault') {
        $f = $cfg.faults.($g.fault)
        $pin = (@($cfg.aliases) | Get-Random)
        $rec.meta = [ordered]@{ symptom = $f.truth.symptom; cause_category = $f.truth.cause_category; culprit = "$($pin.exe).exe ($($pin.dir))"; what_user_did = $f.title; what_fixed_it = '그 프로그램 지우기'; silver_source = ''; fault = $g.fault }
    } else {
        $rec.meta = [ordered]@{ symptom = $g.symptom; cause_category = $g.cause; culprit = $g.culprit; what_user_did = $g.did; what_fixed_it = $g.fixed; silver_source = $g.silver }
        Log "  [골드 $id] 준비"
        $okPrep = & $g.prep
        if (-not (@($okPrep)[-1])) { Log "  [골드 $id] 준비 실패 - 건너뜀"; $rec.note = '준비 실패'; $rec | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $outDir "gold-$id.json") -Encoding UTF8; return 0 }
        & $g.fix   # 깨끗한 상태에서 시작
        if ($g.net) {
            # 12/01: 노트북이 이동 중(와이파이 바뀜)이면 VM 인터넷이 끊겨 대조(C)부터 실패함 -> 먼저 인터넷이 되는지 보고, 안 되면 건너뛰고 나중에 다시
            $netOk = $false
            for ($t = 0; $t -lt 3 -and -not $netOk; $t++) { $r0 = @(Gold-Net 'https://example.com')[-1]; $netOk = ($r0.code -eq 0); if (-not $netOk) { Start-Sleep -Seconds 30 } }
            if (-not $netOk) {
                Log "  [골드 $id] VM 인터넷이 안 됨 - 건너뜀(나중에 다시)"
                $rec.note = '인터넷 안 됨 - 건너뜀'
                $rec | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $outDir "gold-$id.json") -Encoding UTF8
                return 0
            }
        }
    }
    $nDumps = 0
    for ($pi = 0; $pi -lt $phases.Count; $pi++) {
        $ph = $phases[$pi]
        if ($pi -gt 0) { Log "  [골드 $id] 단계 사이 $gap 초(기록 창이 섞이지 않게)"; Start-Sleep -Seconds $gap }
        $expectOk = ($ph -eq 'C' -or $ph -eq 'F')
        $tP = Get-Date
        Log "  [골드 $id] $ph 단계 ($(if ($expectOk) { '정상이어야 함' } else { '증상이 나야 함' }))"
        if ($type -eq 'env') { if ($ph -eq 'I' -or $ph -eq 'I2') { & $g.inject } elseif ($ph -eq 'F') { & $g.fix } }
        if ($type -eq 'fault' -and $ph -eq 'F') {
            $dir = Join-Path $env:ProgramFiles ($pin.dir -replace '/', '\')
            Remove-Item $dir -Recurse -Force -ErrorAction SilentlyContinue
            Log "    조치: 지움 $dir"
        }
        $runs = @()
        for ($k = 1; $k -le $goldRepeat; $k++) {
            $r = $null
            if ($type -eq 'env') {
                $r0 = & $g.probe; $r0 = @($r0)[-1]
                $r = [pscustomobject]@{ ok = [bool](& $g.ok $r0); code = ('0x{0:x8}' -f [int]$r0.code); out = $r0.out }
            } elseif ($type -eq 'bug') {
                $bid = if ($ph -eq 'I') { $g.real } else { $g.fixedId }
                if ($g.pre) { & $g.pre }
                $c = Run-Bug $bid "$label-$ph$k"
                $r = [pscustomobject]@{ ok = -not ($c -lt -1); code = ('0x{0:x8}' -f [int]$c); out = $bid }
            } else {
                if ($ph -eq 'C') { Start-Sleep -Seconds 60; $r = [pscustomobject]@{ ok = $true; code = '0x00000000'; out = '그 프로그램 없음(60초 대기)' } }
                elseif ($ph -eq 'F') {
                    $exe = Join-Path (Join-Path $env:ProgramFiles ($pin.dir -replace '/', '\')) "$($pin.exe).exe"
                    $r = [pscustomobject]@{ ok = -not (Test-Path $exe); code = '0x00000000'; out = $(if (Test-Path $exe) { '아직 있음' } else { '실행할 파일 없음(지움)' }) }
                } else {
                    $script:pinAlias = $pin.exe; $script:faultTimeoutMin = 360   # 12/02: 첫 실행이 느려(.NET 설치 직후 100초 이상) 120초에 강제 종료돼 꺼짐이 안 잡힘
                    $info = Run-Fault $g.fault
                    $script:pinAlias = $null; $script:faultTimeoutMin = 0
                    $slow = $info -and (@('cpu', 'leak', 'disk') -contains $info.mode)
                    $prob = if ($slow) { [bool]$info.seen } else { $info -and $info.code -lt -1 }
                    $r = [pscustomobject]@{ ok = -not $prob; code = $(if ($info) { '0x{0:x8}' -f [int]$info.code } else { '' }); out = $(if ($slow) { "부하 표식 $(if ($info.seen) { '봄' } else { '못 봄' })" } else { '' }) }
                }
            }
            Log ("    {0}{1}: {2} 코드 {3} {4}" -f $ph, $k, $(if ($r.ok) { '정상' } else { '증상' }), $r.code, $r.out)
            $runs += $r
            Start-Sleep -Seconds 3
        }
        # 단계 끝: 사용자가 '이상해요/됐어요'를 누른 것처럼 수동 기록 -> 그 단계의 덤프
        Send-Hotkey
        $n = Collect-Dumps $tP "$label-$ph"
        $nDumps += $n
        $nOk = @($runs | Where-Object { $_.ok }).Count
        $pass = if ($expectOk) { $nOk -eq $goldRepeat } else { $nOk -eq 0 }
        $rec.phases += [pscustomobject]@{ phase = $ph; expect = $(if ($expectOk) { 'ok' } else { 'fail' }); ok = "$nOk/$goldRepeat"; fail = "$($goldRepeat - $nOk)/$goldRepeat"; pass = $pass; runs = $runs; dumps = @($script:lastDumps); started = $tP.ToString('o') }
        Log "  [골드 $id] $ph 단계 $(if ($pass) { '기대대로' } else { '기대와 다름' }) (정상 $nOk/$goldRepeat)"
    }
    # 끝나면 원래대로(다음 사례에 섞이지 않게)
    if ($type -eq 'env') { & $g.fix; if ($g.cleanup) { & $g.cleanup } }
    if ($id -eq 'PCL-007') { Set-ItemProperty $lpKey -Name LongPathsEnabled -Value 0 -Type DWord }
    $rec.gold = (@($rec.phases | Where-Object { -not $_.pass }).Count -eq 0)
    Log "  [골드 $id] 결과: $(if ($rec.gold) { '골드(C·I·F 모두 기대대로)' } else { '골드 아님 - 기대와 다른 단계 있음' })"
    $rec | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $outDir "gold-$id.json") -Encoding UTF8
    return $nDumps
}
