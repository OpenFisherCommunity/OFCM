# Fix only the temporary reference assembly. Some CLR names in the 25034
# bindings cannot be spelled in C# (property accessors and generic arity).
param(
    [Parameter(Mandatory)][string]$ReferenceRoot,
    [Parameter(Mandatory)][string]$LoaderRoot
)

$ErrorActionPreference = 'Stop'
Add-Type -Path (Join-Path $LoaderRoot 'BepInEx/core/Mono.Cecil.dll')
$path = Join-Path $ReferenceRoot 'Assembly-CSharp.dll'
$params = [Mono.Cecil.ReaderParameters]::new()
$params.InMemory = $true
$module = [Mono.Cecil.ModuleDefinition]::ReadModule($path, $params)
try {
    if (!($module.Assembly.CustomAttributes | Where-Object {
        $_.AttributeType.FullName -ceq 'System.Runtime.CompilerServices.ReferenceAssemblyAttribute'
    })) { throw 'Expected a compile-only reference assembly' }

    foreach ($row in Get-Content "$PSScriptRoot/reference-names.txt") {
        $name, $member, $clrName = $row.Split(' ')
        $type = $module.GetType($name)
        if (!$type) { throw "Unknown contract type: $name" }
        if ($member -ceq '.type') {
            $type.Name = $clrName
        } else {
            $matchesForName = @($type.Methods | Where-Object Name -CEQ $member)
            if ($matchesForName.Count -ne 1) { throw "Expected one accessor: $name.$member" }
            $matchesForName[0].Name = $clrName
        }
    }
    $module.Write($path)
} finally {
    $module.Dispose()
}
