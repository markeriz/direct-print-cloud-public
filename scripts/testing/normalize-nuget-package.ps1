[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$PackagePath
)

$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.IO.Compression
$resolvedPath = (Resolve-Path -LiteralPath $PackagePath).ProviderPath
if ([System.IO.Path]::GetExtension($resolvedPath) -cne '.nupkg') {
    throw 'Only unsigned .nupkg archives can be normalized.'
}

$temporaryPath = "$resolvedPath.$([guid]::NewGuid().ToString('N')).tmp"
$backupPath = "$resolvedPath.$([guid]::NewGuid().ToString('N')).bak"
$sourceStream = $null
$sourceArchive = $null
$targetStream = $null
$targetArchive = $null

try {
    $sourceStream = [System.IO.File]::Open(
        $resolvedPath,
        [System.IO.FileMode]::Open,
        [System.IO.FileAccess]::Read,
        [System.IO.FileShare]::Read)
    $sourceArchive = [System.IO.Compression.ZipArchive]::new(
        $sourceStream,
        [System.IO.Compression.ZipArchiveMode]::Read,
        $true)

    if ($sourceArchive.Entries.FullName -contains '.signature.p7s') {
        throw 'Signed packages cannot be normalized.'
    }

    $targetStream = [System.IO.File]::Open(
        $temporaryPath,
        [System.IO.FileMode]::CreateNew,
        [System.IO.FileAccess]::ReadWrite,
        [System.IO.FileShare]::None)
    $targetArchive = [System.IO.Compression.ZipArchive]::new(
        $targetStream,
        [System.IO.Compression.ZipArchiveMode]::Create,
        $true)

    foreach ($entry in $sourceArchive.Entries) {
        $normalizedEntry = $targetArchive.CreateEntry(
            $entry.FullName,
            [System.IO.Compression.CompressionLevel]::Optimal)
        $normalizedEntry.LastWriteTime = [DateTimeOffset]::new(1980, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
        $normalizedEntry.ExternalAttributes = 0

        $sourceEntryStream = $entry.Open()
        $targetEntryStream = $normalizedEntry.Open()
        try {
            $sourceEntryStream.CopyTo($targetEntryStream)
        }
        finally {
            $targetEntryStream.Dispose()
            $sourceEntryStream.Dispose()
        }
    }

    $targetArchive.Dispose()
    $targetArchive = $null
    $targetStream.Dispose()
    $targetStream = $null
    $sourceArchive.Dispose()
    $sourceArchive = $null
    $sourceStream.Dispose()
    $sourceStream = $null

    [System.IO.File]::Replace($temporaryPath, $resolvedPath, $backupPath)
    Remove-Item -LiteralPath $backupPath
}
finally {
    if ($targetArchive) { $targetArchive.Dispose() }
    if ($targetStream) { $targetStream.Dispose() }
    if ($sourceArchive) { $sourceArchive.Dispose() }
    if ($sourceStream) { $sourceStream.Dispose() }
    if (Test-Path -LiteralPath $temporaryPath) {
        Remove-Item -LiteralPath $temporaryPath
    }
}
