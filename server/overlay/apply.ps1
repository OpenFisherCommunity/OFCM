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
. (Join-Path $overlayRoot 'contract.ps1')
$compatibility = Read-OfcmContract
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
$dirty = @(& git -C $targetPath status --porcelain --untracked-files=normal)
if ($LASTEXITCODE -ne 0) {
    throw "Unable to inspect target worktree: $targetPath"
}
if ($dirty.Count -gt 0) {
    throw "Target worktree has local changes. Apply OFCM to a clean checkout."
}

$hostPath = Join-Path $targetPath 'internal/buildinfo/host.json'
if (Test-Path -LiteralPath $hostPath) {
    Assert-OfcmUpstream $compatibility (Get-Content -LiteralPath $hostPath -Raw | ConvertFrom-Json)
} elseif ($head -cne $lock.commit) {
    throw "RF4SS without a Host contract requires the exact historical baseline: $($lock.commit)"
}

# Check every new file before modifying tracked sources. Never replace local
# files, including ignored ones, even if git apply itself would succeed.
$files = @(Get-ChildItem -LiteralPath $sourceRoot -Recurse -File | ForEach-Object {
    $relative = $_.FullName.Substring($sourceRoot.Length + 1)
    $destination = Join-Path $targetPath $relative
    if (Test-Path -LiteralPath $destination) { throw "Overlay path already exists: $relative" }
    [pscustomobject]@{ Source=$_.FullName; Destination=$destination }
})
& git -C $targetPath apply --check --whitespace=nowarn $patchPath
if ($LASTEXITCODE -ne 0) {
    throw "Overlay patch does not apply cleanly to $head"
}
if ($CheckOnly) {
    Write-Host "Overlay is compatible with $head"
    return
}

& git -C $targetPath apply --whitespace=nowarn $patchPath
if ($LASTEXITCODE -ne 0) {
    throw "Overlay patch failed. Inspect the target worktree before retrying."
}

foreach ($file in $files) {
    New-Item -ItemType Directory -Path (Split-Path -Parent $file.Destination) -Force | Out-Null
    [IO.File]::Copy($file.Source, $file.Destination, $false)
}

Write-Host "OFCM overlay applied."
Write-Host "Upstream: $($lock.repository)@$head"
Write-Host "Target:   $targetPath"
Write-Host "Next:     go test -count=1 ./..."
