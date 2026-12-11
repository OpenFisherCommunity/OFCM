param(
    [string]$Configuration = 'Release',
    [switch]$IncludeSampleMod,
    [switch]$IncludeMetadata,
    [switch]$SkipInterop,
    [string]$ArtifactName = 'OFCM-BepInEx-win-x64-0.8.0',
    [string]$UnityInteropRoot = '',
    [string]$MetadataSource = ''
)

$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$clientRoot = Join-Path $repoRoot 'client'
if ([string]::IsNullOrWhiteSpace($UnityInteropRoot)) {
    $UnityInteropRoot = Join-Path $clientRoot '.deps\interop-rf4-4.0.25034'
}
$bepInExRoot = Join-Path $clientRoot '.deps\bepinex-be793\extracted'
$artifactRoot = Join-Path $repoRoot (Join-Path 'artifacts' $ArtifactName)

if (-not (Test-Path -LiteralPath (Join-Path $bepInExRoot 'BepInEx\core\BepInEx.Unity.IL2CPP.dll'))) {
    & (Join-Path $PSScriptRoot 'fetch-bepinex.ps1') -Destination (Join-Path $clientRoot '.deps\bepinex-be793')
}

if (-not (Test-Path -LiteralPath (Join-Path $UnityInteropRoot 'UnityEngine.CoreModule.dll'))) {
    throw "RF4 interop assemblies not found: $UnityInteropRoot"
}

if (Test-Path -LiteralPath $artifactRoot) {
    throw "Artifact already exists: $artifactRoot. Move or remove it explicitly before packaging again."
}

$solution = Join-Path $clientRoot 'OFCM.sln'
$dotnet = 'C:\Program Files\dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet)) {
    $dotnet = (Get-Command dotnet -ErrorAction Stop).Source
}
$env:UnityInteropRoot = $UnityInteropRoot
& $dotnet build $solution -c $Configuration -t:Rebuild -p:DebugType=None -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) {
    throw "dotnet build failed with exit code $LASTEXITCODE"
}

New-Item -ItemType Directory -Path $artifactRoot -Force | Out-Null
Copy-Item -Path (Join-Path $bepInExRoot '*') -Destination $artifactRoot -Recurse -Force

$pluginSource = Join-Path $clientRoot "src\Rf4.Ofcm.BepInEx\bin\$Configuration\net6.0"
$pluginTarget = Join-Path $artifactRoot 'BepInEx\plugins\OFCM'
New-Item -ItemType Directory -Path $pluginTarget -Force | Out-Null
foreach ($name in @('Rf4.Ofcm.BepInEx.dll', 'Rf4.Ofcm.Api.dll', 'Rf4.Ofcm.Core.dll')) {
    Copy-Item -LiteralPath (Join-Path $pluginSource $name) -Destination $pluginTarget -Force
}

$cliSource = Join-Path $clientRoot "tools\Rf4.Ofcm.Cli\bin\$Configuration\net10.0"
$cliTarget = Join-Path $artifactRoot 'tools\ofcm'
New-Item -ItemType Directory -Path $cliTarget -Force | Out-Null
Copy-Item -Path (Join-Path $cliSource '*') -Destination $cliTarget -Recurse -Force

if (-not $SkipInterop) {
    if (-not (Test-Path -LiteralPath (Join-Path $UnityInteropRoot 'Assembly-CSharp.dll'))) {
        throw "Generated interop assemblies not found: $UnityInteropRoot"
    }
    $interopTarget = Join-Path $artifactRoot 'BepInEx\interop'
    New-Item -ItemType Directory -Path $interopTarget -Force | Out-Null
    Copy-Item -Path (Join-Path $UnityInteropRoot '*') -Destination $interopTarget -Recurse -Force

    $unityLibsSource = Join-Path $clientRoot '.deps\unity-libs-2022.3.62'
    if (Test-Path -LiteralPath $unityLibsSource) {
        $unityLibsTarget = Join-Path $artifactRoot 'BepInEx\unity-libs'
        New-Item -ItemType Directory -Path $unityLibsTarget -Force | Out-Null
        Copy-Item -Path (Join-Path $unityLibsSource '*') -Destination $unityLibsTarget -Recurse -Force
    }
}

$sdkTarget = Join-Path $artifactRoot 'sdk\native\include'
New-Item -ItemType Directory -Path $sdkTarget -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $repoRoot 'sdk\native\include\ofcm_native_api.h') -Destination $sdkTarget -Force
Copy-Item -LiteralPath (Join-Path $repoRoot 'docs\NATIVE_MOD_ABI.md') -Destination (Join-Path $artifactRoot 'NATIVE_MOD_ABI.md') -Force
$nativeSampleTarget = Join-Path $artifactRoot 'sdk\native\samples\basic'
New-Item -ItemType Directory -Path $nativeSampleTarget -Force | Out-Null
Copy-Item -Path (Join-Path $repoRoot 'samples\native-basic\*') -Destination $nativeSampleTarget -Recurse -Force

$configTarget = Join-Path $artifactRoot 'BepInEx\config'
New-Item -ItemType Directory -Path $configTarget -Force | Out-Null
@(
    '[General]',
    'Enabled = true',
    'ModsDirectory = Mods\OFCM',
    'GameVersion = 4.0.25034',
    'StartupRegion = CN',
    '',
    '[Diagnostics]',
    'EnableGameProbe = true',
    'SessionEndpointLabel = private-or-mock',
    '',
    '[Negotiation]',
    'Enabled = false',
    'HandshakeUrl =',
    'AuthToken =',
    'TimeoutSeconds = 180',
    'PollMilliseconds = 500',
    'LogTokenCandidates = false',
    'ServerCertificateSha256 =',
    'AllowUntrustedServerCertificate = false'
) | Set-Content -LiteralPath (Join-Path $configTarget 'community.ofcm.loader.cfg') -Encoding utf8

if ($IncludeSampleMod) {
    $sampleSource = Join-Path $clientRoot "samples\Rf4.Ofcm.SampleMod\bin\$Configuration\net6.0"
    $sampleTarget = Join-Path $artifactRoot 'Mods\OFCM\community.ofcm.sample'
    New-Item -ItemType Directory -Path $sampleTarget -Force | Out-Null
    foreach ($name in @('Rf4.Ofcm.SampleMod.dll', 'Rf4.Ofcm.SampleMod.deps.json', 'mod.json')) {
        Copy-Item -LiteralPath (Join-Path $sampleSource $name) -Destination $sampleTarget -Force
    }
    New-Item -ItemType Directory -Path (Join-Path $sampleTarget 'content') -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $sampleSource 'content\items.json') -Destination (Join-Path $sampleTarget 'content') -Force
}

if ($IncludeMetadata) {
    if ([string]::IsNullOrWhiteSpace($MetadataSource)) {
        throw 'IncludeMetadata requires an explicit -MetadataSource path.'
    }
    if (-not (Test-Path -LiteralPath $MetadataSource)) {
        throw "Metadata source not found: $MetadataSource"
    }
    $metadataTarget = Join-Path $artifactRoot 'rf4_x64_Data\il2cpp_data\Metadata'
    New-Item -ItemType Directory -Path $metadataTarget -Force | Out-Null
    Copy-Item -LiteralPath $MetadataSource -Destination (Join-Path $metadataTarget 'global-metadata.dat') -Force
}

$noticeLines = @(
    'OFCM (OpenFisherCommunityMods) BepInEx staging package 0.8.0',
    '',
    'THIS PACKAGE MUST ONLY BE USED WITH rf4mock OR A PRIVATE SERVER CLIENT.',
    '',
    '1. Use a disposable copy of the game directory.',
    '2. Copy this package into that game directory.',
    '3. Before launching, set RF4_OFCM_PRIVATE_SERVER_ONLY=1.',
    '4. The package includes Enabled=true in plugin config.',
    '5. Review BepInEx\LogOutput.log.',
    '',
    'Requires BepInEx 6.0.0-be.793 and restored metadata v31.',
    'Game API supports Scene, PlayerState, PlayerProfile, RigState,',
    'session lifecycle, fishing phase, bite, fight and round-end events.',
    '',
    'OFCM 0.8 adds managed/native/declarative runtimes, player-scoped item isolation,',
    'typed item/gear/map/asset registration,',
    'third-party managed/native library paths, AssetBundle dependencies,',
    'SHA-256 and Unity-version verification, map data/POI passthrough,',
    'a Harmony chat command bridge, deterministic content hashes,',
    'token-bound HTTPS content negotiation and realtime admission.',
    '',
    'Bundle authors should run tools/bundle/ofcm_bundle.py validate and manifest.',
    'Native scene mods must run tools/ofcm/Rf4.Ofcm.Cli.exe native apply before launch.',
    'Always pass -region to rf4_x64.exe for native scene packages (for example: -region CN).'
)
$noticeLines | Set-Content -LiteralPath (Join-Path $artifactRoot 'PRIVATE_SERVER_ONLY.txt') -Encoding utf8

$zipPath = "$artifactRoot.zip"
if (Test-Path -LiteralPath $zipPath) {
    throw "Zip already exists: $zipPath. Move or remove it explicitly before packaging again."
}
Compress-Archive -LiteralPath $artifactRoot -DestinationPath $zipPath -CompressionLevel Optimal
Write-Host "Artifact: $artifactRoot"
Write-Host "Zip:      $zipPath"
