#Requires -Version 7.2
[CmdletBinding()]
param([string]$Python = 'python', [string]$UpstreamCommit = '',
    [string]$Repository = 'https://github.com/OpenFisherCommunity/rf4_server_simulator')
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$output = Join-Path $repo 'artifacts/release'
if (Test-Path -LiteralPath $output) { throw "Choose a clean checkout. Output exists: $output" }
Push-Location $repo
try {
    & ./scripts/check-public-tree.ps1
    . ./server/overlay/contract.ps1
    & ./scripts/test-compatibility.ps1
    $null = [IO.Directory]::CreateDirectory($output)
    foreach ($target in 'Client','Sdk') {
        $name = "OFCM-$target-win-x64"
        & ./client/scripts/package.ps1 -Target $target -ArtifactName $name -Python $Python -UpstreamCommit $UpstreamCommit -CompileContracts:($target -eq 'Client')
        & ./client/scripts/test-package.ps1 "artifacts/$name.zip"
        if ($LASTEXITCODE) { throw "Verification failed for $target" }
        $manifest = Get-Content "artifacts/$name/ofcm-package.json" -Raw | ConvertFrom-Json
        if ($manifest.target -cne $target -or $manifest.files.path -match '(^|/)(UnityEngine[^/]*|Il2Cppmscorlib)\.dll$') {
            throw "Unexpected distribution or compile reference in $target"
        }
        $pin = Get-Content 'server/overlay/upstream.lock.json' -Raw | ConvertFrom-Json
        $compat = Read-OfcmContract -Api $manifest.apiVersion -Game $manifest.gameVersion
        if ($manifest.compatibility.rf4ssHostApi -cne $compat.requires.rf4ssHostApi -or
            $manifest.compatibility.ofcmApi -cne $manifest.apiVersion -or
            ($manifest.compatibility.capabilities -join ',') -cne ($compat.capabilities -join ',')) {
            throw "Mismatched OFCM contract for $target"
        }
        $expectedSimulatorCommit = if ($UpstreamCommit) { $UpstreamCommit } else { $pin.commit }
        if ($manifest.compatibility.schema -ne 1 -or $manifest.compatibility.ofcmCommit -cne (git rev-parse HEAD) -or
            $manifest.compatibility.simulatorCommit -cne $expectedSimulatorCommit -or $manifest.compatibility.stock -cne $pin.stableRelease -or
            $manifest.gameVersion -cne $pin.gameClientVersion) { throw "Mismatched Hub identity for $target" }
        Copy-Item -LiteralPath "artifacts/$name.zip" -Destination $output
    }
    $overlay = Join-Path $output 'OFCM-ServerOverlay.zip'
    git archive --format=zip -o $overlay HEAD -- LICENSE server/overlay docs/SERVER_OVERLAY.md
    if ($LASTEXITCODE) { throw 'Overlay archive failed' }
    $zip = [IO.Compression.ZipFile]::OpenRead($overlay)
    try {
        foreach ($path in 'apply.ps1','contract.ps1','checkout.ps1','patches/core.patch','upstream.lock.json','compatibility.json','files/cmd/ofcm-gateway/main.go') {
            if (!$zip.GetEntry("server/overlay/$path")) { throw "Missing Overlay file: $path" }
        }
    } finally { $zip.Dispose() }
    & ./scripts/build-server.ps1 -Output $output -Repository $Repository -Commit $UpstreamCommit
    Get-ChildItem -LiteralPath $output -File | Sort-Object Name | ForEach-Object {
        (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + $_.Name
    } | Set-Content "$output/SHA256SUMS.txt" -Encoding ascii
} finally {
    Pop-Location
}
