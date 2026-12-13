param([switch]$TestExaflares)
$ErrorActionPreference = 'Stop'
$integrationRoot = $PSScriptRoot
$workspaceRoot = (Resolve-Path (Join-Path $integrationRoot '../../..')).Path
$commit = '5d5dce2309efafae0338099e17f0fd5007eddf04'
$sourceRoot = Join-Path $workspaceRoot 'Native/Runtime'
$sdk = Join-Path $workspaceRoot 'Tools/vendor/dotnet-sdk10/dotnet.exe'
$references = (Join-Path $workspaceRoot 'Tools/NativeHostCN/Dalamud') + '/'
if (!(Test-Path (Join-Path $sourceRoot 'AnoMech/AnoMech.csproj'))) {
    throw 'The main runtime source is missing from Native/Runtime; do not recreate a second source tree.'
}
$output = (Join-Path $integrationRoot 'build') + '/'
& $sdk build (Join-Path $sourceRoot 'AnoMech/AnoMech.csproj') -c Release "-p:DalamudLibPath=$references" "-p:OutputPath=$output"
if ($LASTEXITCODE -ne 0) { throw "Candidate build failed: $LASTEXITCODE" }
if ($TestExaflares) {
    $testOutput = (Join-Path $integrationRoot 'test-build') + '/'
    & $sdk test (Join-Path $sourceRoot 'tests/AnoMech.Tests/AnoMech.Tests.csproj') -c Release "-p:DalamudLibPath=$references" "-p:OutputPath=$testOutput" --filter 'FullyQualifiedName~UcobP5ExaflaresScenarioTests' --logger 'trx;LogFileName=exaflares.trx' --results-directory (Join-Path $integrationRoot 'test-results')
    if ($LASTEXITCODE -ne 0) { throw "Scenario tests failed: $LASTEXITCODE" }
}
