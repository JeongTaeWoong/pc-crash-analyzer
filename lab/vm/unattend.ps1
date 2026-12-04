# Answer file for an unattended Windows installation of a lab base image, as a small ISO. ASCII only.
#
#   powershell -ExecutionPolicy Bypass -File lab\vm\unattend.ps1 -Out F:\pca-vm10\answer.iso
#   powershell -ExecutionPolicy Bypass -File lab\vm\base.ps1 -Create -Iso <Windows ISO> -AnswerIso F:\pca-vm10\answer.iso -Root F:\pca-vm10
#
# Windows Setup reads autounattend.xml from the root of a second DVD drive, so nobody has to click through Setup.
# Written 2026-12-03 for the Windows 10 base (the Windows 11 base of 2026-11-12 was installed by hand).
#
# The file creates the SAME local administrator account that guest.ps1 -SetCredential saved (name and password are
# read from that DPAPI store), because every lab script logs on to guests with that one credential.
# The ISO therefore holds the lab account's password in readable form: it is a lab-only password, the ISO stays under
# the VM root, and base.ps1 -Seal detaches it - delete the ISO after the base is sealed (-Remove does that).
#
# What the answer file sets: Korean UI/locale/keyboard, one disk wiped and partitioned for UEFI (EFI 260 MB, MSR 16 MB,
# Windows on the rest), image index 1 (an evaluation ISO holds one image), licence terms accepted, computer name,
# time zone, no online-account / privacy / wireless pages (the privacy page also through the documented policy
# DisablePrivacyExperience, set inside the guest during Setup), the local account and its automatic logon.
param(
    [string]$Out,
    [string]$ComputerName = 'PCA-W10',
    [int]$ImageIndex = 1,
    [switch]$Remove                        # delete -Out (after the base is sealed)
)
. (Join-Path $PSScriptRoot 'VmLib.ps1')
if (-not $Out) { throw 'Give -Out <path of the answer ISO to write>.' }
if ($Remove) {
    if (Test-Path $Out) { Remove-Item -Force $Out; Write-Host "deleted $Out" } else { Write-Host "nothing to delete: $Out" }
    exit 0
}
if (Test-Path $Out) { throw "Already exists: $Out (delete it first, or -Remove)" }
if ($ComputerName -notmatch '^[A-Za-z0-9-]{1,15}$') { throw 'Computer name: at most 15 letters, digits or -.' }

$cred = Get-GuestCredential
$user = $cred.UserName.Split([char]92)[-1]
if ($user -notmatch '^[A-Za-z0-9_.-]{1,20}$') { throw "The saved guest account name '$user' cannot go into an answer file as it is." }
$pass = [Security.SecurityElement]::Escape($cred.GetNetworkCredential().Password)     # XML text; never printed

$arch = 'processorArchitecture="amd64" publicKeyToken="31bf3856ad364e35" language="neutral" versionScope="nonSxS"'
$xml = @"
<?xml version="1.0" encoding="utf-8"?>
<unattend xmlns="urn:schemas-microsoft-com:unattend" xmlns:wcm="http://schemas.microsoft.com/WMIConfig/2002/State">
  <settings pass="windowsPE">
    <component name="Microsoft-Windows-International-Core-WinPE" $arch>
      <SetupUILanguage><UILanguage>ko-KR</UILanguage></SetupUILanguage>
      <InputLocale>0412:00000412</InputLocale>
      <SystemLocale>ko-KR</SystemLocale>
      <UILanguage>ko-KR</UILanguage>
      <UserLocale>ko-KR</UserLocale>
    </component>
    <component name="Microsoft-Windows-Setup" $arch>
      <DiskConfiguration>
        <Disk wcm:action="add">
          <DiskID>0</DiskID>
          <WillWipeDisk>true</WillWipeDisk>
          <CreatePartitions>
            <CreatePartition wcm:action="add"><Order>1</Order><Type>EFI</Type><Size>260</Size></CreatePartition>
            <CreatePartition wcm:action="add"><Order>2</Order><Type>MSR</Type><Size>16</Size></CreatePartition>
            <CreatePartition wcm:action="add"><Order>3</Order><Type>Primary</Type><Extend>true</Extend></CreatePartition>
          </CreatePartitions>
          <ModifyPartitions>
            <ModifyPartition wcm:action="add"><Order>1</Order><PartitionID>1</PartitionID><Format>FAT32</Format><Label>System</Label></ModifyPartition>
            <ModifyPartition wcm:action="add"><Order>2</Order><PartitionID>3</PartitionID><Format>NTFS</Format><Label>Windows</Label><Letter>C</Letter></ModifyPartition>
          </ModifyPartitions>
        </Disk>
      </DiskConfiguration>
      <ImageInstall>
        <OSImage>
          <InstallFrom><MetaData wcm:action="add"><Key>/IMAGE/INDEX</Key><Value>$ImageIndex</Value></MetaData></InstallFrom>
          <InstallTo><DiskID>0</DiskID><PartitionID>3</PartitionID></InstallTo>
        </OSImage>
      </ImageInstall>
      <UserData><AcceptEula>true</AcceptEula></UserData>
    </component>
  </settings>
  <settings pass="specialize">
    <component name="Microsoft-Windows-Shell-Setup" $arch>
      <ComputerName>$ComputerName</ComputerName>
      <TimeZone>Korea Standard Time</TimeZone>
    </component>
    <component name="Microsoft-Windows-Deployment" $arch>
      <RunSynchronous>
        <RunSynchronousCommand wcm:action="add">
          <Order>1</Order>
          <Description>policy: no privacy settings page at the first logon</Description>
          <Path>reg.exe add "HKLM\SOFTWARE\Policies\Microsoft\Windows\OOBE" /v DisablePrivacyExperience /t REG_DWORD /d 1 /f</Path>
        </RunSynchronousCommand>
      </RunSynchronous>
    </component>
  </settings>
  <settings pass="oobeSystem">
    <component name="Microsoft-Windows-International-Core" $arch>
      <InputLocale>0412:00000412</InputLocale>
      <SystemLocale>ko-KR</SystemLocale>
      <UILanguage>ko-KR</UILanguage>
      <UserLocale>ko-KR</UserLocale>
    </component>
    <component name="Microsoft-Windows-Shell-Setup" $arch>
      <OOBE>
        <HideEULAPage>true</HideEULAPage>
        <HideOEMRegistrationScreen>true</HideOEMRegistrationScreen>
        <HideOnlineAccountScreens>true</HideOnlineAccountScreens>
        <HideWirelessSetupInOOBE>true</HideWirelessSetupInOOBE>
        <HideLocalAccountScreen>true</HideLocalAccountScreen>
        <ProtectYourPC>3</ProtectYourPC>
      </OOBE>
      <UserAccounts>
        <LocalAccounts>
          <LocalAccount wcm:action="add">
            <Name>$user</Name>
            <Group>Administrators</Group>
            <Password><Value>$pass</Value><PlainText>true</PlainText></Password>
          </LocalAccount>
        </LocalAccounts>
      </UserAccounts>
      <AutoLogon>
        <Enabled>true</Enabled>
        <Username>$user</Username>
        <Password><Value>$pass</Value><PlainText>true</PlainText></Password>
        <LogonCount>5</LogonCount>
      </AutoLogon>
    </component>
  </settings>
</unattend>
"@

$stage = Join-Path ([IO.Path]::GetTempPath()) ("pca-unattend-" + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force -Path $stage | Out-Null
try {
    [IO.File]::WriteAllText((Join-Path $stage 'autounattend.xml'), $xml, (New-Object Text.UTF8Encoding($false)))
    $xml = $null; $pass = $null
    # IMAPI2 (the disc image API of Windows) builds the ISO; the small C# class only copies its COM stream into a file.
    if (-not ('PcaLab.IsoWriter' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
namespace PcaLab {
    public static class IsoWriter {
        public static void Save(object comStream, string path, int blockSize, int totalBlocks) {
            IStream s = (IStream)comStream;
            byte[] buf = new byte[blockSize];
            IntPtr read = Marshal.AllocHGlobal(4);
            try {
                using (FileStream f = File.Create(path)) {
                    for (int i = 0; i < totalBlocks; i++) {
                        s.Read(buf, blockSize, read);
                        int n = Marshal.ReadInt32(read);
                        if (n <= 0) break;
                        f.Write(buf, 0, n);
                    }
                }
            } finally { Marshal.FreeHGlobal(read); }
        }
    }
}
'@
    }
    $fsi = New-Object -ComObject IMAPI2FS.MsftFileSystemImage
    $fsi.FileSystemsToCreate = 3            # ISO 9660 + Joliet
    $fsi.VolumeName = 'PCA_ANSWER'
    $fsi.Root.AddTree($stage, $false)
    $img = $fsi.CreateResultImage()
    New-Item -ItemType Directory -Force -Path (Split-Path $Out -Parent) | Out-Null
    [PcaLab.IsoWriter]::Save($img.ImageStream, $Out, $img.BlockSize, $img.TotalBlocks)
} finally {
    Remove-Item -Recurse -Force $stage -ErrorAction SilentlyContinue
}
Write-Host ("answer ISO: {0} ({1:N0} KB) - account '{2}', computer name {3}, image index {4}" -f $Out, ((Get-Item $Out).Length / 1KB), $user, $ComputerName, $ImageIndex)
Write-Host 'It holds the lab account password in readable form: delete it after base.ps1 -Seal (unattend.ps1 -Out <same path> -Remove).'
