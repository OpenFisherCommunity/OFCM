#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Output,
    [string]$Repository = 'https://github.com/OpenFisherCommunity/rf4_server_simulator',
    [string]$Commit = ''
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$overlay = Join-Path $repo 'server/overlay'
. (Join-Path $overlay 'checkout.ps1')
. (Join-Path $overlay 'contract.ps1')
$pin = Get-Content (Join-Path $overlay 'upstream.lock.json') -Raw | ConvertFrom-Json
if (!$Commit) { $Commit = $pin.commit }
$revision = git -C $repo rev-parse --verify HEAD
if ($LASTEXITCODE -or $revision -cnotmatch '\A[0-9a-f]{40}\z') { throw 'Cannot determine OFCM revision' }
$api = [regex]::Match((Get-Content (Join-Path $repo 'client/src/Rf4.Ofcm.Api/OfcmApi.cs') -Raw), 'CurrentVersion = "([^"]+)"').Groups[1].Value
if (!$api) { throw 'Cannot determine OFCM API' }
$data = Read-OfcmContract -Api $api
$Output = [IO.Directory]::CreateDirectory($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)).FullName
$name = 'ofcm-compatibility.json'
$archive = Join-Path $Output 'OFCM-Server-win-x64.zip'
if ((Test-Path $archive) -or (Test-Path (Join-Path $Output $name))) { throw 'Server artifacts already exist' }
$temp = Join-Path ([IO.Path]::GetTempPath()) ('ofcm-server-' + [Guid]::NewGuid().ToString('N'))
$checkout = Join-Path $temp 'rf4ss'
$stage = Join-Path $temp 'server'
$old = @{}
foreach ($key in 'GOOS','GOARCH','CGO_ENABLED','GOWORK','GOTOOLCHAIN') { $old[$key] = [Environment]::GetEnvironmentVariable($key) }
function Get-OfcmDigest([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
try {
    New-OfcmCheckout $Repository $Commit $checkout
    $sha = git -C $checkout rev-parse --verify HEAD
    if ($LASTEXITCODE -or $sha -cnotmatch '\A[0-9a-f]{40}\z') { throw 'Cannot determine RF4SS revision' }
    $upstream = Get-Content (Join-Path $checkout 'internal/buildinfo/host.json') -Raw | ConvertFrom-Json
    Assert-OfcmUpstream $data $upstream
    $stock = (Get-Content (Join-Path $checkout 'version.json') -Raw | ConvertFrom-Json).stable.version
    if ($stock -cnotmatch '\Av[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}\z') { throw 'Invalid RF4SS version' }
    $version = "$stock+$($sha.Substring(0,7))"
    $resources = [ordered]@{}
    foreach ($path in 'server_data/compat_parts.json','server_data/static.sqlite3') {
        $resources[$path] = Get-OfcmDigest (Join-Path $checkout $path)
    }
    $upstream | Add-Member -NotePropertyMembers @{commit=$sha; version=$version; resources=$resources}
    $null = [IO.Directory]::CreateDirectory((Join-Path $stage 'bin'))
    Copy-Item -LiteralPath (Join-Path $repo 'LICENSE') -Destination (Join-Path $stage 'LICENSE-OFCM')
    Copy-Item -LiteralPath (Join-Path $checkout 'LICENSE') -Destination (Join-Path $stage 'LICENSE-RF4SS')
    $env:GOOS = 'windows'
    $env:GOARCH = 'amd64'
    $env:CGO_ENABLED = '0'
    $env:GOWORK = 'off'
    $env:GOTOOLCHAIN = 'local'
    $set = ' -X rf4server/internal/buildinfo.'
    $flags = "-s -w$($set)Version=$($version.Substring(1))$($set)GitCommit=$sha$($set)OverlayCommit=$revision$($set)OverlayAPI=$api"
    $paths = @('LICENSE-OFCM','LICENSE-RF4SS')
    Push-Location $checkout
    try {
        $goVersion = go env GOVERSION
        if ($LASTEXITCODE -or $goVersion -cne "go$($pin.goVersion)") { throw "Expected Go $($pin.goVersion); got $goVersion" }
        foreach ($process in 'gateway','gameserver','admin','seed') {
            $cmd = if ($process -in 'gateway','gameserver') { "ofcm-$process" } else { $process }
            $path = "bin/$process.exe"
            $paths += $path
            & go build -trimpath -buildvcs=false -ldflags $flags -o (Join-Path $stage $path) "./cmd/$cmd"
            if ($LASTEXITCODE) { throw "Failed to build $cmd" }
        }
    } finally { Pop-Location }
    $files = [ordered]@{}
    foreach ($path in $paths) { $files[$path] = Get-OfcmDigest (Join-Path $stage $path) }
    $data | Add-Member -NotePropertyMembers @{
        commit=$revision; platform='win-x64'; stock=$stock; goVersion=$pin.goVersion; upstream=$upstream; files=$files
    }
    $data | ConvertTo-Json -Depth 8 | Set-Content (Join-Path $stage $name) -Encoding utf8NoBOM
    Copy-Item -LiteralPath (Join-Path $stage $name) -Destination $Output
    [IO.Compression.ZipFile]::CreateFromDirectory($stage, $archive)
    $files[$name] = Get-OfcmDigest (Join-Path $Output $name)
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        if ($zip.Entries.Count -ne $files.Count) { throw 'Unexpected server archive contents' }
        foreach ($path in $files.Keys) {
            $entry = $zip.GetEntry($path)
            if (!$entry -or !$entry.Length) { throw "Missing server file: $path" }
            $stream = $entry.Open()
            try {
                if ((Get-FileHash -InputStream $stream -Algorithm SHA256).Hash -ne $files[$path]) {
                    throw "Unexpected server file digest: $path"
                }
            } finally { $stream.Dispose() }
        }
    } finally { $zip.Dispose() }
    Write-Host "Verified prebuilt server: OFCM $revision, RF4SS $version ($sha)"
} finally {
    foreach ($key in $old.Keys) { [Environment]::SetEnvironmentVariable($key, $old[$key]) }
    $resolved = [IO.Path]::GetFullPath($temp)
    if ([IO.Path]::GetDirectoryName($resolved) -ne [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath([IO.Path]::GetTempPath())) -or
        [IO.Path]::GetFileName($resolved) -cnotmatch '\Aofcm-server-[0-9a-f]{32}\z') { throw "Unexpected temporary path: $resolved" }
    if (Test-Path -LiteralPath $resolved) { Remove-Item -LiteralPath $resolved -Force -Recurse }
}
