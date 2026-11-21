param(
    [string]$Destination = (Join-Path $PSScriptRoot '..\.deps\bepinex-be793')
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$version = '6.0.0-be.793+dbc82f0'
$url = 'https://builds.bepinex.dev/projects/bepinex_be/793/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793%2Bdbc82f0.zip'

$destinationPath = [IO.Path]::GetFullPath($Destination)
$zipPath = Join-Path $destinationPath 'BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793+dbc82f0.zip'
$extractedPath = Join-Path $destinationPath 'extracted'
$markerPath = Join-Path $extractedPath 'BepInEx\core\BepInEx.Unity.IL2CPP.dll'

New-Item -ItemType Directory -Path $destinationPath -Force | Out-Null

if (-not (Test-Path -LiteralPath $zipPath)) {
    Write-Host "Downloading BepInEx $version..."
    Invoke-WebRequest -Uri $url -OutFile $zipPath -TimeoutSec 180
}

if (-not (Test-Path -LiteralPath $markerPath)) {
    Write-Host "Extracting BepInEx $version..."
    New-Item -ItemType Directory -Path $extractedPath -Force | Out-Null
    Expand-Archive -LiteralPath $zipPath -DestinationPath $extractedPath -Force
}

Write-Host "BepInEx root: $extractedPath"
Write-Host "Plugin reference: $markerPath"
