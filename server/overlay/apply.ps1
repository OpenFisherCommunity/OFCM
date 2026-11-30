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
$targetPath = [IO.Path]::GetFullPath($Target)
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

# git 会把进度/结果写入 stderr；在 Windows PowerShell 5 下配合 Stop 会被当作
# 终止性错误，导致补丁已应用却中断后续文件复制。这里临时降级并自行依据退出码判断。
$previousErrorActionPreference = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
& git -C $targetPath apply --check --whitespace=nowarn $patchPath 2>&1 | ForEach-Object { Write-Host $_ }
$checkExitCode = $LASTEXITCODE
$ErrorActionPreference = $previousErrorActionPreference
if ($checkExitCode -ne 0) {
    throw "Overlay patch does not apply cleanly to $head"
}
if ($CheckOnly) {
    Write-Host "Overlay is compatible with $head"
    exit 0
}

$ErrorActionPreference = 'Continue'
& git -C $targetPath apply --3way --whitespace=nowarn $patchPath 2>&1 | ForEach-Object { Write-Host $_ }
$applyExitCode = $LASTEXITCODE
$ErrorActionPreference = $previousErrorActionPreference
if ($applyExitCode -ne 0) {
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
