#Requires -Version 7.2
param([Parameter(Mandatory)][string]$Player)
$ErrorActionPreference = 'Stop'
$playerPath = (Resolve-Path -LiteralPath $Player).Path
$root = Join-Path ([IO.Path]::GetTempPath()) "OFCM 诊断 $([guid]::NewGuid())"
$ack = $env:RF4_OFCM_PRIVATE_SERVER_ONLY
function Read-Report([int]$Expected, [string[]]$Options = @()) {
    $raw = & $playerPath doctor --json --game-dir $root @Options
    if ($LASTEXITCODE -ne $Expected -or @($raw).Count -ne 1) { throw "Bad doctor output: $raw" }
    $result = $raw | ConvertFrom-Json
    if ($result.schema -ne 1 -or $result.ok -ne ($Expected -eq 0)) { throw "Bad report: $raw" }
    return $result
}
function Set-Fixture([string]$Path, [string]$Text) {
    $dest = Join-Path $root $Path
    $null = [IO.Directory]::CreateDirectory((Split-Path $dest))
    [IO.File]::WriteAllText($dest, $Text)
}
try {
    $usage = & $playerPath --help
    if ($LASTEXITCODE -or ($usage -match '^\s*(new|build|check|pack|manifest|run)\b')) { throw 'Author command in player help' }
    & $playerPath build $root "$root.zip" 2>$null | Out-Null
    if ($LASTEXITCODE -ne 2 -or (Test-Path "$root.zip")) { throw 'Player accepted author build' }
    & $playerPath check "$root.zip" --json 2>$null | Out-Null
    if ($LASTEXITCODE -ne 2) { throw 'Player accepted SDK ZIP check' }
    if ((Read-Report 2 @('--unknown')).issues.code -notcontains 'usage') { throw 'Invalid arguments' }
    if ((Read-Report 1).issues.code -notcontains 'game.directory') { throw 'Missing directory' }
    $null = [IO.Directory]::CreateDirectory("$root/Mods/OFCM")
    $empty = Read-Report 1
    if ($empty.issues.code -notcontains 'config.missing' -or
        $empty.issues.path -notcontains 'BepInEx/interop/UnityEngine.InputLegacyModule.dll' -or
        $empty.issues.path -notcontains 'BepInEx/interop/Il2CppSystem.Xml.dll' -or
        $empty.issues.path -notcontains 'BepInEx/interop/UnityEngine.AudioModule.dll' -or
        $empty.issues.path -notcontains 'BepInEx/interop/UnityEngine.UI.dll' -or
        $empty.issues.path -notcontains 'BepInEx/interop/Il2Cppmscorlib.dll') { throw 'Missing files not reported' }
    foreach ($issue in $empty.issues) {
        if ($issue.code -notin 'config.missing','playerTools.missing') { Set-Fixture $issue.path 'placeholder' }
    }
    $cfg = 'BepInEx/config/community.ofcm.loader.cfg'
    $config = "[General]" + [Environment]::NewLine + "Enabled=true" + [Environment]::NewLine + "ModsDirectory=Mods/OFCM"
    Set-Fixture $cfg ($config.Replace('true','invalid'))
    if ((Read-Report 1).issues.code -notcontains 'config.invalid') { throw 'Invalid configuration' }
    Set-Fixture $cfg $config
    $env:RF4_OFCM_PRIVATE_SERVER_ONLY = '0'
    if ((Read-Report 1 @('--runtime-only')).issues.code -notcontains 'policy.acknowledgement') { throw 'Gate bypassed' }
    $env:RF4_OFCM_PRIVATE_SERVER_ONLY = '1'
    if ((Read-Report 1).issues.code -notcontains 'playerTools.missing') { throw 'Full check skipped scene tools' }
    $dll = "$root/BepInEx/plugins/OFCM/Rf4.Ofcm.Api.dll"
    $invalid = Read-Report 1 @('--runtime-only')
    if ($invalid.issues.code -notcontains 'framework.api.invalid' -or $null -ne $invalid.installedApiVersion) {
        throw 'Unreadable API not diagnosed'
    }
    $project = "$root/fixture/Rf4.Ofcm.Api.csproj"
    Set-Fixture 'fixture/Rf4.Ofcm.Api.csproj' '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>'
    Set-Fixture 'fixture/OfcmApi.cs' 'namespace Rf4.Ofcm.Api; public static class OfcmApi { public const string CurrentVersion = "0.0.1"; }'
    $dotnet = "$env:ProgramW6432\dotnet\dotnet.exe"
    if (!(Test-Path $dotnet)) { $dotnet = (Get-Command dotnet).Source }
    & $dotnet build $project -c Release -o "$root/fixture-output" --nologo
    if ($LASTEXITCODE) { throw 'Cannot build API version fixture' }
    Copy-Item -LiteralPath "$root/fixture-output/Rf4.Ofcm.Api.dll" -Destination $dll -Force
    $old = Read-Report 1 @('--runtime-only')
    if ($old.issues.code -notcontains 'framework.api.version' -or $old.installedApiVersion -ne '0.0.1') {
        throw 'Mismatched API not diagnosed'
    }
    Copy-Item -LiteralPath (Join-Path (Split-Path $playerPath) 'Rf4.Ofcm.Api.dll') -Destination $dll -Force
    $ok = Read-Report 1 @('--runtime-only')
    if (!$ok.installedApiVersion -or $ok.installedApiVersion -ne $ok.apiVersion) { throw 'Installed API missing' }
    if (!$ok.runtimeOnly -or $ok.mods.manifests -ne 0 -or $ok.issues.Count -ne 1 -or $ok.issues[0].code -ne 'game.assembly') { throw 'Invalid runtime report' }
    Set-Fixture $cfg ($config + [Environment]::NewLine + 'GameVersion=0.0.0')
    if ((Read-Report 1).issues.code -notcontains 'game.version') { throw 'Wrong game version accepted' }
    Set-Fixture $cfg $config
    Set-Fixture 'tools/ofcm/scene/python.exe' 'placeholder'
    Set-Fixture 'tools/ofcm/scene/ofcm_native_scene.py' 'placeholder'
    Set-Fixture 'tools/ofcm/scene/ofcm_rebase.py' 'placeholder'
    if ((Read-Report 1).issues.path -notcontains 'tools/ofcm/scene/ofcm_water_scene.py') {
        throw 'Independent map tools were not diagnosed'
    }
    Set-Fixture 'tools/ofcm/scene/ofcm_water_scene.py' 'placeholder'
    Set-Fixture 'tools/ofcm/scene/requirements-win-x64.txt' 'placeholder'
    $mod = 'Mods/OFCM/example.test/mod.json'
    Set-Fixture $mod '{'
    if ((Read-Report 1).issues.code -notcontains 'mods.manifest') { throw 'Invalid manifest accepted' }
    $manifest = @{id='example.test'; version='1.0.0'; apiVersion=$ok.apiVersion; dependencies=@('example.missing')
        client=@{enabled=$true;runtime='managed';entry='Example.dll';entryType='Example.Entry'}}
    Set-Fixture $mod ($manifest | ConvertTo-Json)
    Set-Fixture 'Mods/OFCM/example.test/Example.dll' 'not an assembly'
    $bad = Read-Report 1
    if ($bad.issues.code -notcontains 'mods.dependency' -or $bad.issues.modId -notcontains 'example.test') {
        throw "Missing dependency not diagnosed: $($bad.issues.message)"
    }
    Set-Fixture 'Mods/OFCM/.ofcm-disabled' 'example.test'
    if ((Read-Report 1).mods.disabled -ne 1) { throw 'Disabled mod was checked' }
    Set-Fixture 'Mods/OFCM/.ofcm-disabled' ''
    $manifest.dependencies = @()
    Set-Fixture $mod ($manifest | ConvertTo-Json)
    $before = @(Get-ChildItem -LiteralPath $root -Recurse -Force -File | Get-FileHash)
    if ((Read-Report 1).mods.order[0].id -ne 'example.test') { throw 'Missing load order' }
    & $playerPath doctor --game-dir $root
    if ($LASTEXITCODE -ne 1) { throw 'Text doctor accepted a placeholder assembly' }
    $after = @(Get-ChildItem -LiteralPath $root -Recurse -Force -File | Get-FileHash)
    if ((Compare-Object $before $after -Property Path,Hash) -or (Test-Path "$root/.ofcm")) { throw 'Doctor changed files' }
    foreach ($id in 'example.test','example.other') {
        Set-Fixture "Mods/OFCM/$id/mod.json" (@{id=$id;version='1.0.0';contentFiles=@('items.json')} | ConvertTo-Json)
        Set-Fixture "Mods/OFCM/$id/items.json" (@{content=@(@{id="$id.rod";kind='item';systemId='rod';categoryId=1})} |
            ConvertTo-Json -Depth 5)
    }
    $conflict = Read-Report 1
    if ($conflict.mods.order.Count -or $conflict.issues.Count -ne 3 -or
        $conflict.issues.code -notcontains 'mods.content-conflict' -or
        $conflict.issues.modId -notcontains 'example.test' -or $conflict.issues.modId -notcontains 'example.other') {
        throw 'Doctor did not identify both global item owners'
    }
    Set-Fixture 'Mods/OFCM/.ofcm-disabled' 'example.other'
    $restored = Read-Report 1
    if ($restored.mods.order[0].id -ne 'example.test' -or $restored.issues.Count -ne 1 -or
        $restored.issues[0].code -ne 'game.assembly') { throw 'Expected only the placeholder assembly failure' }
    # The synthetic game must fail doctor. Its enabled Mod set must still validate independently.
    $plan = & $playerPath validate "$root/Mods/OFCM" --json | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or !$plan.ok -or $plan.order.Count -ne 1 -or $plan.order[0] -ne 'example.test') {
        throw 'Enabled Mod set did not validate after disabling the conflicting owner'
    }
    Write-Host 'Player diagnostics verified'
} finally {
    $env:RF4_OFCM_PRIVATE_SERVER_ONLY = $ack
    if ((Test-Path -LiteralPath $root) -and (Split-Path (Resolve-Path $root).Path) -eq [IO.Path]::GetTempPath().TrimEnd('\')) {
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}
