#Requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Archive)

$ErrorActionPreference = 'Stop'
$contract = Get-Content -LiteralPath "$PSScriptRoot/../tools/Rf4.Ofcm.Cli/runtime-requirements.json" -Raw | ConvertFrom-Json
$required = @($contract.requiredInterop)
$expected = @('LICENSE') + @($required | ForEach-Object { 'BepInEx/interop/' + $_ })

function Assert-ExactList([string[]]$Actual, [string[]]$Expected, [string]$Label) {
    if ($Actual.Count -ne $Expected.Count -or
        @($Actual | Sort-Object -Unique).Count -ne $Expected.Count -or
        @($Expected | Where-Object { $_ -cnotin $Actual }).Count) { throw "Unexpected $Label" }
}

function Read-Entry($Entry) {
    # Read exactly the bounded central-directory size. Never extract paths from an untrusted ZIP.
    $bytes = [byte[]]::new($Entry.Length)
    $stream = $Entry.Open()
    try {
        $read = 0
        while ($read -lt $bytes.Length) {
            $count = $stream.Read($bytes, $read, $bytes.Length - $read)
            if (!$count) { throw 'Truncated ZIP entry' }
            $read += $count
        }
        if ($stream.ReadByte() -ne -1) { throw 'Oversized ZIP entry' }
        return ,$bytes
    } finally { $stream.Dispose() }
}

function Get-References([string]$Name, [byte[]]$Bytes) {
    $inputStream = [IO.MemoryStream]::new($Bytes, $false)
    $pe = [Reflection.PortableExecutable.PEReader]::new($inputStream)
    try {
        $reader = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
        if (!$reader.IsAssembly -or $reader.GetString($reader.GetAssemblyDefinition().Name) + '.dll' -cne $Name) {
            throw "Assembly identity mismatch: $Name"
        }
        foreach ($handle in $reader.AssemblyReferences) {
            $reader.GetString($reader.GetAssemblyReference($handle).Name) + '.dll'
        }
    } finally { $pe.Dispose(); $inputStream.Dispose() }
}

$zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Archive).Path)
try {
    Assert-ExactList @($zip.Entries.FullName) ($expected + 'ofcm-interop.json') 'ZIP inventory'
    $total = 0L
    foreach ($entry in $zip.Entries) {
        $total += $entry.Length
        $type = ($entry.ExternalAttributes -shr 16) -band 0xf000
        if ($entry.Length -le 0 -or $entry.Length -gt 128MB -or $total -gt 256MB -or
            ($entry.Name -eq 'ofcm-interop.json' -and $entry.Length -gt 64KB) -or
            $type -notin @(0,0x8000) -or ($entry.ExternalAttributes -band 0x410)) {
            throw "Invalid ZIP entry: $($entry.FullName)"
        }
    }
    $json = [Text.UTF8Encoding]::new($false, $true).GetString((Read-Entry $zip.GetEntry('ofcm-interop.json')))
    $manifest = $json | ConvertFrom-Json -Depth 8
    if ($manifest.schema -ne 1 -or $manifest.component -cne 'ofcm-interop' -or
        $manifest.target -cne 'Interop' -or $manifest.platform -cne 'win-x64' -or
        $manifest.gameVersion -cne $contract.gameVersion -or
        $manifest.unityVersion -cne $contract.unityVersion -or $manifest.bepInExVersion -cne $contract.bepInExVersion) {
        throw 'Invalid interop contract'
    }
    Assert-ExactList @($manifest.requiredInterop) $required 'assembly list'
    Assert-ExactList @($manifest.files.path) $expected 'manifest inventory'
    $references = @{}
    foreach ($file in $manifest.files) {
        $entry = $zip.GetEntry($file.path)
        $bytes = Read-Entry $entry
        $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)).ToLowerInvariant()
        if ($file.component -cne 'interop' -or $entry.Length -ne $file.bytes -or $hash -cne $file.sha256) {
            throw "Inventory mismatch: $($file.path)"
        }
        if ($entry.Name -eq 'LICENSE') {
            if ($hash -ne (Get-FileHash -LiteralPath "$PSScriptRoot/../../LICENSE").Hash) { throw 'Unexpected license' }
            continue
        }
        $references[$entry.Name] = @(Get-References $entry.Name $bytes)
    }
    # Follow references from the minimum OFCM API set. A newly introduced dependency
    # or an unrelated assembly requires review of the inventory before publication.
    $closure = @($contract.interopRoots)
    for ($i = 0; $i -lt $closure.Count; $i++) {
        $name = $closure[$i]
        if ($name -cnotin $required) { throw "Unresolved interop assembly: $name" }
        foreach ($ref in $references[$name]) {
            if ($ref -cnotin $closure -and $ref -cnotin $contract.providedByClient) { $closure += $ref }
        }
    }
    Assert-ExactList $closure $required 'interop dependency closure'
    Write-Host "Interop package verified: $($closure.Count) assemblies, $total uncompressed bytes."
} finally { $zip.Dispose() }
