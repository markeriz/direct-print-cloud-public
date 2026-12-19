[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$ProbeDirectory
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($env:RUNNER_TEMP)) {
    throw 'RUNNER_TEMP is not available; refusing to create acceptance resources.'
}
$localServiceSid = 'S-1-5-19'
$systemSid = 'S-1-5-18'
$administratorsSid = 'S-1-5-32-544'
$networkServiceSid = 'S-1-5-20'
$initialCredential = 'native-acceptance-before-replacement-v1'
$persistentCredential = 'native-acceptance-persistent-value-v1'
$runId = [Guid]::NewGuid().ToString('N')
$serviceName = "DpcCredentialAccept-$runId"
$unauthorizedServiceName = "DpcCredentialDeny-$runId"
$root = Join-Path $env:RUNNER_TEMP "dpc-credential-acceptance-$runId"
$storeParent = Join-Path $root 'store'
$dataDirectory = Join-Path $storeParent 'Agent'
$evidenceDirectory = Join-Path $root 'evidence'
$serviceProbeDirectory = Join-Path $root 'service-probe'
$resultPath = Join-Path $evidenceDirectory 'service-result.json'
$serviceReadyPath = Join-Path $evidenceDirectory 'service-ready.signal'
$temporaryReadyPath = Join-Path $evidenceDirectory 'temporary-ready.signal'
$temporaryReleasePath = Join-Path $evidenceDirectory 'temporary-release.signal'
$unauthorizedResultPath = Join-Path $evidenceDirectory 'unauthorized-result.json'
$probeSourcePath = Join-Path $ProbeDirectory 'WindowsCredentialStore.ServiceProbe.exe'
$probePath = Join-Path $serviceProbeDirectory 'WindowsCredentialStore.ServiceProbe.exe'
$probeFullPath = [System.IO.Path]::GetFullPath($ProbeDirectory)
$nativeEvidencePath = Join-Path $env:RUNNER_TEMP 'credential-store-native-evidence.json'
$cleanupEvidencePath = Join-Path $env:RUNNER_TEMP 'credential-store-cleanup.txt'
$knownServices = [System.Collections.Generic.List[string]]::new()
$temporaryNetworkServiceRules = [System.Collections.Generic.List[object]]::new()
$serviceProcessIds = [System.Collections.Generic.List[int]]::new()
$startedUtc = [DateTime]::UtcNow
$failure = $null
$stage = 'Validate acceptance inputs'

$evidence = [ordered]@{
    schemaVersion = 1
    status = 'InProgress'
    testRoot = $root
    serviceNames = @($serviceName, $unauthorizedServiceName)
    sourceCommit = $env:GITHUB_SHA
    packageId = 'DirectPrintCloud.WindowsCredentialStore'
    packageVersion = '1.0.0'
    runnerOS = $env:ImageOS
    runnerImageVersion = $env:ImageVersion
    startedUtc = $startedUtc.ToString('O')
    runnerIdentity = [Security.Principal.WindowsIdentity]::GetCurrent().Name
    expectedServiceIdentity = 'NT AUTHORITY\LocalService'
    expectedServiceSid = $localServiceSid
    dpapi = [ordered]@{
        scope = 'LocalMachine'
        firstStartWriteRead = 'NotStarted'
        serviceRestartRead = 'NotStarted'
        ciphertextAtRest = 'NotStarted'
    }
    harnessAclReadback = [ordered]@{}
    aclReadback = [ordered]@{}
    unauthorizedIdentity = [ordered]@{
        identity = 'NT AUTHORITY\NETWORK SERVICE'
        sid = $networkServiceSid
        accessAttempt = 'NotStarted'
    }
    services = [System.Collections.Generic.List[object]]::new()
    eventLog = 'Not used by the acceptance probe; no Event Log source is created.'
    cleanup = [ordered]@{
        serviceRemoved = $false
        unauthorizedServiceRemoved = $false
        temporaryAclRulesRemoved = $false
        temporaryFilesAbsentBeforeRootRemoval = $true
        managedArtifactsBeforeRootRemoval = @()
        testRootRemoved = $false
        probeDirectoryRemoved = $false
        residualResources = @()
        errors = [System.Collections.Generic.List[string]]::new()
    }
}

function Invoke-Sc {
    param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Arguments)

    & sc.exe @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "sc.exe $($Arguments -join ' ') failed with exit code $LASTEXITCODE."
    }
}

function Get-ServiceSnapshot {
    param([Parameter(Mandatory)][string]$Name)

    $service = Get-CimInstance -ClassName Win32_Service -Filter "Name='$Name'" -ErrorAction SilentlyContinue
    if ($null -eq $service) {
        return [ordered]@{ name = $Name; state = 'ABSENT' }
    }

    if ($service.ProcessId -gt 0) {
        $serviceProcessIds.Add([int]$service.ProcessId)
    }

    return [ordered]@{
        name = $service.Name
        state = $service.State.ToUpperInvariant()
        startName = $service.StartName
        startMode = $service.StartMode
        processId = [int]$service.ProcessId
        exitCode = [int]$service.ExitCode
        pathName = $service.PathName
    }
}

function Get-ServiceState {
    param([Parameter(Mandatory)][string]$Name)

    return (Get-ServiceSnapshot -Name $Name).state
}

function Wait-ForPath {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][int]$TimeoutSeconds
    )

    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    while (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        $state = Get-ServiceState -Name $Name
        if ($state -in @('ABSENT', 'STOPPED')) {
            throw "Service $Name stopped before the readiness signal; state=$state."
        }
        if ([DateTime]::UtcNow -ge $deadline) {
            throw "Timed out waiting for the explicit readiness signal from $Name."
        }
        Start-Sleep -Milliseconds 50
    }
}

function Wait-ForServiceResult {
    param(
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][int]$TimeoutSeconds
    )

    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    while ($true) {
        $state = Get-ServiceState -Name $Name
        if ((Test-Path -LiteralPath $Path -PathType Leaf) -and $state -eq 'STOPPED') {
            $raw = Get-Content -LiteralPath $Path -Raw
            if (-not [string]::IsNullOrWhiteSpace($raw)) {
                return $raw | ConvertFrom-Json
            }
        }

        if ($state -eq 'ABSENT') {
            throw "Service $Name disappeared before its completion result was collected."
        }
        if ($state -eq 'STOPPED' -and -not (Test-Path -LiteralPath $Path -PathType Leaf)) {
            throw "Service $Name stopped without writing a completion result."
        }
        if ([DateTime]::UtcNow -ge $deadline) {
            throw "Service $Name did not stop and return its result within the bounded acceptance window."
        }
        Start-Sleep -Milliseconds 50
    }
}

function Get-AclEvidence {
    param([Parameter(Mandatory)][string]$Path)

    if (-not (Test-Path -LiteralPath $Path)) {
        throw "ACL evidence path does not exist: $Path"
    }

    $acl = Get-Acl -LiteralPath $Path
    $rules = $acl.GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier])
    $owner = $acl.GetOwner([Security.Principal.SecurityIdentifier])
    return [ordered]@{
        path = $Path
        ownerSid = $owner.Value
        daclProtected = $acl.AreAccessRulesProtected
        sddl = $acl.Sddl
        rules = @(
            foreach ($rule in $rules) {
                [ordered]@{
                    sid = $rule.IdentityReference.Value
                    type = $rule.AccessControlType.ToString()
                    rights = [int]$rule.FileSystemRights
                    rightsText = $rule.FileSystemRights.ToString()
                    inheritanceFlags = [int]$rule.InheritanceFlags
                    propagationFlags = [int]$rule.PropagationFlags
                    inherited = $rule.IsInherited
                }
            }
        )
    }
}

function Get-RightsMask {
    param([Parameter(Mandatory)][System.Security.AccessControl.FileSystemRights[]]$Rights)

    $mask = 0
    foreach ($right in $Rights) {
        $mask = $mask -bor [int]$right
    }
    return $mask
}

$parentRights = Get-RightsMask @(
    [System.Security.AccessControl.FileSystemRights]::ReadAndExecute,
    [System.Security.AccessControl.FileSystemRights]::CreateDirectories,
    [System.Security.AccessControl.FileSystemRights]::Synchronize
)
$directoryRights = Get-RightsMask @(
    [System.Security.AccessControl.FileSystemRights]::ReadAndExecute,
    [System.Security.AccessControl.FileSystemRights]::CreateFiles,
    [System.Security.AccessControl.FileSystemRights]::DeleteSubdirectoriesAndFiles,
    [System.Security.AccessControl.FileSystemRights]::Synchronize
)
$fileRights = Get-RightsMask @(
    [System.Security.AccessControl.FileSystemRights]::ReadData,
    [System.Security.AccessControl.FileSystemRights]::WriteData,
    [System.Security.AccessControl.FileSystemRights]::AppendData,
    [System.Security.AccessControl.FileSystemRights]::ReadAttributes,
    [System.Security.AccessControl.FileSystemRights]::WriteAttributes,
    [System.Security.AccessControl.FileSystemRights]::ReadExtendedAttributes,
    [System.Security.AccessControl.FileSystemRights]::WriteExtendedAttributes,
    [System.Security.AccessControl.FileSystemRights]::ReadPermissions,
    [System.Security.AccessControl.FileSystemRights]::Delete,
    [System.Security.AccessControl.FileSystemRights]::Synchronize
)

function Assert-PackageAcl {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][bool]$IsDirectory,
        [Parameter(Mandatory)][int]$ServiceRights
    )

    $acl = Get-AclEvidence -Path $Path
    $inheritance = if ($IsDirectory) {
        [int]([System.Security.AccessControl.InheritanceFlags]::ContainerInherit -bor
            [System.Security.AccessControl.InheritanceFlags]::ObjectInherit)
    }
    else {
        [int][System.Security.AccessControl.InheritanceFlags]::None
    }
    $expected = @(
        [ordered]@{ sid = $localServiceSid; rights = $ServiceRights },
        [ordered]@{ sid = $systemSid; rights = [int][System.Security.AccessControl.FileSystemRights]::FullControl },
        [ordered]@{ sid = $administratorsSid; rights = [int][System.Security.AccessControl.FileSystemRights]::FullControl }
    )
    $valid = $acl.ownerSid -eq $localServiceSid -and
        $acl.daclProtected -and
        $acl.rules.Count -eq $expected.Count

    foreach ($expectedRule in $expected) {
        $matches = @($acl.rules | Where-Object { $_.sid -eq $expectedRule.sid })
        if ($matches.Count -ne 1) {
            $valid = $false
            continue
        }

        $rule = $matches[0]
        if ($rule.type -ne 'Allow' -or
            $rule.rights -ne $expectedRule.rights -or
            $rule.inheritanceFlags -ne $inheritance -or
            $rule.propagationFlags -ne 0 -or
            $rule.inherited) {
            $valid = $false
        }
    }

    if (-not $valid) {
        throw "Protected ACL verification failed for $Path."
    }

    return $acl
}

function Test-ContainsBytes {
    param(
        [Parameter(Mandatory)][byte[]]$Bytes,
        [Parameter(Mandatory)][byte[]]$Needle
    )

    if ($Needle.Length -eq 0 -or $Needle.Length -gt $Bytes.Length) {
        return $false
    }
    for ($offset = 0; $offset -le $Bytes.Length - $Needle.Length; $offset++) {
        $matches = $true
        for ($index = 0; $index -lt $Needle.Length; $index++) {
            if ($Bytes[$offset + $index] -ne $Needle[$index]) {
                $matches = $false
                break
            }
        }
        if ($matches) {
            return $true
        }
    }
    return $false
}

function Quote-WindowsArgument {
    param([Parameter(Mandatory)][string]$Value)

    return '"' + $Value.Replace('"', '\"') + '"'
}

function New-ServiceBinaryPath {
    param([Parameter(Mandatory)][string[]]$Arguments)

    $parts = @($probePath) + $Arguments
    return ($parts | ForEach-Object { Quote-WindowsArgument $_ }) -join ' '
}

function Add-TemporaryDirectoryRule {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$Sid,
        [Parameter(Mandatory)][System.Security.AccessControl.FileSystemRights]$Rights
    )

    $acl = Get-Acl -LiteralPath $Path
    $rule = [System.Security.AccessControl.FileSystemAccessRule]::new(
        [System.Security.Principal.SecurityIdentifier]::new($Sid),
        $Rights,
        [System.Security.AccessControl.InheritanceFlags]::None,
        [System.Security.AccessControl.PropagationFlags]::None,
        [System.Security.AccessControl.AccessControlType]::Allow)
    $acl.AddAccessRule($rule)
    Set-Acl -LiteralPath $Path -AclObject $acl
    $temporaryNetworkServiceRules.Add([ordered]@{ path = $Path; rule = $rule })
}

function Remove-TemporaryNetworkServiceRules {
    for ($index = $temporaryNetworkServiceRules.Count - 1; $index -ge 0; $index--) {
        $entry = $temporaryNetworkServiceRules[$index]
        try {
            $acl = Get-Acl -LiteralPath $entry.path
            $acl.RemoveAccessRuleAll($entry.rule)
            Set-Acl -LiteralPath $entry.path -AclObject $acl
        }
        catch {
            $evidence.cleanup.errors.Add("ACL restore failed for a test-only path ($($_.Exception.GetType().Name)): $($_.Exception.Message)")
        }
    }
    $temporaryNetworkServiceRules.Clear()
}

function New-Service {
    param(
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$ServiceAccount,
        [Parameter(Mandatory)][string[]]$Arguments
    )

    if ((Get-ServiceState -Name $Name) -ne 'ABSENT') {
        throw "Refusing to alter an existing service named $Name."
    }
    $binaryPath = New-ServiceBinaryPath -Arguments $Arguments
    Invoke-Sc create $Name 'binPath=' $binaryPath 'start=' 'demand' 'obj=' $ServiceAccount
    $knownServices.Add($Name)
}

function Start-AcceptanceService {
    param(
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$ResultFile,
        [Parameter(Mandatory)][bool]$WaitForTemporary
    )

    if (Test-Path -LiteralPath $ResultFile) {
        Remove-Item -LiteralPath $ResultFile -Force
    }
    if (Test-Path -LiteralPath $serviceReadyPath) {
        Remove-Item -LiteralPath $serviceReadyPath -Force
    }
    if ($WaitForTemporary -and (Test-Path -LiteralPath $temporaryReadyPath)) {
        Remove-Item -LiteralPath $temporaryReadyPath -Force
    }

    Invoke-Sc start $Name
    Wait-ForPath -Path $serviceReadyPath -Name $Name -TimeoutSeconds 20
    $actualReadySid = (Get-Content -LiteralPath $serviceReadyPath -Raw).Trim()
    if ($actualReadySid -ne $localServiceSid) {
        throw "The service readiness signal reported unexpected SID $actualReadySid."
    }
    $snapshot = Get-ServiceSnapshot -Name $Name
    $evidence.services.Add($snapshot)
    if ($snapshot.startName -notin @('NT AUTHORITY\LocalService', 'LocalService')) {
        throw "The acceptance service StartName is not LocalService: $($snapshot.startName)."
    }

    if ($WaitForTemporary) {
        Wait-ForPath -Path $temporaryReadyPath -Name $Name -TimeoutSeconds 20
        $tempFiles = @(Get-ChildItem -LiteralPath $dataDirectory -Filter 'credential.*.tmp' -File)
        if ($tempFiles.Count -ne 1) {
            throw "Expected one temporary credential file during the explicit ACL barrier; found $($tempFiles.Count)."
        }

        $evidence.aclReadback.parentDirectory = Assert-PackageAcl -Path $storeParent -IsDirectory $true -ServiceRights $parentRights
        $evidence.aclReadback.credentialDirectory = Assert-PackageAcl -Path $dataDirectory -IsDirectory $true -ServiceRights $directoryRights
        $evidence.aclReadback.credentialFile = Assert-PackageAcl -Path (Join-Path $dataDirectory 'credential.bin') -IsDirectory $false -ServiceRights $fileRights
        $evidence.aclReadback.temporaryFile = Assert-PackageAcl -Path $tempFiles[0].FullName -IsDirectory $false -ServiceRights $fileRights

        foreach ($testValue in @($initialCredential, $persistentCredential)) {
            $raw = [System.IO.File]::ReadAllBytes($tempFiles[0].FullName)
            try {
                if (Test-ContainsBytes -Bytes $raw -Needle ([Text.Encoding]::UTF8.GetBytes($testValue))) {
                    throw 'Plaintext test credential bytes were found in the protected temporary file.'
                }
            }
            finally {
                [Array]::Clear($raw, 0, $raw.Length)
            }
        }
        $evidence.dpapi.ciphertextAtRest = 'Passed for the protected temporary file'

        [System.IO.File]::WriteAllText($temporaryReleasePath, 'continue', [Text.Encoding]::ASCII)
    }

    $result = Wait-ForServiceResult -Name $Name -Path $ResultFile -TimeoutSeconds 35
    if ($result.status -ne 'PASS' -or $result.actualSid -ne $localServiceSid) {
        throw "LocalService acceptance returned $($result.status) for SID $($result.actualSid)."
    }
    if ($WaitForTemporary -and
        ($result.operation -ne 'initial-write-and-atomic-replacement' -or
            -not $result.backupVerified -or
            -not $result.temporaryAclReadback -or
            $result.dpapiScope -ne 'LocalMachine')) {
        throw 'Initial LocalService acceptance evidence is incomplete.'
    }
    if (-not $WaitForTemporary -and $result.operation -ne 'service-restart-readback') {
        throw 'The restarted LocalService did not report persisted credential readback.'
    }
    return $result
}

function Stop-And-DeleteService {
    param([Parameter(Mandatory)][string]$Name)

    $state = Get-ServiceState -Name $Name
    if ($state -eq 'ABSENT') {
        return
    }
    if ($state -notin @('STOPPED', 'ABSENT')) {
        & sc.exe stop $Name | Out-Null
        if ($LASTEXITCODE -ne 0 -and $LASTEXITCODE -ne 1062) {
            throw "Could not stop service $Name (sc exit $LASTEXITCODE)."
        }
        $deadline = [DateTime]::UtcNow.AddSeconds(35)
        while ((Get-ServiceState -Name $Name) -notin @('STOPPED', 'ABSENT')) {
            if ([DateTime]::UtcNow -ge $deadline) {
                throw "Service $Name remained active after the bounded stop wait."
            }
            Start-Sleep -Milliseconds 100
        }
    }
    if ((Get-ServiceState -Name $Name) -ne 'ABSENT') {
        Invoke-Sc delete $Name
        $deadline = [DateTime]::UtcNow.AddSeconds(15)
        while ((Get-ServiceState -Name $Name) -ne 'ABSENT') {
            if ([DateTime]::UtcNow -ge $deadline) {
                throw "Service $Name deletion could not be verified."
            }
            Start-Sleep -Milliseconds 100
        }
    }
}

try {
    $tempRoot = [System.IO.Path]::GetFullPath($env:RUNNER_TEMP).TrimEnd('\') + '\'
    $probeFullPath = [System.IO.Path]::GetFullPath($ProbeDirectory)
    if (-not $probeFullPath.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'The probe directory is outside RUNNER_TEMP; refusing to change or remove it.'
    }
    if (-not (Test-Path -LiteralPath $probeSourcePath -PathType Leaf)) {
        throw "Service probe executable not found: $probeSourcePath"
    }

    $principal = [Security.Principal.WindowsPrincipal]::new(
        [Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Native acceptance requires the hosted runner administrator token.'
    }

    $stage = 'Prepare isolated root and protected probe ACLs'
    New-Item -ItemType Directory -Path $root | Out-Null
    New-Item -ItemType Directory -Path $evidenceDirectory | Out-Null
    New-Item -ItemType Directory -Path $serviceProbeDirectory | Out-Null
    $icaclsRoot = @(
        '*S-1-5-18:(OI)(CI)(F)',
        '*S-1-5-32-544:(OI)(CI)(F)',
        '*S-1-5-19:(RX,AD)',
        '*S-1-5-20:(RX)'
    )
    & icacls.exe $root /inheritance:r /grant:r @icaclsRoot | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to restrict the temporary acceptance root (icacls exit $LASTEXITCODE)."
    }
    $icaclsEvidence = @(
        '*S-1-5-18:(OI)(CI)(F)',
        '*S-1-5-32-544:(OI)(CI)(F)',
        '*S-1-5-19:(OI)(CI)(M)'
    )
    & icacls.exe $evidenceDirectory /inheritance:r /grant:r @icaclsEvidence | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to protect native acceptance evidence directory (icacls exit $LASTEXITCODE)."
    }
    $icaclsProbe = @(
        '*S-1-5-18:(OI)(CI)(F)',
        '*S-1-5-32-544:(OI)(CI)(F)',
        '*S-1-5-19:(OI)(CI)(RX)',
        '*S-1-5-20:(OI)(CI)(RX)'
    )
    & icacls.exe $serviceProbeDirectory /inheritance:r /grant:r @icaclsProbe | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to protect the copied service probe (icacls exit $LASTEXITCODE)."
    }

    Copy-Item -Path (Join-Path $ProbeDirectory '*') -Destination $serviceProbeDirectory -Recurse -Force
    New-Item -ItemType File -Path $resultPath | Out-Null
    $evidence.harnessAclReadback.evidenceDirectory = Get-AclEvidence -Path $evidenceDirectory
    $evidence.harnessAclReadback.serviceResultFile = Get-AclEvidence -Path $resultPath
    $evidence.harnessAclReadback.serviceProbeDirectory = Get-AclEvidence -Path $serviceProbeDirectory
    $evidence.harnessAclReadback.serviceProbeExecutable = Get-AclEvidence -Path $probePath

    $stage = 'Create and start LocalService persistence probe'
    $serviceArguments = @(
        'native',
        $serviceName,
        $dataDirectory,
        $resultPath,
        $serviceReadyPath,
        $temporaryReadyPath,
        $temporaryReleasePath
    )
    New-Service -Name $serviceName -ServiceAccount 'NT AUTHORITY\LocalService' -Arguments $serviceArguments
    $firstStart = Start-AcceptanceService -Name $serviceName -ResultFile $resultPath -WaitForTemporary $true
    $evidence.dpapi.firstStartWriteRead = 'Passed under actual LocalService SID'
    $evidence.dpapi.ciphertextAtRest = 'Passed for the protected temporary file and verified credential'
    $evidence.aclReadback.lockFile = Assert-PackageAcl -Path (Join-Path $dataDirectory 'credential.lock') -IsDirectory $false -ServiceRights $fileRights
    $evidence.aclReadback.credentialFileAfterCommit = Assert-PackageAcl -Path (Join-Path $dataDirectory 'credential.bin') -IsDirectory $false -ServiceRights $fileRights
    $backupFiles = @(Get-ChildItem -LiteralPath $dataDirectory -Filter 'credential.*.bak' -File)
    if ($backupFiles.Count -ne 1 -or $firstStart.backupName -ne $backupFiles[0].Name) {
        throw 'The protected replacement backup is missing or does not match the LocalService readback.'
    }
    $evidence.aclReadback.backupFile = Assert-PackageAcl -Path $backupFiles[0].FullName -IsDirectory $false -ServiceRights $fileRights
    $backupBytes = [System.IO.File]::ReadAllBytes($backupFiles[0].FullName)
    try {
        if ((Test-ContainsBytes -Bytes $backupBytes -Needle ([Text.Encoding]::UTF8.GetBytes($initialCredential))) -or
            (Test-ContainsBytes -Bytes $backupBytes -Needle ([Text.Encoding]::UTF8.GetBytes($persistentCredential)))) {
            throw 'Plaintext test credential bytes were found in the protected backup.'
        }
    }
    finally {
        [Array]::Clear($backupBytes, 0, $backupBytes.Length)
    }
    $evidence.dpapi.firstStartWriteRead = 'Passed under actual LocalService SID; LocalMachine DPAPI round-trip and protected backup readback passed'

    $stage = 'Restart LocalService and verify persisted credential'
    $restartResult = Start-AcceptanceService -Name $serviceName -ResultFile $resultPath -WaitForTemporary $false
    if ($restartResult.operation -ne 'service-restart-readback') {
        throw 'The second LocalService startup did not execute the restart readback path.'
    }
    $evidence.dpapi.serviceRestartRead = 'Passed under actual LocalService SID; same SCM service restarted and decrypted the prior credential'
    $evidence.services.Add((Get-ServiceSnapshot -Name $serviceName))
    $remainingManagedFiles = @(Get-ChildItem -LiteralPath $dataDirectory -File | Select-Object -ExpandProperty Name | Sort-Object)
    if (($remainingManagedFiles -join '|') -cne 'credential.bin|credential.lock') {
        throw "Unexpected managed files remain after recovery: $($remainingManagedFiles -join ', ')."
    }
    $evidence.cleanup.temporaryFilesAbsentBeforeRootRemoval = $true
    $evidence.aclReadback.lockFileAfterRestart = Assert-PackageAcl -Path (Join-Path $dataDirectory 'credential.lock') -IsDirectory $false -ServiceRights $fileRights
    $evidence.aclReadback.credentialFileAfterRestart = Assert-PackageAcl -Path (Join-Path $dataDirectory 'credential.bin') -IsDirectory $false -ServiceRights $fileRights

    $stage = 'Verify NetworkService credential-file denial'
    $unauthorizedResultPath = Join-Path $evidenceDirectory 'unauthorized-result.json'
    New-Item -ItemType File -Path $unauthorizedResultPath | Out-Null
    Add-TemporaryDirectoryRule -Path $storeParent -Sid $networkServiceSid -Rights ([System.Security.AccessControl.FileSystemRights]::ReadAndExecute)
    Add-TemporaryDirectoryRule -Path $dataDirectory -Sid $networkServiceSid -Rights ([System.Security.AccessControl.FileSystemRights]::ReadAndExecute)
    Add-TemporaryDirectoryRule -Path $evidenceDirectory -Sid $networkServiceSid -Rights ([System.Security.AccessControl.FileSystemRights]::Modify)
    $resultAcl = Get-Acl -LiteralPath $unauthorizedResultPath
    $resultRule = [System.Security.AccessControl.FileSystemAccessRule]::new(
        [System.Security.Principal.SecurityIdentifier]::new($networkServiceSid),
        [System.Security.AccessControl.FileSystemRights]::Modify,
        [System.Security.AccessControl.AccessControlType]::Allow)
    $resultAcl.AddAccessRule($resultRule)
    Set-Acl -LiteralPath $unauthorizedResultPath -AclObject $resultAcl
    $temporaryNetworkServiceRules.Add([ordered]@{ path = $unauthorizedResultPath; rule = $resultRule })

    $unauthorizedServiceArguments = @(
        'deny-read',
        $unauthorizedServiceName,
        (Join-Path $dataDirectory 'credential.bin'),
        $unauthorizedResultPath
    )
    New-Service -Name $unauthorizedServiceName -ServiceAccount 'NT AUTHORITY\NetworkService' -Arguments $unauthorizedServiceArguments
    Invoke-Sc start $unauthorizedServiceName
    $unauthorizedService = Get-ServiceSnapshot -Name $unauthorizedServiceName
    $evidence.services.Add($unauthorizedService)
    if ($unauthorizedService.startName -notin @('NT AUTHORITY\NetworkService', 'NetworkService')) {
        throw "The unauthorized access probe did not run as NetworkService: $($unauthorizedService.startName)."
    }
    $unauthorizedResult = Wait-ForServiceResult -Name $unauthorizedServiceName -Path $unauthorizedResultPath -TimeoutSeconds 20
    if ($unauthorizedResult.status -ne 'PASS' -or
        $unauthorizedResult.actualSid -ne $networkServiceSid -or
        $unauthorizedResult.accessResult -ne 'Denied') {
        throw 'The unauthorized NetworkService access attempt was not denied as expected.'
    }
    $evidence.unauthorizedIdentity.accessAttempt = 'Passed: actual NetworkService SID was denied credential-file read access'
    Stop-And-DeleteService -Name $unauthorizedServiceName
    $evidence.cleanup.unauthorizedServiceRemoved = (Get-ServiceState -Name $unauthorizedServiceName) -eq 'ABSENT'
    Remove-TemporaryNetworkServiceRules
    if ($evidence.cleanup.errors.Count -ne 0) {
        throw 'Temporary unauthorized-test ACL rules could not all be restored.'
    }
    $evidence.cleanup.temporaryAclRulesRemoved = $true
    $evidence.aclReadback.credentialDirectoryAfterUnauthorizedTest = Assert-PackageAcl -Path $dataDirectory -IsDirectory $true -ServiceRights $directoryRights
    $evidence.aclReadback.credentialFileAfterUnauthorizedTest = Assert-PackageAcl -Path (Join-Path $dataDirectory 'credential.bin') -IsDirectory $false -ServiceRights $fileRights
    $evidence.status = 'Passed'
}
catch {
    $failure = $_
    $evidence.status = 'Failed'
    $evidence.failureStage = $stage
    $evidence.failureType = $_.Exception.GetType().Name
    $evidence.failureMessage = $_.Exception.Message
    foreach ($name in @($serviceName, $unauthorizedServiceName)) {
        try {
            $snapshot = Get-ServiceSnapshot -Name $name
            if ($snapshot.state -ne 'ABSENT') {
                $evidence.services.Add($snapshot)
            }
        }
        catch {
            $evidence.cleanup.errors.Add("Failure service snapshot failed for $name ($($_.Exception.GetType().Name)): $($_.Exception.Message)")
        }
    }
}
finally {
    Remove-TemporaryNetworkServiceRules
    $evidence.cleanup.temporaryAclRulesRemoved = $temporaryNetworkServiceRules.Count -eq 0 -and
        $evidence.cleanup.errors.Count -eq 0
    for ($index = $knownServices.Count - 1; $index -ge 0; $index--) {
        $name = $knownServices[$index]
        try {
            Stop-And-DeleteService -Name $name
        }
        catch {
            $evidence.cleanup.errors.Add("Service cleanup failed for $name ($($_.Exception.GetType().Name)): $($_.Exception.Message)")
        }
    }

    $allServicesAbsent = $true
    foreach ($name in @($serviceName, $unauthorizedServiceName)) {
        $state = Get-ServiceState -Name $name
        if ($state -ne 'ABSENT') {
            $allServicesAbsent = $false
            $evidence.cleanup.residualResources += "service:${name}:$state"
        }
    }
    $evidence.cleanup.serviceRemoved = (Get-ServiceState -Name $serviceName) -eq 'ABSENT'
    $evidence.cleanup.unauthorizedServiceRemoved = (Get-ServiceState -Name $unauthorizedServiceName) -eq 'ABSENT'

    if ((Test-Path -LiteralPath $dataDirectory -PathType Container)) {
        $temporaryArtifacts = @(Get-ChildItem -LiteralPath $dataDirectory -File -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -match '\.(tmp|bak|bad)$' })
        $evidence.cleanup.temporaryFilesAbsentBeforeRootRemoval = $temporaryArtifacts.Count -eq 0
        $evidence.cleanup.managedArtifactsBeforeRootRemoval = @($temporaryArtifacts | ForEach-Object { $_.Name })
    }

    if ($allServicesAbsent -and (Test-Path -LiteralPath $root)) {
        try {
            $runnerSid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
            & icacls.exe $root /grant "*${runnerSid}:(OI)(CI)(F)" /T /C | Out-Null
            if ($LASTEXITCODE -ne 0) {
                throw "Failed to grant the test runner cleanup access (icacls exit $LASTEXITCODE)."
            }
            Remove-Item -LiteralPath $root -Recurse -Force
            $evidence.cleanup.testRootRemoved = -not (Test-Path -LiteralPath $root)
        }
        catch {
            $evidence.cleanup.errors.Add("Test root cleanup failed for $root ($($_.Exception.GetType().Name)): $($_.Exception.Message)")
        }
    }
    elseif (Test-Path -LiteralPath $root) {
        $evidence.cleanup.residualResources += "directory:$root"
    }

    if ($allServicesAbsent -and (Test-Path -LiteralPath $probeFullPath)) {
        try {
            Remove-Item -LiteralPath $probeFullPath -Recurse -Force
            $evidence.cleanup.probeDirectoryRemoved = -not (Test-Path -LiteralPath $probeFullPath)
        }
        catch {
            $evidence.cleanup.errors.Add("Probe directory cleanup failed for $probeFullPath ($($_.Exception.GetType().Name)): $($_.Exception.Message)")
        }
    }
    else {
        $evidence.cleanup.probeDirectoryRemoved = -not (Test-Path -LiteralPath $probeFullPath)
        if (Test-Path -LiteralPath $probeFullPath) {
            $evidence.cleanup.residualResources += "directory:$probeFullPath"
        }
    }

    $evidence.completedUtc = [DateTime]::UtcNow.ToString('O')
    try {
        $evidence | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $nativeEvidencePath -Encoding utf8
        @(
            "status=$($evidence.status)"
            "serviceRemoved=$($evidence.cleanup.serviceRemoved)"
            "unauthorizedServiceRemoved=$($evidence.cleanup.unauthorizedServiceRemoved)"
            "temporaryAclRulesRemoved=$($evidence.cleanup.temporaryAclRulesRemoved)"
            "testRootRemoved=$($evidence.cleanup.testRootRemoved)"
            "probeDirectoryRemoved=$($evidence.cleanup.probeDirectoryRemoved)"
            "residualResources=$($evidence.cleanup.residualResources -join ',')"
            "cleanupErrors=$($evidence.cleanup.errors -join ',')"
        ) | Set-Content -LiteralPath $cleanupEvidencePath -Encoding utf8
    }
    catch {
        if ($null -eq $failure) {
            $failure = $_
        }
    }
}

if ($null -ne $failure -or
    $evidence.status -ne 'Passed' -or
    $evidence.cleanup.errors.Count -gt 0 -or
    $evidence.cleanup.residualResources.Count -gt 0 -or
    -not $evidence.cleanup.serviceRemoved -or
    -not $evidence.cleanup.unauthorizedServiceRemoved -or
    -not $evidence.cleanup.temporaryAclRulesRemoved -or
    -not $evidence.cleanup.testRootRemoved -or
    -not $evidence.cleanup.probeDirectoryRemoved) {
    $failureType = if ($null -ne $failure) { $failure.Exception.GetType().Name } else { 'AcceptanceOrCleanupFailed' }
    throw "Windows LocalService credential-store acceptance failed ($failureType). Evidence: $nativeEvidencePath"
}

Write-Output "Windows LocalService credential-store acceptance passed. Evidence: $nativeEvidencePath"
