# Read only the project routing table. Never evaluate Markdown or run the listed checks.
[CmdletBinding(DefaultParameterSetName='List')]
param(
    [Parameter(ParameterSetName='Select', Mandatory, Position=0)][string[]]$Area,
    [Parameter(ParameterSetName='List')][switch]$List,
    [Parameter(ParameterSetName='Check', Mandatory)][switch]$Check
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$prefix = @{
    R = 'Native/Runtime/AnoMech/'
    C = 'Native/Runtime/AnoMech/Core/Combat/'
    N = 'Native/Runtime/AnoMech/Core/Native/Implementations/'
    T = 'Native/Runtime/tests/AnoMech.Tests/'
}
function Expand-Entry([string]$entry) {
    if ($entry -match '^([RCNT])/(.+)$') { $entry = $prefix[$Matches[1]] + $Matches[2] }
    if ($entry -cnotmatch '^(Native|Sources|Tools)/([a-zA-Z0-9_-][a-zA-Z0-9_.-]*/)*([a-zA-Z0-9_-][a-zA-Z0-9_.-]*)?(#[a-zA-Z0-9_]+)?$') {
        throw 'Invalid project path in CHANGE-MAP.md.'
    }
    $entry
}
$routes = [ordered]@{}
foreach ($line in Get-Content -LiteralPath (Join-Path $root 'Sources/CHANGE-MAP.md') -Encoding UTF8) {
    if (!$line.StartsWith('|') -or $line.StartsWith('| Area |') -or $line.StartsWith('| --- |')) { continue }
    $cells = $line.Trim('|').Split('|').Trim()
    $id = $cells[0]
    if ($cells.Count -ne 5 -or $id -cnotmatch '^[a-z][a-z0-9-]*$' -or $routes.Contains($id) -or $cells -contains '') {
        throw 'Malformed or duplicate route in CHANGE-MAP.md.'
    }
    $routes[$id] = [pscustomobject]@{
        Area = $id; Symptom = $cells[1]
        Trace = @($cells[2] -split '\s+' | ForEach-Object { Expand-Entry $_ })
        Compare = $cells[3]
        Checks = @($cells[4] -split '\s+' | ForEach-Object { Expand-Entry $_ })
    }
}
if (!$routes.Count) { throw 'No routes in CHANGE-MAP.md.' }
if ($Check) {
    $entries = @($routes.Values | ForEach-Object { $_.Trace; $_.Checks } | Sort-Object -Unique)
    foreach ($entry in $entries) {
        $path, $method = $entry -split '#', 2
        $file = Join-Path $root $path
        $kind = if ($path.EndsWith('/')) { 'Container' } else { 'Leaf' }
        if (!(Test-Path -LiteralPath $file -PathType $kind)) { throw "Missing: $path" }
        if ($method -and !(Select-String -LiteralPath $file -Pattern "\b$method\s*\(" -Quiet)) { throw "Missing: $entry" }
    }
    "Validated $($routes.Count) routes and $($entries.Count) unique references."
} elseif ($Area) {
    $ids = @($Area | Select-Object -Unique)
    foreach ($id in $ids) { if (!$routes.Contains($id)) { throw 'Unknown area. Use -List.' } }
    foreach ($id in $ids) {
        $row = $routes[$id]
        "[$($row.Area)] $($row.Symptom)"
        $row.Trace | ForEach-Object { "  $_" }
        "Check: $($row.Compare)"
        'Focused check candidates:'
        $row.Checks | ForEach-Object { "  $_" }
    }
} else {
    $routes.Values | Select-Object Area, Symptom
}
