# Runs INSIDE a lab guest (elevated), after the kit folder was copied to C:\lab\driver-test. ASCII only.
#   guest-setup.ps1 -Step trust     trust the lab test certificate (LocalMachine Root + TrustedPublisher) - guest only
#   guest-setup.ps1 -Step create    create ROOT\PCATEST and attach driver v1
#   guest-setup.ps1 -Step update    attach driver v2 by force (a person updating the driver by hand)
#   guest-setup.ps1 -Step status    print the device, its driver and the symptom program's result as JSON
param([string]$Step = 'status', [string]$Kit = 'C:\lab\driver-test')
$ErrorActionPreference = 'Stop'

function Get-PcaDevice {
    # Win32_PnPSignedDriver does not list this device (12/5 spike) - read the device properties instead
    $all = @(Get-PnpDevice -PresentOnly -Class System -ErrorAction SilentlyContinue | Where-Object {
        (Get-PnpDeviceProperty -InstanceId $_.InstanceId -KeyName DEVPKEY_Device_HardwareIds -ErrorAction SilentlyContinue).Data -contains 'ROOT\PCATEST' })
    $d = $all | Select-Object -First 1
    $p = @{}
    if ($d) {
        foreach ($k in 'DEVPKEY_Device_DriverVersion', 'DEVPKEY_Device_DriverInfPath', 'DEVPKEY_Device_DriverProvider', 'DEVPKEY_Device_ProblemCode') {
            $p[$k] = (Get-PnpDeviceProperty -InstanceId $d.InstanceId -KeyName $k -ErrorAction SilentlyContinue).Data
        }
    }
    [ordered]@{
        present = [bool]$d; count = $all.Count; instance = $d.InstanceId; name = $d.FriendlyName; version = $p['DEVPKEY_Device_DriverVersion']
        inf = $p['DEVPKEY_Device_DriverInfPath']; provider = $p['DEVPKEY_Device_DriverProvider']; problem = $p['DEVPKEY_Device_ProblemCode']; status = "$($d.Status)"
    }
}

switch ($Step) {
    'trust' {
        # certutil instead of Import-Certificate: right after boot Import-Certificate was refused once (12/5), and an untrusted
        # package makes Windows ask "install this driver?" on the desktop - the job then waits forever
        $cer = Join-Path $Kit 'pca-lab-driver-test.cer'
        $thumb = (New-Object Security.Cryptography.X509Certificates.X509Certificate2($cer)).Thumbprint
        foreach ($store in 'Root', 'TrustedPublisher') {
            for ($i = 0; $i -lt 5; $i++) {
                & certutil.exe -f -addstore $store $cer | Out-Null
                if (Test-Path "Cert:\LocalMachine\$store\$thumb") { break }
                Start-Sleep -Seconds 5
            }
            if (-not (Test-Path "Cert:\LocalMachine\$store\$thumb")) { throw "certificate not in LocalMachine\$store" }
        }
        'trusted'
    }
    'create' {
        $cer = Join-Path $Kit 'pca-lab-driver-test.cer'
        $thumb = (New-Object Security.Cryptography.X509Certificates.X509Certificate2($cer)).Thumbprint
        if (-not (Test-Path "Cert:\LocalMachine\TrustedPublisher\$thumb")) { throw 'run -Step trust first (an untrusted package would wait for a click)' }
        $out = & (Join-Path $Kit 'PcaDevTool.exe') create (Join-Path $Kit 'pkg\v1\pcatest.inf') 2>&1 | Out-String
        [ordered]@{ exit = $LASTEXITCODE; output = $out.Trim(); device = Get-PcaDevice } | ConvertTo-Json -Depth 4
    }
    'update' {
        $cer = Join-Path $Kit 'pca-lab-driver-test.cer'
        $thumb = (New-Object Security.Cryptography.X509Certificates.X509Certificate2($cer)).Thumbprint
        if (-not (Test-Path "Cert:\LocalMachine\TrustedPublisher\$thumb")) { throw 'run -Step trust first (an untrusted package would wait for a click)' }
        $out = & (Join-Path $Kit 'PcaDevTool.exe') install (Join-Path $Kit 'pkg\v2\pcatest.inf') 2>&1 | Out-String
        [ordered]@{ exit = $LASTEXITCODE; output = $out.Trim(); device = Get-PcaDevice } | ConvertTo-Json -Depth 4
    }
    'status' {
        $app = & (Join-Path $Kit 'PcaDeviceApp.exe') 2>&1 | Out-String
        [ordered]@{ device = Get-PcaDevice; app_exit = $LASTEXITCODE; app_output = $app.Trim().Split("`n")[0] } | ConvertTo-Json -Depth 4
    }
}
