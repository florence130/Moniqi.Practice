param([string]$PluginDirectory, [string]$PluginUrl='', [string]$BuildRoot, [string]$UpdateBaseUrl='', [string]$FrameworkDirectory, [string]$GitHubRepository='florence130/Moniqi.Practice', [switch]$DiagnosticBuild)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'Use-ProjectCache.ps1')
Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
function Write-Package([string[]]$Files, [string]$Destination) {
    $temp = $Destination + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
    try {
        $archive = [IO.Compression.ZipFile]::Open($temp, [IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($file in $Files) {
                [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file, [IO.Path]::GetFileName($file), [IO.Compression.CompressionLevel]::Optimal) | Out-Null
            }
        } finally { $archive.Dispose() }
        if ([IO.File]::Exists($Destination)) {
            [IO.File]::Replace($temp, $Destination, $temp + '.previous')
            [IO.File]::Delete($temp + '.previous')
        } else { [IO.File]::Move($temp, $Destination) }
    } finally { [IO.File]::Delete($temp) }
}
$root=Split-Path -Parent $PSScriptRoot
if (!$BuildRoot) { $BuildRoot=Join-Path $root 'Builds' }
$qa=Join-Path $BuildRoot 'PracticeConsoleQA'
$release=Join-Path $BuildRoot 'PracticeConsole'
if (!$FrameworkDirectory) { $FrameworkDirectory=Join-Path $PSScriptRoot 'NativeHostCN/Dalamud' }
$clientBuild=Get-Content -Raw -LiteralPath (Join-Path $root 'Native/Runtime/AnoMech/Cn/cn-client-build.json') | ConvertFrom-Json
$reference = $clientBuild.KeepaliveReference
if (!$reference -or $reference.PacketContract -ne 'cn-zoneup-48-v1' -or $reference.ExecutableSha256 -notmatch '^[a-fA-F0-9]{64}$' -or !$reference.GameVersion -or ([int]$reference.Opcode -lt 1 -or [int]$reference.Opcode -gt 65535)) { throw 'Invalid CN keepalive reference in client build data.' }
if ($reference.ExecutableSha256 -ne $clientBuild.ExecutableSha256) {
    $reason = "The practice profile is for $($reference.GameVersion). The target is $($clientBuild.GameVersion) and its executable fingerprint differs."
    if (!$DiagnosticBuild) { throw "Cannot package a playable release. $reason" }
    Write-Warning "Diagnostic build only. $reason"
}
$metaText=[IO.File]::ReadAllText((Join-Path $FrameworkDirectory 'version.json'))
$meta=$metaText | ConvertFrom-Json
$frameworkGameVersion = if ($clientBuild.FrameworkGameVersion) { $clientBuild.FrameworkGameVersion } else { $clientBuild.GameVersion }
if ($meta.SupportedGameVer -ne $frameworkGameVersion -or $meta.downloadUrl -notmatch '^https://aonyx\.ffxiv\.wang/File/Get/latest\.([a-f0-9]{64})\.7z$') { throw 'Framework metadata does not match this game release.' }
$archiveHash=$Matches[1].ToUpperInvariant()
foreach ($dll in @{'Dalamud.dll'=$clientBuild.DalamudSha256; 'FFXIVClientStructs.dll'=$clientBuild.FfcsSha256}.GetEnumerator()) {
    if ((Get-FileHash -LiteralPath (Join-Path $FrameworkDirectory $dll.Key)).Hash -ne $dll.Value) { throw "$($dll.Key) differs from the CN client contract." }
}

New-Item -ItemType Directory -Force $qa,$release | Out-Null
if (!$PluginDirectory) {
    & (Join-Path $PSScriptRoot 'AnoMechReuse/integration/Build-SinglePathCandidate.ps1') -ValidationRoot (Join-Path $qa 'native') -DalamudPath $FrameworkDirectory
    $PluginDirectory=Join-Path $qa 'native/single-path-candidate'
}
if ($PluginUrl -and ([uri]$PluginUrl).Scheme -ne 'https') { throw 'PluginUrl must be HTTPS.' }
if ($UpdateBaseUrl -and (([uri]$UpdateBaseUrl).Scheme -ne 'https' -or ([uri]$UpdateBaseUrl).UserInfo -or ([uri]$UpdateBaseUrl).Query -or ([uri]$UpdateBaseUrl).Fragment)) { throw 'UpdateBaseUrl must be an HTTPS directory URL.' }
$stage=New-Item -ItemType Directory -Path (Join-Path $qa ([guid]::NewGuid().ToString('N')))
$files=@('Moniqi.Practice.dll','Moniqi.Practice.json','Moniqi.Practice.deps.json','AnoMech.Relay.dll','NAudio.Core.dll','NAudio.WinMM.dll','NVorbis.dll','LICENSE.AnoMech.md','NOTICE.txt')
foreach($name in $files){Copy-Item -LiteralPath (Join-Path $PluginDirectory $name) -Destination $stage.FullName}
$manifest=Get-Content -Raw -Encoding utf8 (Join-Path $stage.FullName 'Moniqi.Practice.json')|ConvertFrom-Json
if($manifest.InternalName -ne 'Moniqi.Practice' -or $manifest.DalamudApiLevel -ne 15){throw 'Unexpected plugin identity.'}
if ([Reflection.AssemblyName]::GetAssemblyName((Join-Path $PluginDirectory 'Moniqi.Practice.dll')).Version.ToString() -ne $manifest.AssemblyVersion) { throw 'Practice assembly version differs from the manifest.' }
if (!$clientBuild.GameVersion -or $manifest.ApplicableVersion -notin 'any',$clientBuild.GameVersion) { throw 'The plugin manifest and the desktop installer target different game builds.' }
$identity = Get-Content -Raw -Encoding utf8 (Join-Path $PSScriptRoot 'AnoMechReuse/integration/Moniqi.Practice.json') | ConvertFrom-Json
foreach ($field in @('Name','Author','RepoUrl','Description','Punchline','Tags')) {
    $manifest | Add-Member -Force -NotePropertyName $field -NotePropertyValue $identity.$field
}
foreach ($field in @('IconUrl','WorkingPluginId','InstalledFromUrl','Disabled','Testing','ScheduledForDeletion')) {
    $manifest.PSObject.Properties.Remove($field)
}
if ($GitHubRepository) {
    if ($GitHubRepository -notmatch '\A[A-Za-z0-9-]+/[A-Za-z0-9_.-]+\z' -or $GitHubRepository.Split('/')[1] -in '.','..') { throw 'Use a GitHub owner/repository name.' }
    $manifest.RepoUrl = "https://github.com/$GitHubRepository"
    $repoIndex = "https://raw.githubusercontent.com/$GitHubRepository/updates/dalamud-repo.json"
    if (!$UpdateBaseUrl) { $UpdateBaseUrl = "https://raw.githubusercontent.com/$GitHubRepository/updates" }
    if (!$PluginUrl) { $PluginUrl = "https://github.com/$GitHubRepository/releases/download/v$($manifest.AssemblyVersion)/Moniqi.Practice.zip" }
}
$manifest | ConvertTo-Json -Depth 8 | Set-Content -Encoding utf8 (Join-Path $stage.FullName 'Moniqi.Practice.json')
$payload=Join-Path $release 'Moniqi.Practice.zip'
Write-Package -Files @(Get-ChildItem $stage.FullName -File | ForEach-Object FullName) -Destination $payload
$hashes=[ordered]@{};foreach($name in $files){$hashes[$name]=(Get-FileHash (Join-Path $stage.FullName $name)).Hash}
$descriptor=Join-Path $stage.FullName 'release.json'
$pluginHash=(Get-FileHash $payload).Hash
$moduleId = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $stage.FullName 'Moniqi.Practice.dll'))).ManifestModule.ModuleVersionId.ToString('D')
[ordered]@{pluginBuildId=$moduleId;pluginGameVersion=$manifest.ApplicableVersion;keepaliveReferenceHash=$reference.ExecutableSha256;revision=[datetime]::UtcNow.Ticks;version=$manifest.AssemblyVersion;gameVersion=$clientBuild.GameVersion;gameHash=$clientBuild.ExecutableSha256;frameworkGameVersion=$frameworkGameVersion;frameworkVersion=$meta.AssemblyVersion;frameworkMetadata=$metaText;frameworkArchive=$archiveHash;frameworkHashList=(Get-FileHash (Join-Path $FrameworkDirectory 'hashes.json')).Hash;frameworkDll=$clientBuild.DalamudSha256;structsDll=$clientBuild.FfcsSha256;files=$hashes;pluginHash=$pluginHash;pluginUrl=$PluginUrl;pluginRepository=$repoIndex;updateBaseUrl=$UpdateBaseUrl} | ConvertTo-Json -Depth 5 | Set-Content -Encoding utf8 $descriptor
$desktop=Join-Path $stage.FullName 'desktop'
& dotnet build (Join-Path $PSScriptRoot 'PracticeConsole/PracticeConsole.csproj') -c Release --nologo "-p:ReleaseDescriptor=$descriptor" -o $desktop
if($LASTEXITCODE){throw 'Console build failed.'}
$firstUseName = [string]::new([char[]]@(0x9996,0x6B21,0x4F7F,0x7528)) + '.txt'
$desktopFiles=@(Get-ChildItem $desktop -File | Where-Object { $_.Extension -in '.dll','.exe','.config' })
foreach($file in $desktopFiles){Copy-Item -LiteralPath $file.FullName -Destination $release -Force}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot ('PracticeConsole/' + $firstUseName)) -Destination $release -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'PracticeConsole/THIRD-PARTY-NOTICES.txt') -Destination $release -Force
$distribution=@($desktopFiles | ForEach-Object {Join-Path $release $_.Name})+@($payload,(Join-Path $release $firstUseName),(Join-Path $release 'THIRD-PARTY-NOTICES.txt'))
$zip=Join-Path $BuildRoot 'Moniqi-Practice-Windows.zip'
Write-Package -Files $distribution -Destination $zip
Get-FileHash -LiteralPath $distribution | Select-Object Path,Hash | ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $qa 'release-files.json')
Get-Item $zip | Select-Object FullName,Length

$consoleHash=(Get-FileHash -LiteralPath (Join-Path $release 'MoniqiConsole.exe')).Hash
$consoleZipHash=(Get-FileHash -LiteralPath $zip).Hash
$consoleZipUrl=if ($GitHubRepository) { "https://github.com/$GitHubRepository/releases/download/v$($manifest.AssemblyVersion)/Moniqi-Practice-Windows.zip" } else { '' }

# Transport the content first. The per-game manifest is the final publication step.
$feed=Join-Path $BuildRoot 'practice-updates'
$package=New-Item -ItemType Directory -Path (Join-Path $feed ("packages/"+$pluginHash.ToLowerInvariant())) -Force
Copy-Item -LiteralPath $payload -Destination (Join-Path $package.FullName 'Moniqi.Practice.zip') -Force
$consolePackage=New-Item -ItemType Directory -Path (Join-Path $feed ("packages/"+$consoleZipHash.ToLowerInvariant())) -Force
Copy-Item -LiteralPath $zip -Destination (Join-Path $consolePackage.FullName 'Moniqi-Practice-Windows.zip') -Force
if ($repoIndex) {
    $repositoryEntry = $manifest.PSObject.Copy()
    foreach ($property in @('DownloadLinkInstall','DownloadLinkUpdate')) { $repositoryEntry | Add-Member -Force -NotePropertyName $property -NotePropertyValue $PluginUrl }
    ConvertTo-Json -InputObject @($repositoryEntry) -Depth 8 | Set-Content -LiteralPath (Join-Path $feed 'dalamud-repo.json') -Encoding utf8
}
$entry=Join-Path $feed ($clientBuild.GameVersion+'.json')
$tempEntry=$entry+'.'+[guid]::NewGuid().ToString('N')+'.tmp'
# 0.8.2.0 reads the root descriptor and expects the exact game date in its ZIP.
# The Windows bundle and the Dalamud index use the original cross-date package.
if ($repoIndex -and $manifest.ApplicableVersion -eq 'any') {
    $legacyDir = New-Item -ItemType Directory -Path (Join-Path $stage.FullName 'legacy-console')
    $legacyManifest = $manifest.PSObject.Copy()
    $legacyManifest.ApplicableVersion = $clientBuild.GameVersion
    $legacyManifestPath = Join-Path $legacyDir.FullName 'Moniqi.Practice.json'
    $legacyManifest | ConvertTo-Json -Depth 8 | Set-Content -Encoding utf8 -LiteralPath $legacyManifestPath
    $legacyZip = Join-Path $BuildRoot 'Moniqi.Practice-legacy-console.zip'
    $legacyFiles = foreach ($name in $files) {
        if ($name -eq 'Moniqi.Practice.json') { $legacyManifestPath } else { Join-Path $stage.FullName $name }
    }
    Write-Package -Files $legacyFiles -Destination $legacyZip
    $modern = Get-Content -Raw -Encoding utf8 -LiteralPath $descriptor | ConvertFrom-Json
    $modern | Add-Member -Force -NotePropertyName consoleHash -NotePropertyValue $consoleHash
    $modern | Add-Member -Force -NotePropertyName consoleZipHash -NotePropertyValue $consoleZipHash
    if ($consoleZipUrl) { $modern | Add-Member -Force -NotePropertyName consoleZipUrl -NotePropertyValue $consoleZipUrl }
    $legacy = Get-Content -Raw -Encoding utf8 -LiteralPath $descriptor | ConvertFrom-Json
    $legacy.pluginHash = (Get-FileHash -LiteralPath $legacyZip).Hash
    $legacy.pluginGameVersion = $clientBuild.GameVersion
    $legacy.pluginUrl = "https://github.com/$GitHubRepository/releases/download/v$($manifest.AssemblyVersion)/Moniqi.Practice-legacy-console.zip"
    $legacy.files.'Moniqi.Practice.json' = (Get-FileHash -LiteralPath $legacyManifestPath).Hash
    $legacy.revision = $modern.revision - 1
    $legacy | Add-Member -NotePropertyName currentConsoleRelease -NotePropertyValue $modern
    $legacy | ConvertTo-Json -Depth 8 | Set-Content -Encoding utf8 -LiteralPath $tempEntry
    $legacyPackage = New-Item -ItemType Directory -Path (Join-Path $feed ('packages/' + $legacy.pluginHash.ToLowerInvariant())) -Force
    Copy-Item -LiteralPath $legacyZip -Destination (Join-Path $legacyPackage.FullName 'Moniqi.Practice.zip') -Force
} else {
    $standalone = Get-Content -Raw -Encoding utf8 -LiteralPath $descriptor | ConvertFrom-Json
    $standalone | Add-Member -Force -NotePropertyName consoleHash -NotePropertyValue $consoleHash
    $standalone | Add-Member -Force -NotePropertyName consoleZipHash -NotePropertyValue $consoleZipHash
    if ($consoleZipUrl) { $standalone | Add-Member -Force -NotePropertyName consoleZipUrl -NotePropertyValue $consoleZipUrl }
    $standalone | ConvertTo-Json -Depth 8 | Set-Content -Encoding utf8 -LiteralPath $tempEntry
}
if ([IO.File]::Exists($entry)) { [IO.File]::Replace($tempEntry,$entry,$tempEntry+'.previous'); [IO.File]::Delete($tempEntry+'.previous') } else { [IO.File]::Move($tempEntry,$entry) }
