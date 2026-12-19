$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../server/overlay/contract.ps1')

function Assert-Rejected([scriptblock]$Action) {
    try { & $Action } catch { return }
    throw "Should have rejected $Action"
}

foreach ($range in '1', '=1', '>=1 <2', '<=1') {
    if (!(Test-OfcmHostRange $range '1') -or (Test-OfcmHostRange $range '2')) { throw "Wrong result for $range" }
}
foreach ($range in '', '>0', '01', '1.0', '>=1<2', '=>1', '==1', '1 2', '>=2 <2', '>=1 ', '1||2', '1x', '0001', '1000000') {
    Assert-Rejected { Test-OfcmHostRange $range '1' }
}
if (!(Test-OfcmHostRange '>1 <=3' '3') -or (Test-OfcmHostRange '>=1' '+1')) { throw 'Invalid API matching' }
$contract = Read-OfcmContract
$upstream = [pscustomobject]@{ schema=1; component='rf4ss'; gameVersion=$contract.gameVersion
    hostApi='1'; capabilities=@($contract.capabilities) + 'future-capability' }
Assert-OfcmUpstream $contract $upstream
foreach ($entry in @(@('hostApi','2'), @('hostApi',1), @('gameVersion','4.0.1'), @('component','hub'),
                     @('capabilities', @('build-info')), @('capabilities', (@($upstream.capabilities) + 'build-info')))) {
    $bad = $upstream.PSObject.Copy()
    $bad.($entry[0]) = $entry[1]
    Assert-Rejected { Assert-OfcmUpstream $contract $bad }
}
Write-Host 'OFCM host compatibility checks passed.'
