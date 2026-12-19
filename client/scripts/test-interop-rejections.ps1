#Requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Archive)
$ErrorActionPreference = 'Stop'
$original = (Resolve-Path -LiteralPath $Archive).Path
& "$PSScriptRoot/test-interop-package.ps1" $original

function Test-Rejection([string]$Reason, [scriptblock]$Change) {
    $copy = Join-Path ([IO.Path]::GetTempPath()) ('interop-check-' + [guid]::NewGuid() + '.zip')
    [IO.File]::Copy($original, $copy)
    try {
        $zip = [IO.Compression.ZipFile]::Open($copy, 'Update')
        try { & $Change $zip } finally { $zip.Dispose() }
        try { & "$PSScriptRoot/test-interop-package.ps1" $copy }
        catch { Write-Host "Rejected $Reason ($($_.Exception.Message))"; return }
        throw "Accepted invalid interop package: $Reason"
    } finally { [IO.File]::Delete($copy) }
}

function Set-TextEntry($Zip, $Name, $Text) {
    $entry = $Zip.GetEntry($Name)
    if ($entry) { $entry.Delete() }
    $stream = $Zip.CreateEntry($Name).Open()
    try { $stream.Write([Text.Encoding]::UTF8.GetBytes($Text)) } finally { $stream.Dispose() }
}

Test-Rejection 'unlisted sibling' { param($zip) Set-TextEntry $zip 'another/readme.txt' 'extra' }
Test-Rejection 'duplicate' { param($zip) $null = $zip.CreateEntry('LICENSE') }
Test-Rejection 'path traversal' { param($zip) Set-TextEntry $zip '../test.dll' 'extra' }
Test-Rejection 'license change' { param($zip) Set-TextEntry $zip 'LICENSE' 'changed' }
Test-Rejection 'missing transitive dependency' { param($zip) $zip.GetEntry('BepInEx/interop/Il2CppSystem.Xml.dll').Delete() }
Test-Rejection 'link entry' { param($zip) $zip.GetEntry('LICENSE').ExternalAttributes = 0x400 }
Test-Rejection 'changed assembly and matching manifest hash' {
    param($zip)
    $path = 'BepInEx/interop/Il2CppSystem.Xml.dll'
    $reader = [IO.StreamReader]::new($zip.GetEntry('ofcm-interop.json').Open())
    try { $manifest = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
    $record = $manifest.files | Where-Object path -CEQ $path
    $record.bytes = 3
    $record.sha256 = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes('bad'))).ToLowerInvariant()
    Set-TextEntry $zip $path 'bad'
    Set-TextEntry $zip 'ofcm-interop.json' ($manifest | ConvertTo-Json -Depth 8)
}
