#Requires -Version 7.2
[CmdletBinding()]
param(
    [ValidateRange(1, 16)][int]$Count = 1,
    [ValidatePattern('^[a-zA-Z0-9_-]{1,16}$')][string]$Region = 'CN',
    [ValidateRange(640, 7680)][int]$Width = 960,
    [ValidateRange(360, 4320)][int]$Height = 540,
    [switch]$PrepareOnly,
    [string]$GameDir,
    [switch]$Restore
)
$ErrorActionPreference = 'Stop'
$client = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..'))
$cli = Join-Path $client 'tools\ofcm\ofcm.exe'
$root = if ($GameDir) { (Resolve-Path -LiteralPath $GameDir).ProviderPath } else { $client }
$exe = Join-Path $root 'rf4_x64.exe'
$boot = Join-Path $root 'rf4_x64_Data\boot.config'
if (!(Test-Path -LiteralPath $cli -PathType Leaf) -or !(Test-Path -LiteralPath $exe -PathType Leaf)) {
    throw 'Install this Mod under <offline RF4>\Mods\OFCM\community.ofcm.lan-multi-instance with OFCM Client 0.9.'
}
$state = Join-Path $root '.ofcm\native\state.json'
$patch = (Get-Content -LiteralPath "$PSScriptRoot\mod.json" -Raw -Encoding UTF8 | ConvertFrom-Json).client.native.files[0]

function Assert-OwnTransaction {
    $files = (Get-Content -LiteralPath $state -Raw -Encoding UTF8 | ConvertFrom-Json).files
    if ($files.Count -ne 1 -or $files[0].ownerModId -ne 'community.ofcm.lan-multi-instance' -or
        $files[0].targetRelativePath -ne $patch.path -or $files[0].installedSha256 -ne $patch.targetSha256) {
        throw 'This copy has other native Mods. Manage them together with OFCM prepare.'
    }
}
if ($Restore) {
    if (!$GameDir) { throw 'For an installed Mod, disable it and run OFCM prepare. Use -Restore only with -GameDir.' }
    Assert-OwnTransaction
    & $cli native restore --game-dir $root
    if ($LASTEXITCODE -ne 0 -or (Get-FileHash -LiteralPath $boot).Hash -ne $patch.baseSha256) {
        throw 'Restore failed. Close RF4 and check the OFCM transaction.'
    }
    return
}
if (Test-Path -LiteralPath "$root\steam_api64.dll") {
    throw 'This launcher requires an offline simulator client. Steam authentication is not supported.'
}

# Require both RF4 API host mappings to resolve exclusively to a local test network.
# Do not edit hosts, certificates, Steam files or the stored game session.
function Test-LanAddress([Net.IPAddress]$Address) {
    if ($Address.IsIPv4MappedToIPv6) { $Address = $Address.MapToIPv4() }
    if ([Net.IPAddress]::IsLoopback($Address)) { return $true }
    $bytes = $Address.GetAddressBytes()
    if ($bytes.Length -eq 16) { return ($bytes[0] -band 0xfe) -eq 0xfc }
    return $bytes[0] -eq 10 -or ($bytes[0] -eq 172 -and $bytes[1] -ge 16 -and $bytes[1] -le 31) -or
        ($bytes[0] -eq 192 -and $bytes[1] -eq 168)
}
function Assert-LanNetwork {
    foreach ($suffix in 'ru','com') {
        $addresses = [Net.Dns]::GetHostAddresses("api.rf4game.$suffix")
        if (!$addresses.Count -or @($addresses | Where-Object { !(Test-LanAddress $_) }).Count) {
            throw 'RF4 API must point to loopback or a private LAN. Check the simulator routing before starting.'
        }
    }
}

Assert-LanNetwork
$oldAck = $env:RF4_OFCM_PRIVATE_SERVER_ONLY
try {
    $env:RF4_OFCM_PRIVATE_SERVER_ONLY = '1'
    $report = & $cli doctor --game-dir $client --runtime-only --json | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or !$report.ok) {
        throw "OFCM doctor failed: $($report.issues.message -join ' | ')"
    }
    if ($report.mods.order.id -notcontains 'community.ofcm.lan-multi-instance') {
        throw 'Steam版RF4多开未启用或未安装，请在 OFCM 中启用后再启动。'
    }
    $running = @(Get-Process -Name rf4_x64 -ErrorAction SilentlyContinue)
    if ($GameDir) {
        if (Test-Path -LiteralPath $state) { Assert-OwnTransaction }
        elseif ((Get-FileHash -LiteralPath $boot).Hash -ne $patch.baseSha256) {
            throw 'Unsupported boot.config or missing original backup. No changes made.'
        }
    }
    if (!$running.Count) {
        if ($GameDir) {
            # Only apply this package to an existing offline EXE. Never reconcile away other Mods.
            & $cli native apply $PSScriptRoot --game-dir $root
        } else {
            & $cli prepare --game-dir $root
        }
        if ($LASTEXITCODE -ne 0) { throw 'OFCM prepare failed. No client started.' }
    } elseif ($PrepareOnly) {
        throw 'Close all RF4 windows before preparing the Mod.'
    }
    & $cli native verify --game-dir $root
    if ($LASTEXITCODE -ne 0) { throw 'OFCM verification failed. Close all clients and prepare again.' }
    if ((Get-FileHash -LiteralPath $boot -Algorithm SHA256).Hash -ne $patch.targetSha256) {
        throw 'Unexpected boot.config. Close all RF4 clients, check the client build and run prepare.'
    }
    if ($PrepareOnly) { return }

    $logs = [IO.Directory]::CreateDirectory((Join-Path $root '.ofcm\lan-logs')).FullName
    $run = Get-Date -Format 'yyyyMMdd-HHmmss-fff'
    $children = @()
    $offset = $running.Count
    for ($i = 1; $i -le $Count; $i++) {
        Assert-LanNetwork
        $slot = $offset + $i
        $log = Join-Path $logs "$run-$PID-$slot.log"
        $start = New-Object Diagnostics.ProcessStartInfo
        $start.FileName = $exe
        $start.WorkingDirectory = $root
        $start.UseShellExecute = $false
        $start.EnvironmentVariables['OFCM_LAN_SLOT'] = "$slot"
        foreach ($arg in @('-region', $Region, '-screen-fullscreen', '0', '-screen-width', $Width,
                           '-screen-height', $Height, '-logFile', $log)) { $start.ArgumentList.Add("$arg") }
        $child = [Diagnostics.Process]::Start($start)
        $children += $child
        Write-Host "Steam版RF4多开 #$slot  PID $($child.Id)  $log"
        # A BepInEx console can own MainWindowHandle before Unity initializes.
        $deadline = [DateTime]::UtcNow.AddSeconds(150)
        while (!$child.HasExited) {
            if ((Test-Path -LiteralPath $log) -and
                (Select-String -LiteralPath $log -Pattern '^Initialize engine version:' -Quiet)) { break }
            if ([DateTime]::UtcNow -ge $deadline) { throw "Unity did not initialize for PID $($child.Id). Check $log" }
            Start-Sleep -Milliseconds 500
        }
        Start-Sleep -Seconds 2
        foreach ($process in $children) {
            if ($process.HasExited) { throw "RF4 PID $($process.Id) exited ($($process.ExitCode)). Check $logs" }
        }
    }
} finally {
    $env:RF4_OFCM_PRIVATE_SERVER_ONLY = $oldAck
}
