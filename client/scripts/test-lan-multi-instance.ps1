#Requires -Version 7.2
param(
    [Parameter(Mandatory)][string]$GameDir,
    [Parameter(Mandatory)][string]$Ofcm,
    [string]$ModDir = "$PSScriptRoot\..\samples\Rf4.Ofcm.LanMultiInstance\bin\Release\net6.0"
)
$ErrorActionPreference = 'Stop'
$base = Join-Path $GameDir 'rf4_x64_Data\boot.config'
$original = [IO.File]::ReadAllBytes($base)
$text = [Text.Encoding]::UTF8.GetString($original)
$expected = $text.Replace("single-instance=`n", '')
if ($expected.Length -ne $text.Length - 17) { throw 'Expected one original single-instance entry.' }
$artifacts = [IO.Path]::GetFullPath("$PSScriptRoot\..\..\artifacts")
$temp = [IO.Directory]::CreateDirectory((Join-Path $artifacts ('ofcm-multi-' + [Guid]::NewGuid().ToString('N')))).FullName
try {
    $data = [IO.Directory]::CreateDirectory("$temp\rf4_x64_Data").FullName
    $boot = Join-Path $data 'boot.config'
    Copy-Item -LiteralPath "$GameDir\GameAssembly.dll" -Destination $temp
    Copy-Item -LiteralPath $base -Destination $boot
    & $Ofcm validate $ModDir
    if ($LASTEXITCODE) { throw 'Invalid Mod.' }
    foreach ($attempt in 1,2) {
        & $Ofcm native apply $ModDir --game-dir $temp
        if ($LASTEXITCODE -or [IO.File]::ReadAllText($boot) -cne $expected) { throw "Apply $attempt failed." }
    }
    & $Ofcm native restore --game-dir $temp
    if ($LASTEXITCODE -or (Get-FileHash $boot).Hash -ne (Get-FileHash $base).Hash) { throw 'Restore failed.' }
    [IO.File]::AppendAllText($boot, "unexpected-setting=1`n")
    $before = (Get-FileHash $boot).Hash
    & $Ofcm native apply $ModDir --game-dir $temp
    if (!$LASTEXITCODE -or (Get-FileHash $boot).Hash -ne $before) { throw 'Unexpected baseline accepted or changed.' }
    Write-Host 'LAN multi-instance patch checks passed.'
    $global:LASTEXITCODE = 0
} finally {
    $dir = Get-Item -LiteralPath $temp
    if ($dir.Parent.FullName -eq $artifacts -and $dir.Name.StartsWith('ofcm-multi-') -and !$dir.LinkType) {
        Remove-Item -LiteralPath $dir.FullName -Recurse -Force
    }
}
