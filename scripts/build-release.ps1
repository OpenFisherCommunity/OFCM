#Requires -Version 7.2
[CmdletBinding()]
param([string]$Python = 'python')
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$output = Join-Path $repo 'artifacts/release'
if (Test-Path -LiteralPath $output) { throw "Choose a clean checkout. Output exists: $output" }
Push-Location $repo
try {
    & ./scripts/check-public-tree.ps1
    $null = [IO.Directory]::CreateDirectory($output)
    foreach ($target in 'Client','Sdk') {
        $name = "OFCM-$target-win-x64"
        & ./client/scripts/package.ps1 -Target $target -ArtifactName $name -Python $Python -CompileContracts:($target -eq 'Client')
        & ./client/scripts/test-package.ps1 "artifacts/$name.zip"
        if ($LASTEXITCODE) { throw "Verification failed for $target" }
        $manifest = Get-Content "artifacts/$name/ofcm-package.json" -Raw | ConvertFrom-Json
        if ($manifest.target -cne $target -or $manifest.files.path -match '(^|/)(UnityEngine[^/]*|Il2Cppmscorlib)\.dll$') {
            throw "Unexpected distribution or compile reference in $target"
        }
        $pin = Get-Content 'server/overlay/upstream.lock.json' -Raw | ConvertFrom-Json
        $compat = Get-Content 'server/overlay/compatibility.json' -Raw | ConvertFrom-Json
        if ($compat.schema -ne 1 -or $compat.component -cne 'ofcm' -or
            $compat.apiVersion -cne $manifest.apiVersion -or $compat.gameVersion -cne $manifest.gameVersion -or
            $compat.requires.rf4ssHostApi -cne '>=1 <2' -or $compat.requires.gameVersion -cne $pin.gameClientVersion) {
            throw "Invalid OFCM compatibility manifest"
        }
        if ($manifest.compatibility.schema -ne 1 -or $manifest.compatibility.ofcmCommit -cne (git rev-parse HEAD) -or
            $manifest.compatibility.simulatorCommit -cne $pin.commit -or $manifest.compatibility.stock -cne $pin.stableRelease -or
            $manifest.gameVersion -cne $pin.gameClientVersion) { throw "Mismatched Hub identity for $target" }
        Copy-Item -LiteralPath "artifacts/$name.zip" -Destination $output
    }
    $overlay = Join-Path $output 'OFCM-ServerOverlay.zip'
    git archive --format=zip -o $overlay HEAD -- LICENSE server/overlay docs/SERVER_OVERLAY.md
    if ($LASTEXITCODE) { throw 'Overlay archive failed' }
    $zip = [IO.Compression.ZipFile]::OpenRead($overlay)
    try {
        foreach ($path in 'apply.ps1','patches/core.patch','upstream.lock.json','compatibility.json','files/cmd/ofcm-gateway/main.go') {
            if (!$zip.GetEntry("server/overlay/$path")) { throw "Missing Overlay file: $path" }
        }
    } finally { $zip.Dispose() }
    Get-ChildItem -LiteralPath $output -Filter '*.zip' -File | Sort-Object Name | ForEach-Object {
        (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + $_.Name
    } | Set-Content "$output/SHA256SUMS.txt" -Encoding ascii
} finally {
    Pop-Location
}
