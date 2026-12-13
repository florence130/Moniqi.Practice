$ErrorActionPreference = 'Stop'
$integrationRoot = $PSScriptRoot
$workspaceRoot = (Resolve-Path (Join-Path $integrationRoot '../../..')).Path
$sourceRoot = Join-Path $workspaceRoot 'Native/Runtime'
$files = @(Get-ChildItem (Join-Path $integrationRoot 'single-path-candidate') -File | ForEach-Object { @{ Name=$_.Name; Length=$_.Length; Sha256=(Get-FileHash $_.FullName).Hash } })
$baseline = @{}
$archive = [IO.Compression.ZipFile]::OpenRead((Join-Path $integrationRoot 'upstream.zip'))
try {
    foreach ($entry in $archive.Entries) {
        if (!$entry.Name) { continue }
        $relative = $entry.FullName.Substring($entry.FullName.IndexOf('/') + 1)
        $stream = $entry.Open()
        try { $baseline[$relative] = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
        finally { $stream.Dispose() }
    }
} finally { $archive.Dispose() }
$sourceChanges = @(foreach ($file in (Get-ChildItem $sourceRoot -Recurse -File)) {
    $relative = [IO.Path]::GetRelativePath($sourceRoot, $file.FullName).Replace('\','/')
    if ($relative -match '(^|/)(obj|bin|\.git)/') { continue }
    $hash = (Get-FileHash $file.FullName).Hash
    if (!$baseline.ContainsKey($relative)) { @{Path=$relative; Change='Added'; Sha256=$hash} }
    elseif ($baseline[$relative] -ne $hash) { @{Path=$relative; Change='Modified'; Sha256=$hash} }
    $baseline.Remove($relative)
})
$sourceChanges += @(foreach ($relative in $baseline.Keys) { @{Path=$relative; Change='Deleted'; Sha256=$null} })
$integratedResults = Join-Path $integrationRoot 'test-results/cn-integrated.trx'
$integratedTests = $null
if (Test-Path $integratedResults) {
    [xml]$trx = Get-Content -Raw $integratedResults
    $integratedTests = @{ Counters=$trx.TestRun.ResultSummary.Counters.OuterXml; TrxSha256=(Get-FileHash $integratedResults).Hash; NativeCalls=$false }
}
$territoryResults = Join-Path $integrationRoot 'test-results/cn-territory.trx'
$territoryTests = $null
if (Test-Path $territoryResults) {
    [xml]$trx = Get-Content -Raw $territoryResults
    $territoryTests = @{ Counters=$trx.TestRun.ResultSummary.Counters.OuterXml; TrxSha256=(Get-FileHash $territoryResults).Hash; NativeCalls=$false }
}
$manifest = [ordered]@{
    Upstream='https://github.com/anomek/AnoMech'; Commit='5d5dce2309efafae0338099e17f0fd5007eddf04'; ForkVersion='0.8.0'; SourceModified=$true
    ArchiveSha256=(Get-FileHash (Join-Path $integrationRoot 'upstream.zip')).Hash
    BaselineBuild=@{Errors=0;Warnings=1;Output='build/AnoMech.dll'}
    BaselineTests=@{ExaflaresPassed=12;CatalogStrategyCasesPassed=33;CatalogSeedsPerCase=1;Failed=0}
    ControlTests=(Get-Content -Raw (Join-Path $integrationRoot 'control-tests/result.json') | ConvertFrom-Json)
    IntegratedTests=$integratedTests
    TerritorySyncTests=$territoryTests
    References=@(@('Dalamud.dll','FFXIVClientStructs.dll','Lumina.dll','Lumina.Excel.dll') | ForEach-Object { @{Name=$_;Sha256=(Get-FileHash (Join-Path $workspaceRoot "Tools/NativeHostCN/Dalamud/$_")).Hash}})
    ModifiedSource=$sourceChanges
    SinglePathCandidate=$files
    Deployed=$false; RuntimeVerified=$false
}
$manifest | ConvertTo-Json -Depth 10 | Set-Content -Encoding utf8 (Join-Path $integrationRoot 'manifest.json')
