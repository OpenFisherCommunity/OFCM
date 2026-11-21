[CmdletBinding()]
param([string]$Configuration = 'Debug')

$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$dotnetCandidates = @(
    'C:\Program Files\dotnet\dotnet.exe',
    (Get-Command dotnet -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source)
) | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -Unique
if ($dotnetCandidates.Count -eq 0) {
    throw 'dotnet executable not found.'
}
$dotnet = $dotnetCandidates[0]
$project = Join-Path $repoRoot 'client\tests\Rf4.Ofcm.Tests\Rf4.Ofcm.Tests.csproj'

& $dotnet build $project -c $Configuration
if ($LASTEXITCODE -ne 0) { throw 'client build failed' }
& $dotnet run --project $project -c $Configuration --no-build
if ($LASTEXITCODE -ne 0) { throw 'client tests failed' }