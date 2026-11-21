[CmdletBinding()]
param(
    [switch]$SkipServer,
    [switch]$SkipBundle
)

$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))

& (Join-Path $PSScriptRoot 'check-public-tree.ps1')
& (Join-Path $PSScriptRoot 'verify-client.ps1')

if (-not $SkipServer) {
    & (Join-Path $repoRoot 'server\overlay\verify.ps1')
}

if (-not $SkipBundle) {
    $python = Get-Command python -ErrorAction SilentlyContinue
    if (-not $python) {
        throw 'python not found'
    }
    & $python.Source -m unittest discover -s (Join-Path $repoRoot 'client\tools\bundle') -p 'test_*.py' -v
    if ($LASTEXITCODE -ne 0) { throw 'bundle tool tests failed' }
}