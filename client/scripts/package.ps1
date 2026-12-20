#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Client','Sdk','Staging','Interop')][string]$Target,
    [ValidateSet('Debug','Release')][string]$Configuration = 'Release',
    [string]$ArtifactName,
    [string]$UnityInteropRoot,
    [switch]$CompileContracts,
    [string]$Python = 'python',
    [switch]$IncludeSampleMod,
    [switch]$SkipInterop,
    [switch]$IncludeMetadata,
    [string]$MetadataSource,
    [string]$UpstreamCommit = ''
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$client = Split-Path $PSScriptRoot
$repo = Split-Path $client
$api = [regex]::Match((Get-Content "$client\src\Rf4.Ofcm.Api\OfcmApi.cs" -Raw), 'CurrentVersion = "([^"]+)"').Groups[1].Value
if (!$api) { throw 'Cannot determine API version' }
$requirements = Get-Content "$client\tools\Rf4.Ofcm.Cli\runtime-requirements.json" -Raw | ConvertFrom-Json
$game = $requirements.gameVersion
$Target = 'Client','Sdk','Staging','Interop' | Where-Object { $_ -eq $Target }
$loaderVersion = $requirements.bepInExVersion
if (!$ArtifactName) { $ArtifactName = if ($Target -eq 'Interop') { "ofcm-interop-win-x64-$game" } else { "OFCM-$Target-win-x64-$api" } }
if ($ArtifactName -notmatch '^[a-z0-9][a-z0-9._-]+$') { throw 'Invalid artifact name' }
if ($Target -ne 'Staging' -and ($IncludeSampleMod -or $SkipInterop -or $IncludeMetadata -or $MetadataSource)) {
    throw 'Private options require -Target Staging'
}
if ($IncludeMetadata -and !(Test-Path -LiteralPath $MetadataSource -PathType Leaf)) { throw 'Provide -MetadataSource' }
if ($CompileContracts -and ($Target -ne 'Client' -or $UnityInteropRoot)) {
    throw 'Use -CompileContracts only for Client without -UnityInteropRoot.'
}
if (!$UnityInteropRoot) { $UnityInteropRoot = "$client\.deps\interop-rf4-$game" }
if ($Target -eq 'Interop' -and !(Test-Path -LiteralPath $UnityInteropRoot -PathType Container)) { throw "Interop root not found: $UnityInteropRoot" }
$dist = "$repo\artifacts\$ArtifactName"
if ((Test-Path $dist) -or (Test-Path "$dist.zip")) { throw "Artifact exists: $dist. Choose another -ArtifactName." }
$dotnet = "$env:ProgramW6432\dotnet\dotnet.exe"
if (!(Test-Path $dotnet)) { $dotnet = (Get-Command dotnet).Source }

function Invoke-BuildStep([string]$Program, [string[]]$Arguments) {
    & $Program @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Program failed ($LASTEXITCODE)" }
}
function New-PackageDirectory([string]$Path) {
    return [IO.Directory]::CreateDirectory($Path).FullName
}
function Publish-Command([string]$Kind, [string]$Destination) {
    Invoke-BuildStep $dotnet @('publish', "$client\tools\Rf4.Ofcm.Cli", '-c', $Configuration,
        '-r', 'win-x64', '--self-contained', 'true', '-o', $Destination, "-p:Distribution=$Kind",
        '-p:TargetFrameworks=net10.0', '-p:DebugType=None', '-p:DebugSymbols=false')
}
function Install-SceneRuntime([string]$Destination) {
    $name = 'python-3.11.9-embed-amd64.zip'
    $cache = New-PackageDirectory "$repo\.deps"
    $archive = Join-Path $cache $name
    if (!(Test-Path $archive)) {
        Invoke-WebRequest "https://www.python.org/ftp/python/3.11.9/$name" -OutFile $archive
    }
    if ((Get-FileHash $archive).Hash -ne '009D6BF7E3B2DDCA3D784FA09F90FE54336D5B60F0E0F305C37F400BF83CFD3B') {
        throw 'Embedded Python checksum mismatch'
    }
    [IO.Compression.ZipFile]::ExtractToDirectory($archive, $Destination)
    Invoke-BuildStep $Python @('-c','import sys; assert sys.version_info[:2] == (3,11) and sys.maxsize > 2**32, "Build with Python 3.11 x64"')
    Invoke-BuildStep $Python @('-m','pip','install','--disable-pip-version-check','--no-compile','--no-deps',
        '--target', "$Destination\packages", '-r', "$client\tools\native\requirements-win-x64.txt")
    Add-Content "$Destination\python311._pth" -Value "`npackages" -Encoding ascii
    Copy-Item "$client\tools\native\ofcm_native_scene.py","$client\tools\native\ofcm_water_scene.py" $Destination
    Copy-Item "$client\tools\native\requirements-win-x64.txt" $Destination
    Invoke-BuildStep "$Destination\python.exe" @('-I', '-B', "$Destination\ofcm_water_scene.py", '--check-runtime')
    Copy-Item "$client\tools\bundle\ofcm_rebase.py" $Destination
    Invoke-BuildStep "$Destination\python.exe" @('-I', '-B', "$Destination\ofcm_rebase.py", '--help')
    Invoke-BuildStep "$Destination\python.exe" @('-B', "$Destination\ofcm_native_scene.py", '--help')
}
function Build-Sdk {
    Invoke-BuildStep $dotnet @('build', "$client\src\Rf4.Ofcm.Api", '-c', $Configuration, '-f','net6.0')
    $reference = New-PackageDirectory "$dist\ref\net6.0"
    foreach ($ext in 'dll','xml') {
        Copy-Item "$client\src\Rf4.Ofcm.Api\bin\$Configuration\net6.0\Rf4.Ofcm.Api.$ext" $reference
    }
    Publish-Command Sdk "$dist\bin"
    $props = New-PackageDirectory "$dist\build"
    (Get-Content "$repo\sdk\msbuild\Ofcm.Mod.props" -Raw).Replace('@OFCM_API_VERSION@', $api) |
        Set-Content "$props\Ofcm.Mod.props" -Encoding utf8NoBOM -NoNewline
    $template = New-PackageDirectory "$dist\templates\managed"
    foreach ($name in 'Starter.csproj','Starter.cs','mod.json') {
        Copy-Item "$repo\sdk\templates\managed\$name" $template
    }
    Copy-Item "$repo\sdk\templates\LICENSE" "$dist\templates\LICENSE"
    $shared = New-PackageDirectory "$dist\templates\declarative\shared"
    Copy-Item "$repo\sdk\templates\declarative\mod.json" "$dist\templates\declarative"
    Copy-Item "$repo\sdk\templates\declarative\shared\content.json" $shared
    $include = New-PackageDirectory "$dist\sdk\native\include"
    Copy-Item "$repo\sdk\native\include\ofcm_native_api.h" $include
    $sample = New-PackageDirectory "$dist\samples\native-basic"
    foreach ($file in 'ofcm_native_sample.c','mod.json','CMakeLists.txt','README.md') {
        Copy-Item "$repo\samples\native-basic\$file" $sample
    }
    $bundle = New-PackageDirectory "$dist\tools\bundle"
    Copy-Item "$client\tools\bundle\ofcm_bundle.py","$client\tools\bundle\ofcm_rebase.py","$client\tools\bundle\requirements.txt" $bundle
    $helpers = New-PackageDirectory "$dist\unity\Shared"
    Copy-Item "$repo\sdk\unity\Shared\WaterFixtures.cs","$repo\sdk\unity\Shared\WaterLanding.cs" $helpers
    $editor = New-PackageDirectory "$dist\unity\Editor"
    Copy-Item "$repo\sdk\unity\Editor\WaterSurvey.cs","$repo\sdk\unity\Editor\WaterTextures.cs" $editor
    $checks = New-PackageDirectory "$dist\unity\Checks\Editor"
    Copy-Item "$repo\sdk\unity\Checks\Editor\WaterSurveyChecks.cs" $checks
    Copy-Item "$repo\sdk\unity\README.md" "$dist\unity"
    $docs = New-PackageDirectory "$dist\docs"
    foreach ($name in 'SDK','MOD_AUTHORING','MOD_MANIFEST','INTEGRATION_PATTERNS','CONTENT_API',
        'CONTENT_NEGOTIATION','INDEPENDENT_WATERS','PLACEMENTS','ASSET_RESOURCE_SPEC','NATIVE_MOD_ABI','SIGNING','SECURITY') {
        Copy-Item "$repo\docs\$name.md" $docs
    }
    (Get-Content "$repo\docs\SDK.md" -Raw).Replace('(SIGNING.md)', '(docs/SIGNING.md)') |
        Set-Content "$dist\README.md" -Encoding utf8NoBOM

    # Only compile standalone modules. No simulator checkout or game data is needed.
    $work = New-PackageDirectory "$repo\artifacts\build\$ArtifactName\$([guid]::NewGuid())"
    $overlay = "$repo\server\overlay\files"
    foreach ($module in 'ofcmsigning','ofcmmod','ofcmcontent','ofcmwire') {
        $folder = New-PackageDirectory "$work\internal\$module"
        Copy-Item "$overlay\internal\$module\*.go" $folder -Exclude '*_test.go'
    }
    $sign = New-PackageDirectory "$work\cmd\ofcm-sign"
    Copy-Item "$overlay\cmd\ofcm-sign\main.go" $sign
    $check = New-PackageDirectory "$work\cmd\check-server"
    Copy-Item "$repo\sdk\tools\check-server\*.go" $check
    Push-Location $work
    try {
        'module rf4server', '', 'go 1.27.3' | Set-Content go.mod -Encoding ascii
        Invoke-BuildStep go @('build','-trimpath','-buildvcs=false','-o',"$dist\bin\ofcm-sign.exe",'./cmd/ofcm-sign')
        Invoke-BuildStep go @('test','-count=1','./cmd/check-server')
        $helpers = New-PackageDirectory "$dist\bin\internal"
        Invoke-BuildStep go @('build','-trimpath','-buildvcs=false','-o',"$helpers\check-server.exe",'./cmd/check-server')
    } finally { Pop-Location }
}
function Build-Client {
    $bep = "$client\.deps\bepinex-be793"
    & "$PSScriptRoot\fetch-bepinex.ps1" -Destination $bep
    $archive = "$bep\BepInEx-Unity.IL2CPP-win-x64-$loaderVersion.zip"
    if ((Get-FileHash $archive).Hash -ne '5B63D7D0E92A2448CCD13B738FF95FF1CC1026C6D718555D4DF8E6C824953AC4') {
        throw 'BepInEx checksum mismatch'
    }
    [IO.Compression.ZipFile]::ExtractToDirectory($archive, $dist)
    if ($CompileContracts) {
        $UnityInteropRoot = New-PackageDirectory "$repo\artifacts\build\$ArtifactName\refs-$([guid]::NewGuid())"
        foreach ($name in 'Il2Cppmscorlib','UnityEngine.CoreModule','UnityEngine.UIModule',
            'UnityEngine.AudioModule','UnityEngine.TextRenderingModule','UnityEngine.UI',
            'UnityEngine.AnimationModule','UnityEngine.PhysicsModule','UnityEngine.TerrainModule',
            'Unity.InputSystem','Crest','CrestOldRF4','Assembly-CSharp') {
            Invoke-BuildStep $dotnet @('build', "$client\compile-contracts\Contracts.csproj", '-c', 'Release',
                "-p:Contract=$name", "-p:BepInExRoot=$dist", "-p:EngineRefs=$UnityInteropRoot",
                "-p:BaseIntermediateOutputPath=obj/$name/", '-o', $UnityInteropRoot)
        }
        & "$client\compile-contracts\bind-names.ps1" -ReferenceRoot $UnityInteropRoot -LoaderRoot $dist
    }
    Invoke-BuildStep $dotnet @('build', "$client\src\Rf4.Ofcm.BepInEx", '-c', $Configuration,
        "-p:UnityInteropRoot=$UnityInteropRoot", "-p:BepInExRoot=$dist", '-p:DebugType=None')
    $plugin = New-PackageDirectory "$dist\BepInEx\plugins\OFCM"
    foreach ($assembly in 'Api','Core','BepInEx') {
        Copy-Item "$client\src\Rf4.Ofcm.BepInEx\bin\$Configuration\net6.0\Rf4.Ofcm.$assembly.dll" $plugin
    }
    $config = New-PackageDirectory "$dist\BepInEx\config"
    Copy-Item "$PSScriptRoot\community.ofcm.loader.cfg" $config
    $mods = New-PackageDirectory "$dist\Mods\OFCM"
    Publish-Command Player "$dist\tools\ofcm"
    Copy-Item "$dist\tools\ofcm\ofcm.exe" "$dist\tools\ofcm\Rf4.Ofcm.Cli.exe"
    Install-SceneRuntime "$dist\tools\ofcm\scene"
    Copy-Item "$repo\docs\INSTALL.md" "$dist\README.md"

    if ($Target -eq 'Staging' -and !$SkipInterop) {
        foreach ($required in $requirements.requiredInterop) {
            if (!(Test-Path "$UnityInteropRoot\$required" -PathType Leaf)) { throw "Missing local interop: $required" }
        }
        $interop = New-PackageDirectory "$dist\BepInEx\interop"
        Copy-Item "$UnityInteropRoot\*.dll" $interop
        $libs = "$client\.deps\unity-libs-2022.3.62"
        if (Test-Path $libs) {
            $unity = New-PackageDirectory "$dist\BepInEx\unity-libs"
            Copy-Item "$libs\*.dll" $unity
        }
    }
    if ($IncludeSampleMod) {
        $sample = "$client\samples\Rf4.Ofcm.SampleMod"
        Invoke-BuildStep $dotnet @('build', $sample, '-c', $Configuration)
        $dest = New-PackageDirectory "$mods\community.ofcm.sample"
        foreach ($name in 'Rf4.Ofcm.SampleMod.dll','Rf4.Ofcm.SampleMod.deps.json','mod.json','content\items.json') {
            $parent = New-PackageDirectory (Split-Path "$dest\$name")
            Copy-Item "$sample\bin\$Configuration\net6.0\$name" $parent
        }
    }
    if ($IncludeMetadata) {
        $metadata = New-PackageDirectory "$dist\rf4_x64_Data\il2cpp_data\Metadata"
        Copy-Item -LiteralPath $MetadataSource -Destination "$metadata\global-metadata.dat"
    }
}

function Build-Interop {
    if ($IncludeMetadata -or $IncludeSampleMod -or $CompileContracts -or $SkipInterop) {
        throw 'Interop packages accept only -UnityInteropRoot.'
    }
    $source = (Resolve-Path -LiteralPath $UnityInteropRoot).Path
    if ((Get-Item -LiteralPath $source).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw 'Interop root must not be a link.'
    }
    $required = @($requirements.requiredInterop)
    if ($required.Count -notin (1..120) -or ($required | Sort-Object -Unique).Count -ne $required.Count -or
        @($required | Where-Object { $_ -cnotmatch '^[A-Za-z0-9_.-]+\.dll$' }).Count -or
        @($requirements.interopRoots | Where-Object { $_ -cnotin $required }).Count) {
        throw 'Invalid required interop contract.'
    }
    $target = New-PackageDirectory "$dist\BepInEx\interop"
    foreach ($name in $required) {
        $input = Join-Path $source $name
        if (!(Test-Path -LiteralPath $input -PathType Leaf)) { throw "Missing interop assembly: $name" }
        $item = Get-Item -LiteralPath $input -Force
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint -or $item.Length -le 0 -or $item.Length -gt 128MB) {
            throw "Invalid interop assembly: $name"
        }
        try {
            $assembly = [Reflection.AssemblyName]::GetAssemblyName($item.FullName)
            if ($assembly.Name -cne [IO.Path]::GetFileNameWithoutExtension($name)) {
                throw "Assembly identity mismatch: $name"
            }
        } catch {
            throw "Cannot read interop assembly metadata: $name"
        }
        Copy-Item -LiteralPath $item.FullName -Destination (Join-Path $target $name)
    }
}

function Get-PackageComponent([string]$Path) {
    if ($Target -eq 'Interop') { return 'interop' }
    if ($Target -eq 'Sdk') { return 'sdk' }
    switch -Regex ($Path) {
        '^(winhttp\.dll|doorstop_config\.ini|\.doorstop_version)$' { return 'framework' }
        '^(dotnet|BepInEx/core)/' { return 'framework' }
        '^BepInEx/plugins/OFCM/Rf4\.Ofcm\.(Api|Core|BepInEx)\.dll$' { return 'framework' }
        '^BepInEx/(interop|unity-libs)/' { return 'interop' }
        '^BepInEx/config/' { return 'configuration' }
        '^tools/ofcm/' { return 'playerTools' }
        '^Mods/OFCM/' { return 'mods' }
        '^rf4_x64_Data/' { return 'metadata' }
        '^(LICENSE|README\.md|changelog\.txt)$' { return 'documentation' }
        default { throw "Unclassified package file: $Path" }
    }
}

$null = New-PackageDirectory $dist
if ($Target -eq 'Sdk') { Build-Sdk } elseif ($Target -eq 'Interop') { Build-Interop } else { Build-Client }
Copy-Item "$repo\LICENSE" $dist
$files = foreach ($file in Get-ChildItem $dist -File -Recurse -Force | Sort-Object FullName) {
    $path = [IO.Path]::GetRelativePath($dist,$file.FullName).Replace('\','/')
    if ($file.Name -match '^(GameAssembly\.dll|config\.yaml|\.ofcm-trust\.json)$|\.(pem|key|pfx|p12|db|sqlite3?|log|pyc)$' -or
        ($Target -notin @('Staging','Interop') -and $path -match '^(BepInEx/interop/|BepInEx/unity-libs/|rf4_x64_Data/)|global-metadata.*\.dat$')) {
        throw "Unexpected package file: $path"
    }
    [ordered]@{
        path=$path; component=Get-PackageComponent $path; bytes=$file.Length
        sha256=(Get-FileHash -LiteralPath $file.FullName).Hash.ToLowerInvariant()
    }
}
$manifest = [ordered]@{ schema=1; target=$Target; component=if ($Target -eq 'Interop') {'ofcm-interop'} else {'ofcm'}; apiVersion=$api; nativeAbi=1; gameVersion=$game; platform='win-x64' }
if ($Target -notin @('Sdk','Interop')) {
    # Query only our freshly built CLI. Installers can plan offline without executing the archive.
    $report = & "$dist\tools\ofcm\ofcm.exe" validate "$dist\Mods\OFCM" --json | ConvertFrom-Json
    if ($LASTEXITCODE -or !$report.ok -or $report.runtime.apiVersion -cne $api -or
        !$report.runtime.client.Count) { throw 'Invalid packaged runtime contract' }
    $manifest.framework = [ordered]@{
        features = @($report.runtime.client)
        schema=1; bepInExVersion=$loaderVersion; unityVersion=$requirements.unityVersion
        requiredInterop=$requirements.requiredInterop
        interop=if ($files.component -contains 'interop') { 'bundled' } else { 'local' }
    }
}
if ($Target -eq 'Interop') {
    $manifest.unityVersion = $requirements.unityVersion
    $manifest.bepInExVersion = $loaderVersion
    $manifest.requiredInterop = @($requirements.requiredInterop)
    $manifest.files = $files
    $manifest | ConvertTo-Json -Depth 7 | Set-Content "$dist\ofcm-interop.json" -Encoding utf8NoBOM
    # Stable entry order, timestamps and file attributes allow a reviewed build to be reproduced.
    $zip = [IO.Compression.ZipFile]::Open("$dist.zip", 'Create')
    try {
        foreach ($name in @($files.path) + 'ofcm-interop.json') {
            $entry = $zip.CreateEntry($name)
            $entry.LastWriteTime = [DateTimeOffset]'2000-01-01T00:00:00Z'
            $stream = $entry.Open()
            try { $stream.Write([IO.File]::ReadAllBytes((Join-Path $dist $name))) } finally { $stream.Dispose() }
        }
    } finally { $zip.Dispose() }
    & "$PSScriptRoot/test-interop-package.ps1" -Archive "$dist.zip"
    Write-Host "Created $dist.zip"
    return
}
# Keep the reproduction baseline for older Hub builds. New clients negotiate by contract.
$lock = Get-Content -LiteralPath (Join-Path $repo 'server/overlay/upstream.lock.json') -Raw | ConvertFrom-Json
. (Join-Path $repo 'server/overlay/contract.ps1')
$compatibility = Read-OfcmContract -Api $api -Game $game
$revision = git -C $repo rev-parse --verify HEAD
$simulatorCommit = if ($UpstreamCommit) { $UpstreamCommit } else { $lock.commit }
if ($LASTEXITCODE -or $revision -cnotmatch '^[0-9a-f]{40}$' -or
    $simulatorCommit -cnotmatch '^[0-9a-f]{40}$' -or $lock.gameClientVersion -cne $game -or
    $lock.stableRelease -cnotmatch '^v[0-9]+\.[0-9]+\.[0-9]+$') { throw 'Invalid OFCM / RF4SS release identity' }
$manifest.compatibility = [ordered]@{
    schema=1; ofcmCommit=$revision; simulatorCommit=$simulatorCommit; stock=$lock.stableRelease
    ofcmApi=$compatibility.apiVersion; rf4ssHostApi=$compatibility.requires.rf4ssHostApi
    capabilities=@($compatibility.capabilities)
}
$manifest.files = $files
$manifest | ConvertTo-Json -Depth 5 | Set-Content "$dist\ofcm-package.json" -Encoding utf8NoBOM
[IO.Compression.ZipFile]::CreateFromDirectory($dist, "$dist.zip")
Write-Host "Created $dist.zip"
