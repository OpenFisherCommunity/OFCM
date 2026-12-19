[CmdletBinding()]
param(
    [string]$Repository = 'https://github.com/OpenFisherCommunity/rf4_server_simulator',
    [string]$Commit = '',
    [switch]$Keep
)

$ErrorActionPreference = 'Stop'
$overlayRoot = [IO.Path]::GetFullPath($PSScriptRoot)
. (Join-Path $overlayRoot 'checkout.ps1')
if ([string]::IsNullOrWhiteSpace($Commit)) { $Commit = 'main' }

$tempRoot = Join-Path ([IO.Path]::GetTempPath()) ('ofcm-overlay-verify-' + [Guid]::NewGuid().ToString('N'))
$checkout = Join-Path $tempRoot 'rf4_server_simulator'

try {
    New-Item -ItemType Directory -Path $tempRoot -Force | Out-Null
    New-OfcmCheckout $Repository $Commit $checkout
    Push-Location $checkout
    try {
        & go test -count=1 -p 2 -parallel 2 ./...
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
