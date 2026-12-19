[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Target,
    [switch]$CheckOnly
)

$ErrorActionPreference = 'Stop'
$overlayRoot = [IO.Path]::GetFullPath($PSScriptRoot)
$lockPath = Join-Path $overlayRoot 'upstream.lock.json'
$lock = Get-Content -LiteralPath $lockPath -Raw | ConvertFrom-Json
$compatibilityPath = Join-Path $overlayRoot 'compatibility.json'
if (-not (Test-Path -LiteralPath $compatibilityPath)) {
    throw "Overlay compatibility manifest not found: $compatibilityPath"
}
$compatibility = Get-Content -LiteralPath $compatibilityPath -Raw | ConvertFrom-Json
if ($compatibility.schema -ne 1 -or $compatibility.component -ne 'ofcm' -or
    $compatibility.apiVersion -notmatch '^[0-9]+\.[0-9]+\.[0-9]+$' -or
    $compatibility.gameVersion -ne $lock.gameClientVersion -or
    $compatibility.requires.rf4ssHostApi -ne '>=1 <2' -or
    $compatibility.requires.gameVersion -ne $lock.gameClientVersion -or
    @($compatibility.capabilities).Count -eq 0) {
    throw 'Invalid OFCM compatibility manifest or mismatch with upstream.lock.json'
}
$targetPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Target)
$patchPath = Join-Path $overlayRoot $lock.patch
$sourceRoot = [IO.Path]::GetFullPath((Join-Path $overlayRoot $lock.files))

if (-not (Test-Path -LiteralPath (Join-Path $targetPath '.git'))) {
    throw "Target is not a Git checkout: $targetPath"
}
if (-not (Test-Path -LiteralPath $patchPath)) {
    throw "Overlay patch not found: $patchPath"
}

$head = (& git -C $targetPath rev-parse HEAD | Out-String).Trim()
if ($LASTEXITCODE -ne 0) {
    throw "Unable to read target HEAD: $targetPath"
}
if ($head -ne $lock.commit) {
    throw "Upstream commit mismatch. expected=$($lock.commit) actual=$head"
}

$dirty = @(& git -C $targetPath status --porcelain --untracked-files=no)
if ($LASTEXITCODE -ne 0) {
    throw "Unable to inspect target worktree: $targetPath"
}
if ($dirty.Count -gt 0) {
    throw "Target worktree has tracked changes. Apply OFCM to a clean checkout."
}

& git -C $targetPath apply --check --whitespace=nowarn $patchPath
if ($LASTEXITCODE -ne 0) {
    throw "Overlay patch does not apply cleanly to $head"
}
if ($CheckOnly) {
    Write-Host "Overlay is compatible with $head"
    exit 0
}

# The exact commit was checked above. Apply directly so a rebased patch cannot
# silently fall back to a merge against a different index version.
& git -C $targetPath apply --whitespace=nowarn $patchPath
if ($LASTEXITCODE -ne 0) {
    throw "Overlay patch failed. Inspect the target worktree before retrying."
}

$sourcePrefix = $sourceRoot.TrimEnd('\') + '\'
Get-ChildItem -LiteralPath $sourceRoot -Recurse -File | ForEach-Object {
    $relative = $_.FullName.Substring($sourcePrefix.Length)
    $destination = [IO.Path]::GetFullPath((Join-Path $targetPath $relative))
    if (-not $destination.StartsWith($targetPath, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Overlay file escaped target: $relative"
    }
    New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
    Copy-Item -LiteralPath $_.FullName -Destination $destination -Force
}

Write-Host "OFCM overlay applied."
Write-Host "Upstream: $($lock.repository)@$($lock.commit)"
Write-Host "Target:   $targetPath"
Write-Host "Next:     go test -count=1 ./..."
