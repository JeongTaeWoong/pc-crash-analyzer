# VMware 가 Windows 자격 증명 관리자에 기억해 둔 VM 암호화 비밀번호를 찾아, 실제로 VM 이 열리는지 vmrun 으로 확인한 뒤
# host-autorun.ps1 이 쓰는 파일(이 노트북 계정만 풀 수 있는 DPAPI 암호화)로 저장한다. 비밀번호는 화면에 출력하지 않는다.
$ErrorActionPreference = 'Continue'
$vmx = 'C:\VMs\win11-test\win11-test.vmx'
$secFile = Join-Path $env:LOCALAPPDATA 'pca-vmware\vm-password.txt'
$vmrun = @("$env:ProgramFiles\VMware\VMware Workstation\vmrun.exe", "${env:ProgramFiles(x86)}\VMware\VMware Workstation\vmrun.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $vmrun) { Write-Host 'vmrun.exe 를 못 찾았어요.' -ForegroundColor Red; return }

Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public static class PcaCred {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct CREDENTIAL {
        public uint Flags; public uint Type; public string TargetName; public string Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize; public IntPtr CredentialBlob; public uint Persist;
        public uint AttributeCount; public IntPtr Attributes; public string TargetAlias; public string UserName;
    }
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CredEnumerateW(string filter, uint flags, out uint count, out IntPtr creds);
    [DllImport("advapi32.dll")]
    static extern void CredFree(IntPtr p);
    // 각 항목: { 대상 이름, 사용자 이름, 비밀번호 후보(UTF-16), 비밀번호 후보(UTF-8) }
    public static List<string[]> All() {
        var r = new List<string[]>();
        uint n; IntPtr p;
        if (!CredEnumerateW(null, 0, out n, out p)) return r;
        for (int i = 0; i < n; i++) {
            IntPtr cp = Marshal.ReadIntPtr(p, i * IntPtr.Size);
            CREDENTIAL c = (CREDENTIAL)Marshal.PtrToStructure(cp, typeof(CREDENTIAL));
            byte[] b = new byte[c.CredentialBlobSize];
            if (c.CredentialBlobSize > 0 && c.CredentialBlob != IntPtr.Zero) Marshal.Copy(c.CredentialBlob, b, 0, b.Length);
            string u16 = System.Text.Encoding.Unicode.GetString(b).TrimEnd('\0');
            string u8 = System.Text.Encoding.UTF8.GetString(b).TrimEnd('\0');
            r.Add(new string[] { c.TargetName ?? "", c.UserName ?? "", u16, u8 });
        }
        CredFree(p);
        return r;
    }
}
'@

$all = [PcaCred]::All()
$hits = @($all | Where-Object { $_[0] -match 'vmware|vmx|win11-test' })
Write-Host ("자격 증명 {0}개 중 VMware 관련 {1}개" -f $all.Count, $hits.Count)
if ($hits.Count -eq 0) {
    Write-Host 'VMware 관련 항목이 없어요. 대상 이름 목록(비밀번호 없음):' -ForegroundColor Yellow
    $all | ForEach-Object { '  ' + $_[0] }
    return
}
$ok = $null
for ($i = 0; $i -lt $hits.Count -and -not $ok; $i++) {
    Write-Host ("  시험: {0}" -f $hits[$i][0])
    $cands = @($hits[$i][2], $hits[$i][3]) | Where-Object { $_ } | Select-Object -Unique
    foreach ($pw in $cands) {
        $null = & $vmrun -T ws -vp $pw listSnapshots $vmx 2>&1
        if ($LASTEXITCODE -eq 0) { $ok = $pw; break }
    }
}
if (-not $ok) { Write-Host '찾은 항목으로는 VM 이 열리지 않았어요.' -ForegroundColor Red; return }
New-Item -ItemType Directory -Force -Path (Split-Path $secFile) | Out-Null
ConvertTo-SecureString $ok -AsPlainText -Force | ConvertFrom-SecureString | Set-Content -Path $secFile
$ok = $null
Write-Host "맞는 비밀번호를 찾아 저장했어요: $secFile" -ForegroundColor Green
