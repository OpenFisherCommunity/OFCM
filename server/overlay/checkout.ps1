# Use a fresh working tree and byte-identical static data on Windows and Linux.
function New-OfcmCheckout([string]$Repository, [string]$Commit, [string]$Destination) {
    if ($Commit -cnotmatch '\A(?:main|[0-9a-f]{40})\z') { throw 'Expected main or a full RF4SS commit' }
    if (Test-Path -LiteralPath $Destination) { throw "Checkout already exists: $Destination" }
    & git init --quiet $Destination
    if ($LASTEXITCODE) { throw 'git init failed' }
    & git -C $Destination fetch --quiet --depth=1 --no-tags -- $Repository $Commit
    if ($LASTEXITCODE) { throw "Cannot fetch RF4SS $Commit" }
    & git -C $Destination -c core.autocrlf=false checkout --quiet --detach FETCH_HEAD
    if ($LASTEXITCODE) { throw 'RF4SS checkout failed' }
    & git -C $Destination config core.autocrlf false
    if ($LASTEXITCODE) { throw 'Cannot configure checkout' }
    $actual = git -C $Destination rev-parse HEAD
    if ($LASTEXITCODE -or $actual -cnotmatch '\A[0-9a-f]{40}\z' -or ($Commit -cne 'main' -and $actual -cne $Commit)) {
        throw "Unexpected RF4SS checkout: $actual"
    }
    Write-Host "RF4SS checkout: $actual"
    & (Join-Path $PSScriptRoot 'apply.ps1') -Target $Destination
}
