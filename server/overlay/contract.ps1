# Shared by overlay verification and every distribution entry point.
function Test-OfcmHostRange([string]$Range, [string]$Actual) {
    if ($Range -cnotmatch '\A(?:(?:>=|<=|>|<|=)?[1-9][0-9]{0,5})(?: (?:>=|<=|>|<|=)?[1-9][0-9]{0,5}){0,7}\z') {
        throw "Invalid RF4SS Host API range: $Range"
    }
    $min = 1
    $max = 999999
    foreach ($term in $Range.Split(' ')) {
        $number = [int]($term -replace '^[<>=]+', '')
        switch -Regex ($term) {
            '^>=' { $min = [Math]::Max($min, $number); break }
            '^<=' { $max = [Math]::Min($max, $number); break }
            '^>'  { $min = [Math]::Max($min, $number + 1); break }
            '^<'  { $max = [Math]::Min($max, $number - 1); break }
            default { $min = [Math]::Max($min, $number); $max = [Math]::Min($max, $number) }
        }
    }
    if ($min -gt $max) { throw "Empty RF4SS Host API range: $Range" }
    return $Actual -cmatch '\A[1-9][0-9]{0,5}\z' -and [int]$Actual -ge $min -and [int]$Actual -le $max
}

function Assert-OfcmCapabilities($Names) {
    if ($Names -isnot [array] -or $Names.Count -lt 1 -or $Names.Count -gt 128) {
        throw 'Expected a nonempty list of RF4SS capabilities'
    }
    $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($name in $Names) {
        if ($name -isnot [string] -or $name -cnotmatch '\A[a-z][a-z0-9-]{0,63}\z' -or !$seen.Add($name)) {
            throw "Invalid or duplicate RF4SS capability: $name"
        }
    }
}

function Read-OfcmContract([string]$Api, [string]$Game) {
    $data = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'compatibility.json') -Raw | ConvertFrom-Json
    $pin = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'upstream.lock.json') -Raw | ConvertFrom-Json
    if ($data -is [array] -or $data.schema -is [string] -or $data.schema -ne 1 -or $data.component -cne 'ofcm' -or
        $data.apiVersion -cnotmatch '\A[0-9]+\.[0-9]+\.[0-9]+\z' -or ($Api -and $data.apiVersion -cne $Api) -or
        $data.gameVersion -cne $pin.gameClientVersion -or ($Game -and $data.gameVersion -cne $Game) -or
        $data.requires.gameVersion -cne $data.gameVersion -or $data.requires.rf4ssHostApi -isnot [string]) {
        throw 'Invalid OFCM compatibility manifest or mismatched API/game'
    }
    Assert-OfcmCapabilities $data.capabilities
    $null = Test-OfcmHostRange $data.requires.rf4ssHostApi '1'
    return $data
}

function Assert-OfcmUpstream($Contract, $Upstream) {
    if ($Upstream -is [array] -or $Upstream.schema -is [string] -or $Upstream.schema -ne 1 -or
        $Upstream.component -cne 'rf4ss' -or $Upstream.gameVersion -cne $Contract.requires.gameVersion -or
        $Upstream.hostApi -isnot [string] -or !(Test-OfcmHostRange $Contract.requires.rf4ssHostApi $Upstream.hostApi)) {
        throw "Unsupported RF4SS game or Host API. Required: $($Contract.gameVersion), $($Contract.requires.rf4ssHostApi)"
    }
    Assert-OfcmCapabilities $Upstream.capabilities
    foreach ($capability in $Contract.capabilities) {
        if ($Upstream.capabilities -cnotcontains $capability) { throw "Missing RF4SS capability: $capability" }
    }
}
