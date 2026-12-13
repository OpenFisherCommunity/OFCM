param(
    [string]$Configuration = 'Release',
    [switch]$IncludeSampleMod,
    [switch]$IncludeMetadata,
    [switch]$SkipInterop,
    [string]$ArtifactName = 'OFCM-BepInEx-win-x64-0.8.0',
    [string]$UnityInteropRoot = '',
    [string]$MetadataSource = '',
    [string]$Python = 'python'
)

# Compatibility entry for local staging. Use package.ps1 directly for release packages.
$ErrorActionPreference = 'Stop'
$PSBoundParameters['ArtifactName'] = $ArtifactName
& "$PSScriptRoot\package.ps1" -Target Staging @PSBoundParameters
