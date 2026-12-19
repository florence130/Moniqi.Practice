param([string]$PluginDirectory, [string]$PluginUrl='', [string]$BuildRoot, [string]$UpdateBaseUrl='', [string]$FrameworkDirectory, [string]$GitHubRepository='florence130/Moniqi.Practice', [switch]$DiagnosticBuild, [string]$ExistingPluginArchive)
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
$files=@('tataruhelper.dll','tataruhelper.json','tataruhelper.deps.json','AnoMech.Relay.dll','NAudio.Core.dll','NAudio.WinMM.dll','NVorbis.dll','LICENSE.AnoMech.md','NOTICE.txt')
foreach($name in $files){Copy-Item -LiteralPath (Join-Path $PluginDirectory $name) -Destination $stage.FullName}
$manifest=Get-Content -Raw -Encoding utf8 (Join-Path $stage.FullName 'tataruhelper.json')|ConvertFrom-Json
if($manifest.InternalName -cne 'tataruhelper' -or $manifest.Name -cne '塔塔露帮手' -or
    [Reflection.AssemblyName]::GetAssemblyName((Join-Path $PluginDirectory 'tataruhelper.dll')).Name -cne 'tataruhelper' -or $manifest.DalamudApiLevel -ne 15){throw 'Unexpected plugin identity.'}
if ([Reflection.AssemblyName]::GetAssemblyName((Join-Path $PluginDirectory 'tataruhelper.dll')).Version.ToString() -ne $manifest.AssemblyVersion) { throw 'Practice assembly version differs from the manifest.' }
if (!$clientBuild.GameVersion -or $manifest.ApplicableVersion -notin 'any',$clientBuild.GameVersion) { throw 'The plugin manifest and the desktop installer target different game builds.' }
$identity = Get-Content -Raw -Encoding utf8 (Join-Path $PSScriptRoot 'AnoMechReuse/integration/tataruhelper.json') | ConvertFrom-Json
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
    if (!$PluginUrl) { $PluginUrl = "https://github.com/$GitHubRepository/releases/download/v$($manifest.AssemblyVersion)/tataruhelper.zip" }
}
$manifest | ConvertTo-Json -Depth 8 | Set-Content -Encoding utf8 (Join-Path $stage.FullName 'tataruhelper.json')
$payload=Join-Path $release 'tataruhelper.zip'
$hashes=[ordered]@{};foreach($name in $files){$hashes[$name]=(Get-FileHash (Join-Path $stage.FullName $name)).Hash}
if ($ExistingPluginArchive) {
    # A desktop-only refresh must not change the plugin digest because of ZIP timestamps.
    Copy-Item -LiteralPath $ExistingPluginArchive -Destination $payload -Force
    $archive = [IO.Compression.ZipFile]::OpenRead($payload)
    try {
        if ($archive.Entries.Count -ne $files.Count) { throw 'Unexpected number of plugin files.' }
        foreach ($name in $files) {
            $entry = $archive.GetEntry($name)
            if (!$entry) { throw "Missing plugin file $name" }
            $stream = $entry.Open()
            try { if ((Get-FileHash -InputStream $stream -Algorithm SHA256).Hash -ne $hashes[$name]) { throw "Plugin file changed $name" } }
            finally { $stream.Dispose() }
        }
    } finally { $archive.Dispose() }
} else {
    Write-Package -Files @(Get-ChildItem $stage.FullName -File | ForEach-Object FullName) -Destination $payload
}
$descriptor=Join-Path $stage.FullName 'release.json'
$pluginHash=(Get-FileHash $payload).Hash
$moduleId = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $stage.FullName 'tataruhelper.dll'))).ManifestModule.ModuleVersionId.ToString('D')
$details = [ordered]@{pluginBuildId=$moduleId;pluginGameVersion=$manifest.ApplicableVersion;keepaliveReferenceHash=$reference.ExecutableSha256;revision=[datetime]::UtcNow.Ticks;version=$manifest.AssemblyVersion;gameVersion=$clientBuild.GameVersion;gameHash=$clientBuild.ExecutableSha256;frameworkGameVersion=$frameworkGameVersion;frameworkVersion=$meta.AssemblyVersion;frameworkMetadata=$metaText;frameworkArchive=$archiveHash;frameworkHashList=(Get-FileHash (Join-Path $FrameworkDirectory 'hashes.json')).Hash;frameworkDll=$clientBuild.DalamudSha256;structsDll=$clientBuild.FfcsSha256;files=$hashes;pluginHash=$pluginHash;pluginUrl=$PluginUrl;pluginRepository=$repoIndex;updateBaseUrl=$UpdateBaseUrl}
# The bundled descriptor and the modern feed share the exact notes for this version.
$notesFile = Join-Path $PSScriptRoot "PracticeConsole/ReleaseNotes/$($manifest.AssemblyVersion).txt"
if (Test-Path -LiteralPath $notesFile) {
    $notes = [IO.File]::ReadAllText($notesFile).Replace("`r", "").Trim()
    if (!$notes -or $notes.Length -gt 240 -or $notes.Split("`n").Length -gt 5) { throw 'Use one to five lines and at most 240 characters for the console release notes.' }
    $details.updateNotes = $notes
}
$details | ConvertTo-Json -Depth 5 | Set-Content -Encoding utf8 $descriptor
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
Copy-Item -LiteralPath $payload -Destination (Join-Path $package.FullName 'tataruhelper.zip') -Force
$consolePackage=New-Item -ItemType Directory -Path (Join-Path $feed ("packages/"+$consoleZipHash.ToLowerInvariant())) -Force
Copy-Item -LiteralPath $zip -Destination (Join-Path $consolePackage.FullName 'Moniqi-Practice-Windows.zip') -Force
if ($repoIndex) {
    $repositoryEntry = $manifest.PSObject.Copy()
    foreach ($property in @('DownloadLinkInstall','DownloadLinkUpdate')) { $repositoryEntry | Add-Member -Force -NotePropertyName $property -NotePropertyValue $PluginUrl }
    ConvertTo-Json -InputObject @($repositoryEntry) -Depth 8 | Set-Content -LiteralPath (Join-Path $feed 'dalamud-repo.json') -Encoding utf8
}
$entry=Join-Path $feed ($clientBuild.GameVersion+'.json')
$tempEntry=$entry+'.'+[guid]::NewGuid().ToString('N')+'.tmp'
# The 0.x updater checks its nine-file allowlist before updating its own EXE.
# Preserve its last valid payload and offer the new complete desktop bundle.
$modern = Get-Content -Raw -Encoding utf8 -LiteralPath $descriptor | ConvertFrom-Json
$modern | Add-Member -NotePropertyName consoleHash -NotePropertyValue $consoleHash
$modern | Add-Member -NotePropertyName consoleZipHash -NotePropertyValue $consoleZipHash
if ($consoleZipUrl) { $modern | Add-Member -NotePropertyName consoleZipUrl -NotePropertyValue $consoleZipUrl }
$published = $modern
if ($GitHubRepository -ceq 'florence130/Moniqi.Practice' -and $UpdateBaseUrl.TrimEnd('/') -ceq "https://raw.githubusercontent.com/$GitHubRepository/updates" -and
    $PluginUrl -ceq "https://github.com/$GitHubRepository/releases/download/v$($manifest.AssemblyVersion)/tataruhelper.zip") {
    $bridge = Get-Content -Raw -Encoding utf8 -LiteralPath (Join-Path $PSScriptRoot 'PracticeConsole/legacy-upgrade-0.8.7.json') | ConvertFrom-Json
    if ($bridge.gameVersion -eq $modern.gameVersion -and $bridge.gameHash -eq $modern.gameHash) {
        if ($bridge.currentConsoleRelease.version -ne '0.8.7.0' -or !$bridge.currentConsoleRelease.files.'Moniqi.Practice.dll' -or
            $bridge.currentConsoleRelease.gameHash -ne $modern.gameHash -or $bridge.currentConsoleRelease.revision -ge $modern.revision) { throw 'Invalid legacy installer bridge.' }
        foreach ($field in 'consoleHash','consoleZipHash','consoleZipUrl') { $bridge.currentConsoleRelease.$field = $modern.$field }
        $bridge | Add-Member -NotePropertyName tataruHelperRelease -NotePropertyValue $modern
        $published = $bridge
    }
}
$published | ConvertTo-Json -Depth 8 | Set-Content -Encoding utf8 -LiteralPath $tempEntry
if ([IO.File]::Exists($entry)) { [IO.File]::Replace($tempEntry,$entry,$tempEntry+'.previous'); [IO.File]::Delete($tempEntry+'.previous') } else { [IO.File]::Move($tempEntry,$entry) }
