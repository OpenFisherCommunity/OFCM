#Requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Archive)

$ErrorActionPreference = 'Stop'
$archivePath = (Resolve-Path -LiteralPath $Archive).Path
$temp = Join-Path ([IO.Path]::GetTempPath()) ('OFCM interop ' + [guid]::NewGuid())
try {
    [IO.Compression.ZipFile]::ExtractToDirectory($archivePath, $temp)
    $manifestPath = Join-Path $temp 'ofcm-interop.json'
    if (!(Test-Path -LiteralPath $manifestPath -PathType Leaf)) { throw 'Missing ofcm-interop.json' }
    $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    if ($manifest.schema -ne 1 -or $manifest.component -cne 'ofcm-interop' -or
        $manifest.target -cne 'Interop' -or $manifest.platform -cne 'win-x64' -or
        $manifest.gameVersion -cne '4.0.25034' -or $manifest.unityVersion -cne '2022.3.62f3' -or
        $manifest.bepInExVersion -cne '6.0.0-be.793+dbc82f0') { throw 'Invalid interop contract' }
    $required = @($manifest.requiredInterop)
    if ($required.Count -ne 13 -or ($required | Sort-Object -Unique).Count -ne 13) { throw 'Invalid required interop list' }
    $files = @($manifest.files)
    $expected = @('LICENSE') + @($required | ForEach-Object { 'BepInEx/interop/' + $_ })
    if (@(Compare-Object -ReferenceObject (@($files.path) | Sort-Object) -DifferenceObject ($expected | Sort-Object)).Count) { throw 'Unexpected interop inventory' }
    foreach ($file in $files) {
        if ($file.path -match '(?i)(global-metadata\.dat|GameAssembly\.dll|^rf4_x64_Data/|^BepInEx/unity-libs/)' -or
            $file.path -match '(^|/)\.\.?(/|$)' -or $file.path -match '\\') { throw "Forbidden path: $($file.path)" }
        $full = Join-Path $temp ($file.path -replace '/', '\')
        if (!(Test-Path -LiteralPath $full -PathType Leaf) -or (Get-Item -LiteralPath $full).Length -ne $file.bytes -or
            (Get-FileHash -LiteralPath $full -Algorithm SHA256).Hash.ToLowerInvariant() -cne $file.sha256) {
            throw "Inventory mismatch: $($file.path)"
        }
    }
    $zip = [IO.Compression.ZipFile]::OpenRead($archivePath)
    try {
        $entries = $zip.Entries
        $names = @($entries | ForEach-Object FullName)
        if ($names -contains 'global-metadata.dat' -or $names -contains 'GameAssembly.dll' -or
            $names -match '(?i)rf4_x64_Data|BepInEx/unity-libs') { throw 'Game-derived files are present' }
    } finally { $zip.Dispose() }
    Write-Host "Interop package verified: $($required.Count) assemblies, no game metadata."
} finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Recurse -Force }
}
