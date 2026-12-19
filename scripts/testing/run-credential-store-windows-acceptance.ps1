param(
    [Parameter(Mandatory = $true)]
    [string] $ProbeDirectory
)

$ErrorActionPreference = 'Stop'
$localServiceSid = 'S-1-5-19'
$systemSid = 'S-1-5-18'
$administratorsSid = 'S-1-5-32-544'
$runId = [Guid]::NewGuid().ToString('N')
$serviceName = "DpcCredentialStoreAcceptance-$runId"
$root = Join-Path $env:RUNNER_TEMP "dpc-credential-acceptance-$runId"
$dataDirectory = Join-Path $root 'store\Agent'
$evidenceDirectory = Join-Path $root 'evidence'
$resultPath = Join-Path $evidenceDirectory 'result.txt'
$probePath = Join-Path $ProbeDirectory 'WindowsCredentialStore.ServiceProbe.exe'
$serviceCreated = $false

function Invoke-Sc {
    param([Parameter(ValueFromRemainingArguments = $true)][string[]] $Arguments)
    & sc.exe @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "sc.exe $($Arguments -join ' ') failed with exit code $LASTEXITCODE."
    }
}

function Get-ServiceState {
    $service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
    if ($null -eq $service) {
        return 'ABSENT'
    }

    return $service.Status.ToString().ToUpperInvariant()
}

try {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [Security.Principal.WindowsPrincipal]::new($identity)
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Native acceptance requires the hosted runner administrator token.'
    }
    if (-not (Test-Path -LiteralPath $probePath -PathType Leaf)) {
        throw "Service probe executable not found: $probePath"
    }

    New-Item -ItemType Directory -Path $root | Out-Null
    New-Item -ItemType Directory -Path $evidenceDirectory | Out-Null
    New-Item -ItemType File -Path $resultPath | Out-Null
    & icacls.exe $root /inheritance:r /grant:r "*$systemSid`:(OI)(CI)(F)" "*$administratorsSid`:(OI)(CI)(F)" "*$localServiceSid`:(RX,AD)" | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to restrict the temporary acceptance directory (icacls exit $LASTEXITCODE)."
    }
    & icacls.exe $root /grant "*$localServiceSid`:(OI)(CI)(RX)" | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to grant the service traversal access to the temporary acceptance directory (icacls exit $LASTEXITCODE)."
    }
    & icacls.exe $evidenceDirectory /inheritance:r /grant:r "*$systemSid`:(OI)(CI)(F)" "*$administratorsSid`:(OI)(CI)(F)" "*$localServiceSid`:(OI)(CI)(M)" /T /C | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to provision the result directory (icacls exit $LASTEXITCODE)."
    }
    & icacls.exe $ProbeDirectory /grant "*$localServiceSid`:(OI)(CI)(RX)" /T /C | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to grant the service read/execute access to its probe files (icacls exit $LASTEXITCODE)."
    }

    $binPath = '"' + $probePath + '" "' + $dataDirectory + '" "' + $resultPath + '"'
    if ((Get-ServiceState) -ne 'ABSENT') {
        throw 'The unique temporary service name is already in use; refusing to alter it.'
    }
    $serviceCreated = $true
    Invoke-Sc create $serviceName 'binPath=' $binPath 'start=' 'demand' 'obj=' 'NT AUTHORITY\LocalService' 'password=' ''
    Invoke-Sc start $serviceName

    $deadline = [DateTime]::UtcNow.AddSeconds(60)
    while (-not (Test-Path -LiteralPath $resultPath -PathType Leaf) -or
        [string]::IsNullOrWhiteSpace((Get-Content -LiteralPath $resultPath -Raw))) {
        $state = Get-ServiceState
        if ($state -eq 'ABSENT' -or $state -eq 'STOPPED') {
            throw "Service stopped before reporting acceptance; state=$state."
        }
        if ([DateTime]::UtcNow -ge $deadline) {
            throw "Service did not report readiness/completion within the bounded acceptance window; state=$state."
        }
        Start-Sleep -Milliseconds 200
    }

    $result = (Get-Content -LiteralPath $resultPath -Raw).Trim()
    if ($result -ne "PASS:$localServiceSid") {
        throw "Service acceptance returned '$result'."
    }

    $stopDeadline = [DateTime]::UtcNow.AddSeconds(30)
    while ((Get-ServiceState) -notin @('STOPPED', 'ABSENT')) {
        if ([DateTime]::UtcNow -ge $stopDeadline) {
            throw "Acceptance service did not stop; state=$(Get-ServiceState)."
        }
        Start-Sleep -Milliseconds 200
    }

    Write-Output "Windows Service identity and DPAPI/ACL persistence acceptance passed ($result)."
}
finally {
    if ($serviceCreated) {
        $state = Get-ServiceState
        if ($state -notin @('STOPPED', 'ABSENT')) {
            & sc.exe stop $serviceName | Out-Null
            if ($LASTEXITCODE -ne 0 -and $LASTEXITCODE -ne 1062) {
                throw "Could not stop the temporary acceptance service (sc exit $LASTEXITCODE); residual service retained."
            }

            $stopDeadline = [DateTime]::UtcNow.AddSeconds(30)
            while ((Get-ServiceState) -notin @('STOPPED', 'ABSENT')) {
                if ([DateTime]::UtcNow -ge $stopDeadline) {
                    throw "Temporary acceptance service remains active; residual resources retained."
                }
                Start-Sleep -Milliseconds 200
            }
        }

        if ((Get-ServiceState) -ne 'ABSENT') {
            Invoke-Sc delete $serviceName
            $deleteDeadline = [DateTime]::UtcNow.AddSeconds(10)
            while ((Get-ServiceState) -ne 'ABSENT') {
                if ([DateTime]::UtcNow -ge $deleteDeadline) {
                    throw 'Temporary acceptance service deletion could not be verified; residual resources retained.'
                }
                Start-Sleep -Milliseconds 200
            }
        }
    }

    if ((Get-ServiceState) -eq 'ABSENT' -and (Test-Path -LiteralPath $root)) {
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}
