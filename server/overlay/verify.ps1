[CmdletBinding()]
param(
    [string]$Repository = 'https://github.com/OpenFisherCommunity/rf4_server_simulator',
    [string]$Commit = '',
    [switch]$Keep
)

$ErrorActionPreference = 'Stop'
$overlayRoot = [IO.Path]::GetFullPath($PSScriptRoot)
$lock = Get-Content -LiteralPath (Join-Path $overlayRoot 'upstream.lock.json') -Raw | ConvertFrom-Json
if ([string]::IsNullOrWhiteSpace($Commit)) {
    $Commit = $lock.commit
}

$tempRoot = Join-Path ([IO.Path]::GetTempPath()) ('ofcm-overlay-verify-' + [Guid]::NewGuid().ToString('N'))
$checkout = Join-Path $tempRoot 'rf4_server_simulator'

try {
    New-Item -ItemType Directory -Path $tempRoot -Force | Out-Null
    & git clone --filter=blob:none --no-checkout $Repository $checkout
    if ($LASTEXITCODE -ne 0) {
        throw "git clone failed"
    }
    & git -C $checkout checkout --detach $Commit
    if ($LASTEXITCODE -ne 0) {
        throw "git checkout failed for $Commit"
    }

    & (Join-Path $overlayRoot 'apply.ps1') -Target $checkout
    if ($LASTEXITCODE -ne 0) {
        throw "Overlay application failed"
    }

    Push-Location $checkout
    try {
        & go test -count=1 ./...
        if ($LASTEXITCODE -ne 0) {
            throw "go test failed"
        }
    }
    finally {
        Pop-Location
    }

    Write-Host "Overlay verification passed: $Commit"
}
finally {
    if ($Keep) {
        Write-Host "Kept verification checkout: $checkout"
    }
    else {
        $resolvedTemp = [IO.Path]::GetFullPath($tempRoot)
        $tempPrefix = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
        if (-not $resolvedTemp.StartsWith($tempPrefix, [StringComparison]::OrdinalIgnoreCase)) {
            throw "Refusing to remove unexpected path: $resolvedTemp"
        }
        if (Test-Path -LiteralPath $resolvedTemp) {
            Remove-Item -LiteralPath $resolvedTemp -Recurse -Force
        }
    }
}
