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
    $pythonCandidates = @(
        (Join-Path $repoRoot '.deps\native-tool-venv\Scripts\python.exe'),
        (Get-Command python -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source)
    ) | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -Unique
    if ($pythonCandidates.Count -eq 0) {
        throw 'python not found'
    }
    & $pythonCandidates[0] -m unittest discover -s (Join-Path $repoRoot 'client\tools\bundle') -p 'test_*.py' -v
    if ($LASTEXITCODE -ne 0) { throw 'bundle tool tests failed' }
}