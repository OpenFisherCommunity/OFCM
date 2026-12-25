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
function Test-ZipReport([string]$Dev, [string]$Action, [string]$Source, [string]$OutputPath, [string]$Id) {
    $raw = @(Invoke-PackageTest $Dev @($Action,$Source,$OutputPath,'--json'))
    if ($raw.Count -ne 1) { throw "Unexpected stdout from $Action" }
    $result = $raw[0] | ConvertFrom-Json
    if (!$result.ok -or $result.schema -ne 1 -or $result.id -ne $Id -or $result.output -ne $OutputPath -or
        $result.zipBytes -ne (Get-Item -LiteralPath $OutputPath).Length -or
        $result.sha256 -ne (Get-FileHash -LiteralPath $OutputPath).Hash) { throw "Invalid $Action report" }
    $verified = Invoke-PackageTest $Dev @('check',$OutputPath,'--sha256',$result.sha256.ToUpperInvariant(),'--json') | ConvertFrom-Json
    foreach ($field in 'id','version','apiVersion','gameVersion','fileCount','zipBytes','sha256',
        'unpackedBytes','clientRuntime','serverRuntime','declaredClientContent','requiresNativePreparation') {
        if (!$verified.ok -or $result.$field -cne $verified.$field) { throw "ZIP report mismatch for $field" }
    }
    if ($verified.digests.contractHash -ne $result.digests.contractHash -or
        $verified.digests.serverHash -ne $result.digests.serverHash) { throw 'ZIP changed content hashes' }
    return $result
}
function Test-ContentPreflight([string]$Cli, [string]$Work) {
    $set = "$Work\combined"
    foreach ($id in 'example.left','example.right') {
        $mod = [IO.Directory]::CreateDirectory("$set\$id").FullName
        @{id=$id;version='1.0.0';client=@{runtime='managed';entry='invalid.dll';contentFiles=@('items.json')}} |
            ConvertTo-Json -Depth 5 | Set-Content "$mod\mod.json"
        Set-Content "$mod\invalid.dll" 'Must never be loaded during validation'
        @{content=@(@{id="$id.float"; kind='item'; systemId='float';categoryId=28})} |
            ConvertTo-Json -Depth 5 | Set-Content "$mod\items.json"
    }
    $bad = Invoke-PackageTest $Cli @('validate',$set,'--json') 1 | ConvertFrom-Json
    if ($bad.ok -or $bad.issues.Count -ne 2 -or $bad.order.Count -or $bad.items.Count -or
        $bad.issues[0].stage -ne 'content-conflict' -or !$bad.issues[0].message.Contains('example.right.float')) {
        throw 'Incomplete resource conflict diagnostics'
    }
    foreach ($id in 'example.left','example.right') {
        $file = "$set\$id\items.json"
        (Get-Content $file -Raw).Replace('"float"', '"@float"') | Set-Content $file
    }
    $good = Invoke-PackageTest $Cli @('validate',$set,'--json') | ConvertFrom-Json
    if (!$good.ok -or $good.order.Count -ne 2 -or $good.items.Count -ne 2 -or
        $good.items[0].systemId -eq $good.items[1].systemId) { throw 'Local IDs not isolated' }

    $bay = [IO.Directory]::CreateDirectory("$set\example.bay").FullName
    @{id='example.bay';version='1.0.0';client=@{runtime='none';contentFiles=@('maps.json')}} |
        ConvertTo-Json -Depth 5 | Set-Content "$bay\mod.json"
    $maps = foreach ($key in 'south','north') {
        @{id="example.bay.$key";kind='map';mapKey=$key;sceneName="${key}_scene";data=@{
            travel=@{templateLevelKey='starter'}
            pointsOfInterest=@(
                @{id='dock';kind='shop';properties=@{shopId="example.bay.shop.$key"}}
                @{id='legacy';kind='shop'}
            )
        }}
    }
    $fish = @(
        @{id='example.bay.silver';kind='fish';fishKey='@silver';mapKeys=@('south','north');weight=2.5}
        @{id='example.bay.shared';kind='fish';fishKey='perch';properties=@{exportFish='true'}}
    )
    @{content=($maps + $fish)} | ConvertTo-Json -Depth 8 | Set-Content "$bay\maps.json"
    $report = Invoke-PackageTest $Cli @('validate',$set,'--json') | ConvertFrom-Json
    if ($report.maps.Count -ne 2) { throw 'Missing map reports' }
    $resident = $report.fish | Where-Object contentId -eq 'example.bay.silver'
    $shared = $report.fish | Where-Object contentId -eq 'example.bay.shared'
    if ($report.fish.Count -ne 2 -or $resident.fishKey -cnotlike 'ofcm_*_silver' -or
        ($resident.mapKeys -join ',') -cne 'south,north' -or $resident.weight -ne 2.5 -or
        $resident.exportFish -ne $false -or $shared.exportFish -ne $true -or
        $null -eq $shared.mapKeys -or $shared.mapKeys.Count -ne 0 -or $shared.weight -ne 1) {
        throw 'Incorrect fish map bindings'
    }
    foreach ($map in $report.maps) {
        if ($map.places.Count -ne 2 -or $map.places[0].poiId -cne 'dock' -or
            $map.places[0].shopId -cne "example.bay.shop.$($map.mapKey)" -or $null -ne $map.places[1].shopId) {
            throw "Incorrect shop reference for $($map.contentId)"
        }
    }
}
function Test-ArchiveChecks([string]$Dev, [string]$Work) {
    $source = "$Work\valid-dual.zip"
    $hash = (Get-FileHash $source).Hash
    $report = Invoke-PackageTest $Dev @('check',$source,'--json') | ConvertFrom-Json
    if (!$report.ok -or $report.sha256 -ne $hash -or $report.clientRuntime -ne 'managed' -or
        $report.requiredClientFiles[0] -ne 'helper.exe' -or
        $report.serverRuntime -ne 'none' -or $report.dependencies[0] -ne 'example.external' -or
        $report.loadAfter[0] -ne 'example.first') { throw 'Incomplete ZIP metadata' }
    $bad = Invoke-PackageTest $Dev @('check',$source,'--json','--sha256',('0' * 64)) 1 | ConvertFrom-Json
    if ($bad.ok -or $bad.error -notmatch 'SHA-256 mismatch') { throw 'Wrong archive hash accepted' }
    Invoke-PackageTest $Dev @('check',$source,'--sha256','invalid') 2
    Invoke-PackageTest $Dev @('check',$source,'--json','--json') 2
    Invoke-PackageTest $Dev @('check',$Work,'--sha256',$hash) 2
    if ((Get-FileHash $source).Hash -ne $hash) { throw 'Modified archive' }

    # Append files to an otherwise valid Mod, including a stored payload with a damaged byte.
    $cases = @{
        'duplicate' = @('MOD.JSON', 'duplicate')
        'nested' = @('other/mod.json', 'Remove from staged mod')
        'tool' = @('tools/ofcm-dev.exe', 'Remove from staged mod')
        'crc' = @('extra.txt', 'CRC')
    }
    foreach ($case in $cases.Keys) {
        $path = "$Work\$case.zip"
        Copy-Item $source $path
        $zip = [IO.Compression.ZipFile]::Open($path, [IO.Compression.ZipArchiveMode]::Update)
        try {
            $entry = $zip.CreateEntry($cases[$case][0], [IO.Compression.CompressionLevel]::NoCompression)
            $stream = $entry.Open()
            try { $stream.Write([Text.Encoding]::ASCII.GetBytes('stored-test-data')) } finally { $stream.Dispose() }
        } finally { $zip.Dispose() }
        if ($case -eq 'crc') {
            $bytes = [IO.File]::ReadAllBytes($path)
            $index = [Text.Encoding]::ASCII.GetString($bytes).IndexOf('stored-test-data', [StringComparison]::Ordinal)
            if ($index -lt 0) { throw 'Missing stored fixture data' }
            $bytes[$index] = 0
            [IO.File]::WriteAllBytes($path, $bytes)
        }
        $raw = @(Invoke-PackageTest $Dev @('check',$path,'--json') 1)
        $bad = $raw | ConvertFrom-Json
        if ($raw.Count -ne 1 -or $bad.ok -or $bad.error -notmatch $cases[$case][1]) { throw "Invalid $case result: $raw" }
    }
    Set-Content "$Work\broken.zip" 'not a zip'
    $bad = Invoke-PackageTest $Dev @('check',"$Work\broken.zip",'--json') 1 | ConvertFrom-Json
    if ($bad.ok -or !$bad.error) { throw 'Broken ZIP accepted' }
    [IO.Compression.ZipFile]::CreateFromDirectory("$Work\author test","$Work\wrapped.zip",
        [IO.Compression.CompressionLevel]::Fastest,$true)
    $bad = Invoke-PackageTest $Dev @('check',"$Work\wrapped.zip",'--json') 1 | ConvertFrom-Json
    if ($bad.ok -or $bad.error -notmatch 'mod.json at the ZIP root') { throw 'Wrapped ZIP accepted' }
    $many = [IO.Compression.ZipFile]::Open("$Work\many.zip", [IO.Compression.ZipArchiveMode]::Create)
    try { for ($i = 0; $i -le 8192; $i++) { $null = $many.CreateEntry("file-$i") } }
    finally { $many.Dispose() }
    $bad = Invoke-PackageTest $Dev @('check',"$Work\many.zip",'--json') 1 | ConvertFrom-Json
    if ($bad.ok -or $bad.error -notmatch '8192') { throw 'Excess entry count accepted' }
}
function Test-AuthorChecks([string]$Dev, [string]$Work) {
    $mod = New-Item -Path "$Work\author test" -ItemType Directory
    # Intentionally invalid DLL bytes. Static checks must never load the entry.
    Set-Content "$mod\Example.dll" 'fixture'
    Set-Content "$mod\contract.json" '{}'
    Set-Content "$mod\server.json" '{"content":[]}'
    Set-Content "$mod\demo.bundle" 'bundle'
    $hash = (Get-FileHash "$mod\demo.bundle").Hash
    $asset = @{
        dependencies=@('example.external.asset')
        id='example.demo.asset'; kind='asset'; bundleFile='demo.bundle'; assetPath='assets/demo'
        properties=@{sha256=$hash; unityVersion='2022.3.62f3'}
    }
    @{content=@($asset)} | ConvertTo-Json -Depth 6 | Set-Content "$mod\client.json"
    @{
        id='example.demo'; version='1.0.0'; apiVersion='0.8.0'; dependencies=@('example.external'); loadAfter=@('example.first')
        client=@{enabled=$true; runtime='managed'; entry='Example.dll'; contentFiles=@('client.json'); requiredFiles=@('helper.exe')}
        server=@{enabled=$true; runtime='none'; contentFiles=@('server.json')}
        shared=@{contractFile='contract.json'}
    } | ConvertTo-Json -Depth 6 | Set-Content "$mod\mod.json"
    $missing = Invoke-PackageTest $Dev @('pack',"$mod","$Work\missing-helper.zip",'--json') 1 | ConvertFrom-Json
    if ($missing.ok -or !$missing.error.Contains('helper.exe') -or (Test-Path "$Work\missing-helper.zip")) {
        throw 'Published an incomplete client package'
    }
    Set-Content "$mod\helper.exe" 'fixture'
    $report = Invoke-PackageTest $Dev @('check',"$mod",'--json') | ConvertFrom-Json
    if (!$report.ok -or $report.schema -ne 1 -or $report.declaredClientContent -ne 1 -or
        $report.digests.serverHash.Length -ne 64 -or $report.digests.contractHash.Length -ne 64) {
        throw 'Incomplete static package report'
    }
    Invoke-PackageTest $Dev @('pack',"$mod","$Work\valid-dual.zip")
    Test-ArchiveChecks $Dev $Work
    $tools = New-Item -Path "$mod\tools" -ItemType Directory
    foreach ($name in 'ofcm.exe','ofcm-dev.dll','ofcm-sign.exe','check-server.exe') {
        $tool = Join-Path $tools $name
        Set-Content -LiteralPath $tool -Value 'fixture'
        $bad = Invoke-PackageTest $Dev @('pack',"$mod","$Work\with-tool.zip",'--json') 1 | ConvertFrom-Json
        if ($bad.ok -or !$bad.error.Contains($name) -or (Test-Path "$Work\with-tool.zip")) { throw "Published $name" }
        Remove-Item -LiteralPath $tool
    }
    $asset.dependencies = @('example.demo.missing')
    @{content=@($asset)} | ConvertTo-Json -Depth 6 | Set-Content "$mod\client.json"
    $bad = Invoke-PackageTest $Dev @('check',"$mod",'--json') 1 | ConvertFrom-Json
    if ($bad.ok -or $bad.error -notmatch 'example.demo.missing') { throw 'Missing local asset accepted' }
    $asset.dependencies = @($asset.id)
    @{content=@($asset)} | ConvertTo-Json -Depth 6 | Set-Content "$mod\client.json"
    $bad = Invoke-PackageTest $Dev @('check',"$mod",'--json') 1 | ConvertFrom-Json
    if ($bad.ok -or $bad.error -notmatch 'cycle') { throw 'Asset cycle accepted' }
    $asset.dependencies = @()
    @{content=@($asset)} | ConvertTo-Json -Depth 6 | Set-Content "$mod\client.json"
    Set-Content "$mod\server.json" '{"content":[{"id":"example.other.bad","kind":"item"}]}'
    $bad = Invoke-PackageTest $Dev @('check',"$mod",'--json') 1 | ConvertFrom-Json
    if ($bad.ok -or $bad.error -notmatch 'outside mod') { throw 'Invalid server namespace accepted' }
    Set-Content "$mod\server.json" '{"content":[]}'
    Set-Content "$mod\demo.bundle" 'changed'
    $bad = Invoke-PackageTest $Dev @('check',"$mod",'--json') 1 | ConvertFrom-Json
    if ($bad.ok -or $bad.error -notmatch 'SHA-256 mismatch') { throw 'Changed bundle accepted' }
    Invoke-PackageTest $Dev @('pack',"$mod","$Work\invalid-dual.zip") 1
    if (Test-Path "$Work\invalid-dual.zip") { throw 'Published a corrupt bundle' }
}
$previousAck = $env:RF4_OFCM_PRIVATE_SERVER_ONLY
try {
    [IO.Compression.ZipFile]::ExtractToDirectory($archivePath, $root)
    $info = Get-Content "$root\ofcm-package.json" -Raw | ConvertFrom-Json
    if ($info.schema -ne 1 -or !$info.files.Count) { throw 'Missing package inventory' }
    $actual = @(Get-ChildItem $root -Recurse -Force -File)
    if ($actual.Count -ne 1 + $info.files.Count) { throw 'Unexpected file count' }
    $inventory = @{}
    foreach ($file in $info.files) {
        $inventory.Add($file.path, $file.component)
        $path = Join-Path $root $file.path
        if ((Get-Item -Force -LiteralPath $path).Length -ne $file.bytes -or
            (Get-FileHash -LiteralPath $path).Hash -ne $file.sha256) {
            throw "Inventory mismatch: $($file.path)"
        }
    }
    if ($info.target -eq 'Sdk') {
        if ($info.framework -or ($info.files.component -cne 'sdk')) { throw 'Unexpected SDK component' }
        if ($info.files.path -match '^(BepInEx|Mods|tools/ofcm)/|^bin/(ofcm|Rf4\.Ofcm\.Cli)\.(exe|dll)$') {
            throw 'Player files in SDK'
        }
        foreach ($file in 'unity/Shared/WaterLanding.cs','unity/Shared/WaterFixtures.cs',
            'unity/Editor/WaterSurvey.cs','unity/Editor/WaterTextures.cs',
            'unity/Checks/Editor/WaterSurveyChecks.cs','unity/README.md',
            'docs/INDEPENDENT_WATERS.md','docs/PLACEMENTS.md') {
            if ($inventory[$file] -cne 'sdk') { throw "Missing water authoring file: $file" }
        }
        $references = @($info.files.path -match '^ref/.*\.dll$')
        if ($references.Count -ne 1 -or $references[0] -cne 'ref/net6.0/Rf4.Ofcm.Api.dll') { throw 'Unexpected SDK references' }
        $props = [xml](Get-Content "$root\build\Ofcm.Mod.props" -Raw)
        if ($props.Project.PropertyGroup.OfcmApiVersion -cne $info.apiVersion) { throw 'SDK API version mismatch' }
    } else {
        $fw = $info.framework
        $runtime = (Invoke-PackageTest "$root\tools\ofcm\ofcm.exe" @('validate',"$root\Mods\OFCM",'--json') | ConvertFrom-Json).runtime
        if ($runtime.apiVersion -cne $info.apiVersion -or $fw.features -cnotcontains 'map.primary@1' -or
            ($fw.features -join ',') -cne ($runtime.client -join ',')) { throw 'Runtime features differ from the packaged CLI' }
        $contract = Get-Content -LiteralPath "$PSScriptRoot/../tools/Rf4.Ofcm.Cli/runtime-requirements.json" -Raw | ConvertFrom-Json
        if ($fw.schema -ne 1 -or $fw.bepInExVersion -cne $contract.bepInExVersion -or $fw.unityVersion -cne $contract.unityVersion -or
            ($fw.requiredInterop -join ',') -cne ($contract.requiredInterop -join ',') -or
            $fw.interop -cnotin 'local','bundled') { throw 'Invalid framework contract' }
        foreach ($path in 'winhttp.dll','doorstop_config.ini','dotnet/coreclr.dll','BepInEx/core/BepInEx.Unity.IL2CPP.dll',
            'BepInEx/plugins/OFCM/Rf4.Ofcm.Api.dll','BepInEx/plugins/OFCM/Rf4.Ofcm.Core.dll','BepInEx/plugins/OFCM/Rf4.Ofcm.BepInEx.dll') {
            if ($inventory[$path] -cne 'framework') { throw "Missing framework entry: $path" }
        }
        if ($inventory['tools/ofcm/ofcm.exe'] -cne 'playerTools' -or
            $inventory['BepInEx/config/community.ofcm.loader.cfg'] -cne 'configuration') { throw 'Invalid player components' }
        if ($fw.interop -eq 'bundled') {
            if ($info.target -ne 'Staging') { throw 'Only Staging may bundle interop' }
            foreach ($dll in $fw.requiredInterop) {
                if ($inventory["BepInEx/interop/$dll"] -cne 'interop') { throw "Incomplete interop: $dll" }
            }
        } elseif ($info.files.component -contains 'interop' -or $info.files.path -match '^BepInEx/(interop|unity-libs)/') {
            throw 'Local interop unexpectedly included'
        }
    }
    if ($info.target -eq 'Sdk') {
        Invoke-PackageTest "$root\bin\ofcm-dev.exe" @('prepare','--game-dir',$root) 2
        if ((Test-Path "$root\BepInEx") -or !(Test-Path "$root\bin\ofcm-sign.exe")) { throw 'Invalid SDK layout' }
        $dev = "$root\bin\ofcm-dev.exe"
        Test-ContentPreflight $dev $temp
        Test-AuthorChecks $dev $temp
        $catalog = "$temp\hub-catalog"
        Invoke-PackageTest $dev @('new','example.catalog',$catalog,'--template','declarative')
        $rows = "$catalog\shared\content.json"
        Set-Content $rows '{"content":[{"kind":"gear","gearKind":"rod","item":{"localId":"rod","categoryId":3}},{"kind":"example","localId":"test"}]}'
        $original = (Get-FileHash $rows).Hash
        $hubZip = "$temp\catalog-hub.zip"
        $hub = Invoke-PackageTest $dev @('pack',$catalog,$hubZip,'--hub-compatible','--json') | ConvertFrom-Json
        if (!$hub.ok -or $hub.export.expandedIds -ne 3 -or (Get-FileHash $rows).Hash -ne $original) {
            throw 'Hub export failed to expand IDs or modified the source directory'
        }
        [IO.Compression.ZipFile]::ExtractToDirectory($hubZip,"$temp\hub-result")
        $expanded = (Get-Content "$temp\hub-result\shared\content.json" -Raw | ConvertFrom-Json).content
        if ($expanded[0].kind -ne 'item' -or !$expanded[0].id -or $expanded[0].id -ne $expanded[1].item.id -or !$expanded[2].id) {
            throw 'Hub export lost item identity or generated IDs'
        }
        Invoke-PackageTest $dev @('check',$hubZip,'--sha256',$hub.sha256)
        foreach ($case in @(
            @{ Name='dependency'; Field='dependencies'; Value=@('bad.') },
            @{ Name='loadAfter'; Field='loadAfter'; Value=@('bad.') })) {
            $dir = "$temp\hub-bad-$($case.Name)"
            Copy-Item $catalog $dir -Recurse
            $manifest = Get-Content "$dir\mod.json" -Raw | ConvertFrom-Json
            $manifest | Add-Member -NotePropertyName $case.Field -NotePropertyValue $case.Value -Force
            $manifest | ConvertTo-Json -Depth 20 | Set-Content "$dir\mod.json"
            $badZip = "$temp\hub-bad-$($case.Name).zip"
            $bad = Invoke-PackageTest $dev @('pack',$dir,$badZip,'--hub-compatible','--json') 1 | ConvertFrom-Json
            if ($bad.ok -or $bad.error -notmatch $case.Field -or (Test-Path $badZip)) { throw "Hub export accepted invalid $($case.Field) ID" }
        }
        Set-Content "$catalog\ofcm-signature.json" '{}'
        $bad = Invoke-PackageTest $dev @('pack',$catalog,"$temp\signed-hub.zip",'--hub-compatible','--json') 1 | ConvertFrom-Json
        if (!$bad.error -or (Test-Path "$temp\signed-hub.zip")) { throw 'Rewrote a signed package' }
        $content = "$temp\declarative\example.shared"
        Invoke-PackageTest $dev @('new','example.shared',$content,'--template','declarative')
        if (!(Test-Path "$content\LICENSE")) { throw 'Declarative template is missing LICENSE' }
        $report = Invoke-PackageTest $dev @('check',$content,'--json') | ConvertFrom-Json
        if (!$report.ok -or $report.id -ne 'example.shared' -or $report.declaredClientContent -ne 1 -or
            !$report.digests.contractHash -or !$report.digests.serverHash) { throw 'Invalid declarative template' }
        $packed = Test-ZipReport $dev pack $content "$temp\shared.zip" 'example.shared'
        if ($packed.digests.contractHash -ne $report.digests.contractHash) { throw 'Pack lost contract digest' }
        Invoke-PackageTest $dev @('run',"$temp\declarative")
        $project = "$temp\demo"
        $out = "$project\bin\Release\net6.0"
        Invoke-PackageTest $dev @('new','example.demo',$project)
        if (!(Test-Path "$project\LICENSE")) { throw 'Managed template is missing LICENSE' }
        $null = [IO.Directory]::CreateDirectory($out)
        Set-Content "$out\stale.txt" 'not a project input'
        $zip = "$temp\demo.zip"
        $built = Test-ZipReport $dev build $project $zip 'example.demo'
        $hubBuild = Invoke-PackageTest $dev @('build',$project,"$temp\demo-hub.zip",'--json','--hub-compatible') | ConvertFrom-Json
        if (!$hubBuild.ok -or $hubBuild.export.expandedIds -ne 0) { throw 'Managed Hub export failed' }
        $projectManifest = "$project\mod.json"
        $originalProjectManifest = Get-Content $projectManifest -Raw
        foreach ($case in @(
            @{ Name='feature'; Value=@{ client=@('bad') }; Error='runtime features' },
            @{ Name='api'; Value=@{ client=@('map.primary@1') }; Api='0.8.0'; Error='apiVersion 0\.9\.0' },
            @{ Name='server'; Value=@{ server=@('water.habitat@1') }; Error='enabled server section' })) {
            try {
                $manifest = $originalProjectManifest | ConvertFrom-Json
                $manifest | Add-Member -NotePropertyName requiresRuntime -NotePropertyValue $case.Value -Force
                if ($case.ContainsKey('Api')) { $manifest | Add-Member -NotePropertyName apiVersion -NotePropertyValue $case.Api -Force }
                $manifest | ConvertTo-Json -Depth 20 | Set-Content $projectManifest
                $badZip = "$temp\hub-bad-$($case.Name).zip"
                $bad = Invoke-PackageTest $dev @('build',$project,$badZip,'--hub-compatible','--json') 1 | ConvertFrom-Json
                if ($bad.ok -or $bad.error -notmatch $case.Error -or (Test-Path $badZip)) { throw "Hub export accepted invalid $($case.Name) requiresRuntime" }
            } finally {
                Set-Content $projectManifest $originalProjectManifest
            }
        }
        $duplicate = Invoke-PackageTest $dev @('build',$project,$zip,'--json') 1 | ConvertFrom-Json
        if ($duplicate.ok -or !$duplicate.error -or (Get-FileHash $zip).Hash -ne $built.sha256) { throw 'Overwrote existing ZIP' }
        $dest = "$temp\mods\example.demo"
        [IO.Compression.ZipFile]::ExtractToDirectory($zip,$dest)
        $checked = Invoke-PackageTest $dev @('check',$dest,'--json') | ConvertFrom-Json
        if (!$checked.ok -or $checked.fileCount -ne $built.fileCount -or (Test-Path "$dest\stale.txt") -or
            !(Test-Path "$dest\Starter.dll")) { throw 'Incorrect managed ZIP contents' }
        Invoke-PackageTest $dotnet @('build',"$project\Starter.csproj",'-c','Release',"-p:OfcmSdkRoot=$root",
            "-p:OfcmRequiredApiVersion=$($info.apiVersion)")
        if (Test-Path "$out\Rf4.Ofcm.Api.dll") { throw 'API reference copied into project output' }
        $mismatch = Invoke-PackageTest $dotnet @('build',"$project\Starter.csproj",'-c','Release',
            "-p:OfcmSdkRoot=$root",'-p:OfcmRequiredApiVersion=0.0.1') 1
        if (!($mismatch -match 'requires OFCM API 0\.0\.1')) { throw 'Missing SDK mismatch diagnostic' }
        $partial = "$temp\partial sdk"
        $null = [IO.Directory]::CreateDirectory("$partial\build")
        Copy-Item "$root\build\Ofcm.Mod.props" "$partial\build"
        $missing = Invoke-PackageTest $dotnet @('build',"$project\Starter.csproj",'-c','Release',
            "-p:OfcmSdkRoot=$partial") 1
        if (!($missing -match 'OFCM SDK reference is missing')) { throw 'Missing SDK reference did not block build' }
        Invoke-PackageTest $dev @('pack',$out,"$temp\manual.zip")
        Invoke-PackageTest $dev @('validate',"$temp\mods")
        Invoke-PackageTest $dev @('run',"$temp\mods")
        Copy-Item "$root\ref\net6.0\Rf4.Ofcm.Api.dll" $out
        Invoke-PackageTest $dev @('pack',$out,"$temp\invalid.zip") 1
        if (Test-Path "$temp\invalid.zip") { throw 'Invalid package was published' }
        $badZip = "$temp\failed.zip"
        Set-Content "$project\second.csproj" '<Project />'
        $bad = Invoke-PackageTest $dev @('build',$project,$badZip,'--json') 1 | ConvertFrom-Json
        if ($bad.ok -or $bad.error -notmatch 'one .csproj') { throw 'Ambiguous project accepted' }
        $proj = "$project\Starter.csproj"
        (Get-Content $proj -Raw).Replace('</Project>', '<ItemGroup><Reference Update="Rf4.Ofcm.Api" Private="true" /></ItemGroup></Project>') | Set-Content $proj
        $bad = Invoke-PackageTest $dev @('build',$proj,$badZip,'--json') 1 | ConvertFrom-Json
        if ($bad.ok -or $bad.error -notmatch 'Rf4.Ofcm.Api.dll' -or (Test-Path $badZip)) { throw 'Host assembly published' }
        Set-Content "$project\Starter.cs" '#error expected compiler failure'
        $bad = Invoke-PackageTest $dev @('build',$proj,$badZip,'--json') 1 | ConvertFrom-Json
        if ($bad.ok -or $bad.error -notmatch 'dotnet build failed' -or (Test-Path $badZip)) { throw 'Failed build published' }
    } elseif ($info.target -eq 'Client') {
        if ($info.files.path -match '^(sdk|templates|samples|build|ref|bin|Mods|BepInEx/interop|rf4_x64_Data)/|/(ofcm-dev|ofcm-sign|check-server)\.(exe|dll)$|^tools/ofcm/System\.IO\.Hashing\.dll$') {
            throw 'Unexpected player package entries'
        }
        foreach ($name in 'Api','Core','BepInEx') {
            if (!(Test-Path "$root\BepInEx\plugins\OFCM\Rf4.Ofcm.$name.dll")) { throw "Missing host assembly: $name" }
        }
        $player = "$root\tools\ofcm\ofcm.exe"
        Test-ContentPreflight $player $temp
        & "$PSScriptRoot\test-doctor.ps1" $player
        $env:RF4_OFCM_PRIVATE_SERVER_ONLY = '0'
        Invoke-PackageTest $player @('prepare') 1
        $env:RF4_OFCM_PRIVATE_SERVER_ONLY = '1'
        Invoke-PackageTest $player @('prepare') 1
        if (Test-Path "$root\.ofcm\native\state.json") { throw 'Missing game assembly did not block prepare' }
        Invoke-PackageTest $player @('manifest',"$root\Mods\OFCM") 2
        Invoke-PackageTest "$root\tools\ofcm\Rf4.Ofcm.Cli.exe" @('validate',"$root\Mods\OFCM")
        Invoke-PackageTest "$root\tools\ofcm\scene\python.exe" @('-B',"$root\tools\ofcm\scene\ofcm_native_scene.py",'--help')
        Invoke-PackageTest "$root\tools\ofcm\scene\python.exe" @('-I','-B',"$root\tools\ofcm\scene\ofcm_rebase.py",'--help')
        Invoke-PackageTest "$root\tools\ofcm\scene\python.exe" @('-I','-B',"$root\tools\ofcm\scene\ofcm_water_scene.py",'--check-runtime')
        if (!(Test-Path "$root\tools\ofcm\scene\requirements-win-x64.txt" -PathType Leaf)) { throw 'Missing scene requirements' }
        Invoke-PackageTest "$root\tools\ofcm\scene\python.exe" @('-I','-B',"$PSScriptRoot\..\tools\bundle\test_composition.py",$player)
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
