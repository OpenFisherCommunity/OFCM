[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$errors = [System.Collections.Generic.List[string]]::new()

$forbiddenNames = @(
    'GameAssembly.dll',
    'global-metadata.dat',
    'config.yaml',
    '.ofcm-trust.json'
)
$forbiddenExtensions = @('.db', '.sqlite', '.sqlite3', '.log', '.pem', '.key', '.pfx', '.p12')
$forbiddenPathParts = @('\bin\', '\obj\', '\.deps\', '\artifacts\', '\server_data\', '\TestResults\', '\.vs\')

# Only inspect files that are tracked or would be visible to Git. Build outputs
# such as bin/obj are ignored and may legitimately exist when this script runs
# after a build; force-added artifacts still appear in --cached and are caught.
$relativeFiles = & git -C $repoRoot ls-files --cached --others --exclude-standard
if ($LASTEXITCODE -ne 0) {
    throw 'git ls-files failed'
}

$files = foreach ($relative in $relativeFiles) {
    $fullPath = Join-Path $repoRoot $relative
    if (Test-Path -LiteralPath $fullPath -PathType Leaf) {
        Get-Item -LiteralPath $fullPath -Force
    }
}

$files | ForEach-Object {
    $relative = [IO.Path]::GetRelativePath($repoRoot, $_.FullName)
    if ($forbiddenNames -contains $_.Name) {
        $errors.Add("Forbidden file: $relative")
    }
    if ($forbiddenExtensions -contains $_.Extension.ToLowerInvariant()) {
        $errors.Add("Forbidden extension: $relative")
    }
    foreach ($part in $forbiddenPathParts) {
        if (('\' + $relative + '\').IndexOf($part, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
            $errors.Add("Forbidden path: $relative")
            break
        }
    }
}

$textFiles = $files | Where-Object {
    $_.Extension -in @('.cs', '.go', '.json', '.md', '.ps1', '.yml', '.yaml', '.patch')
}
$forbiddenText = @(
    'api.rf4game.ru',
    'D:\Code\rf4_monitor'
)
foreach ($file in $textFiles) {
    if ($file.FullName -eq $PSCommandPath) { continue }
    $content = [IO.File]::ReadAllText($file.FullName)
    foreach ($needle in $forbiddenText) {
        if ($content.Contains($needle, [StringComparison]::OrdinalIgnoreCase)) {
            $relative = $file.FullName.Substring($repoRoot.Length + 1)
            $errors.Add("Forbidden text '$needle': $relative")
        }
    }
}

if ($errors.Count -gt 0) {
    $errors | Sort-Object -Unique | ForEach-Object { Write-Error $_ }
    exit 1
}

Write-Host 'Public tree check passed.'
