#Requires -Version 7.2
param([Parameter(Mandatory)][string]$Archive)
$ErrorActionPreference = 'Stop'
$archivePath = (Resolve-Path -LiteralPath $Archive).Path
$temp = Join-Path ([IO.Path]::GetTempPath()) "OFCM 验证 $([guid]::NewGuid())"
$root = Join-Path $temp 'unpacked'
$dotnet = "$env:ProgramW6432\dotnet\dotnet.exe"
if (!(Test-Path $dotnet)) { $dotnet = (Get-Command dotnet).Source }
function Invoke-PackageTest([string]$Program, [string[]]$Arguments, [int]$Expected = 0) {
    & $Program @Arguments
    if ($LASTEXITCODE -ne $Expected) { throw "$Program $Arguments returned $LASTEXITCODE (expected $Expected)" }
}
$previousAck = $env:RF4_OFCM_PRIVATE_SERVER_ONLY
try {
    [IO.Compression.ZipFile]::ExtractToDirectory($archivePath, $root)
    $info = Get-Content "$root\ofcm-package.json" -Raw | ConvertFrom-Json
    if ($info.schema -ne 1 -or !$info.files.Count) { throw 'Missing package inventory' }
    $actual = @(Get-ChildItem $root -Recurse -Force -File)
    if ($actual.Count -ne 1 + $info.files.Count) { throw 'Unexpected file count' }
    foreach ($file in $info.files) {
        if ((Get-FileHash -LiteralPath (Join-Path $root $file.path)).Hash -ne $file.sha256) {
            throw "Inventory mismatch: $($file.path)"
        }
    }
    if ($info.target -eq 'Sdk') {
        Invoke-PackageTest "$root\bin\ofcm-dev.exe" @('prepare','--game-dir',$root) 2
        if ((Test-Path "$root\BepInEx") -or !(Test-Path "$root\bin\ofcm-sign.exe")) { throw 'Invalid SDK layout' }
        $dev = "$root\bin\ofcm-dev.exe"
        $project = "$temp\demo"
        $out = "$project\bin\Release\net6.0"
        Invoke-PackageTest $dev @('new','example.demo',$project)
        Invoke-PackageTest $dotnet @('build',"$project\Starter.csproj",'-c','Release',"-p:OfcmSdkRoot=$root")
        Invoke-PackageTest $dev @('pack',$out,"$temp\demo.zip")
        [IO.Compression.ZipFile]::ExtractToDirectory("$temp\demo.zip","$temp\mods\example.demo")
        Invoke-PackageTest $dev @('validate',"$temp\mods")
        Invoke-PackageTest $dev @('run',"$temp\mods")
        Copy-Item "$root\ref\net6.0\Rf4.Ofcm.Api.dll" $out
        Invoke-PackageTest $dev @('pack',$out,"$temp\invalid.zip") 1
        if (Test-Path "$temp\invalid.zip") { throw 'Invalid package was published' }
    } elseif ($info.target -eq 'Client') {
        if ($info.files.path -match '^(sdk|templates|bin|Mods|BepInEx/interop|rf4_x64_Data)/') { throw 'Unexpected player package entries' }
        foreach ($name in 'Api','Core','BepInEx') {
            if (!(Test-Path "$root\BepInEx\plugins\OFCM\Rf4.Ofcm.$name.dll")) { throw "Missing host assembly: $name" }
        }
        $player = "$root\tools\ofcm\ofcm.exe"
        $env:RF4_OFCM_PRIVATE_SERVER_ONLY = '0'
        Invoke-PackageTest $player @('prepare') 1
        $env:RF4_OFCM_PRIVATE_SERVER_ONLY = '1'
        Invoke-PackageTest $player @('prepare')
        Invoke-PackageTest $player @('manifest',"$root\Mods\OFCM") 2
        Invoke-PackageTest "$root\tools\ofcm\Rf4.Ofcm.Cli.exe" @('validate',"$root\Mods\OFCM")
        Invoke-PackageTest "$root\tools\ofcm\scene\python.exe" @('-B',"$root\tools\ofcm\scene\ofcm_native_scene.py",'--help')
    } elseif ($info.target -ne 'Staging') { throw 'Unknown distribution' }
    Write-Host "Verified $archivePath"
} finally {
    $env:RF4_OFCM_PRIVATE_SERVER_ONLY = $previousAck
    if ((Test-Path -LiteralPath $temp) -and (Split-Path (Resolve-Path $temp).Path) -eq [IO.Path]::GetTempPath().TrimEnd('\')) {
        Remove-Item -LiteralPath $temp -Recurse -Force
    }
}
# The last assertion may deliberately expect a nonzero native exit code.
# Only reach this point when every assertion and cleanup succeeded.
exit 0
