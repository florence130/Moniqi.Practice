param([string]$PluginDirectory, [string]$PluginUrl='', [string]$BuildRoot, [string]$UpdateBaseUrl='', [string]$FrameworkDirectory, [string]$GitHubRepository)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
if (!$BuildRoot) { $BuildRoot=Join-Path $root 'Builds' }
$qa=Join-Path $BuildRoot 'PracticeConsoleQA'
$release=Join-Path $BuildRoot 'PracticeConsole'
New-Item -ItemType Directory -Force $qa,$release | Out-Null
if (!$PluginDirectory) {
    & (Join-Path $PSScriptRoot 'AnoMechReuse/integration/Build-SinglePathCandidate.ps1') -ValidationRoot (Join-Path $qa 'native') -DalamudPath $FrameworkDirectory
    $PluginDirectory=Join-Path $qa 'native/single-path-candidate'
}
if ($PluginUrl -and ([uri]$PluginUrl).Scheme -ne 'https') { throw 'PluginUrl must be HTTPS.' }
if (!$FrameworkDirectory) { $FrameworkDirectory=Join-Path $PSScriptRoot 'NativeHostCN/Dalamud' }
if ($UpdateBaseUrl -and (([uri]$UpdateBaseUrl).Scheme -ne 'https' -or ([uri]$UpdateBaseUrl).UserInfo -or ([uri]$UpdateBaseUrl).Query -or ([uri]$UpdateBaseUrl).Fragment)) { throw 'UpdateBaseUrl must be an HTTPS directory URL.' }
$stage=New-Item -ItemType Directory -Path (Join-Path $qa ([guid]::NewGuid().ToString('N')))
$files=@('Moniqi.Practice.dll','Moniqi.Practice.json','Moniqi.Practice.deps.json','AnoMech.Relay.dll','NAudio.Core.dll','NAudio.WinMM.dll','NVorbis.dll','LICENSE.AnoMech.md','NOTICE.txt')
foreach($name in $files){Copy-Item -LiteralPath (Join-Path $PluginDirectory $name) -Destination $stage.FullName}
$manifest=Get-Content -Raw -Encoding utf8 (Join-Path $stage.FullName 'Moniqi.Practice.json')|ConvertFrom-Json
if($manifest.InternalName -ne 'Moniqi.Practice' -or $manifest.DalamudApiLevel -ne 15){throw 'Unexpected plugin identity.'}
if ([Reflection.AssemblyName]::GetAssemblyName((Join-Path $stage.FullName 'Moniqi.Practice.dll')).Version.ToString() -ne $manifest.AssemblyVersion) { throw 'Practice assembly version differs from the manifest.' }
$clientBuild=Get-Content -Raw -LiteralPath (Join-Path $root 'Native/Runtime/AnoMech/Cn/cn-client-build.json') | ConvertFrom-Json
if (!$clientBuild.GameVersion -or $manifest.ApplicableVersion -ne $clientBuild.GameVersion) { throw 'The plugin manifest and the desktop installer target different game builds.' }
$reference = $clientBuild.KeepaliveReference
if (!$reference -or $reference.ExecutableSha256 -notmatch '^[a-fA-F0-9]{64}$' -or !$reference.GameVersion -or ([int]$reference.Opcode -lt 1 -or [int]$reference.Opcode -gt 65535)) { throw 'Invalid CN keepalive reference in client build data.' }
if ($reference.ExecutableSha256 -ne $clientBuild.ExecutableSha256) { Write-Warning "Diagnostic build: the verified keepalive profile is for $($reference.GameVersion). Practice entry is unavailable on $($clientBuild.GameVersion)." }
$manifest.Name = 'Moniqi 副本练习室'
$manifest.Author = 'Moniqi（基于 Anomek 的 AnoMech）'
if ($GitHubRepository) {
    if ($GitHubRepository -notmatch '\A[A-Za-z0-9-]+/[A-Za-z0-9_.-]+\z' -or $GitHubRepository.Split('/')[1] -in '.','..') { throw 'Use a GitHub owner/repository name.' }
    $manifest.RepoUrl = "https://github.com/$GitHubRepository"
    if (!$UpdateBaseUrl) { $UpdateBaseUrl = "https://raw.githubusercontent.com/$GitHubRepository/updates" }
    if (!$PluginUrl) { $PluginUrl = "https://github.com/$GitHubRepository/releases/download/v$($manifest.AssemblyVersion)/Moniqi.Practice.zip" }
} else { $manifest.PSObject.Properties.Remove('RepoUrl') }
$manifest.Description = '使用客户端资源练习副本机制并查看小队伤害统计。国服适配和练习控制由 Moniqi 维护。'
$manifest.Punchline = '本地副本练习与小队伤害统计'
$manifest | ConvertTo-Json -Depth 8 | Set-Content -Encoding utf8 (Join-Path $stage.FullName 'Moniqi.Practice.json')
$payload=Join-Path $release 'Moniqi.Practice.zip'
Compress-Archive -LiteralPath @(Get-ChildItem $stage.FullName -File | ForEach-Object FullName) -DestinationPath $payload -CompressionLevel Optimal -Force
$hashes=[ordered]@{};foreach($name in $files){$hashes[$name]=(Get-FileHash (Join-Path $stage.FullName $name)).Hash}
$descriptor=Join-Path $stage.FullName 'release.json'
$metaText=Get-Content -Raw -Encoding utf8 -LiteralPath (Join-Path $FrameworkDirectory 'version.json')
$meta=$metaText | ConvertFrom-Json
$frameworkGameVersion = if ($clientBuild.FrameworkGameVersion) { $clientBuild.FrameworkGameVersion } else { $clientBuild.GameVersion }
if ($meta.SupportedGameVer -ne $frameworkGameVersion -or $meta.downloadUrl -notmatch '^https://aonyx\.ffxiv\.wang/File/Get/latest\.([a-f0-9]{64})\.7z$') { throw 'Framework metadata does not match this game release.' }
$archiveHash=$Matches[1].ToUpperInvariant()
if ((Get-FileHash (Join-Path $FrameworkDirectory 'Dalamud.dll')).Hash -ne $clientBuild.DalamudSha256 -or (Get-FileHash (Join-Path $FrameworkDirectory 'FFXIVClientStructs.dll')).Hash -ne $clientBuild.FfcsSha256) { throw 'Framework DLLs differ from the client contract.' }
$pluginHash=(Get-FileHash $payload).Hash
$appearance = Get-Content -Raw -Encoding utf8 -LiteralPath (Join-Path $PSScriptRoot 'PracticeConsole/appearance-packages.json') | ConvertFrom-Json
[ordered]@{keepaliveReferenceHash=$reference.ExecutableSha256;appearance=$appearance;revision=[datetime]::UtcNow.Ticks;version=$manifest.AssemblyVersion;gameVersion=$clientBuild.GameVersion;gameHash=$clientBuild.ExecutableSha256;frameworkGameVersion=$frameworkGameVersion;frameworkVersion=$meta.AssemblyVersion;frameworkMetadata=$metaText;frameworkArchive=$archiveHash;frameworkHashList=(Get-FileHash (Join-Path $FrameworkDirectory 'hashes.json')).Hash;frameworkDll=$clientBuild.DalamudSha256;structsDll=$clientBuild.FfcsSha256;files=$hashes;pluginHash=$pluginHash;pluginUrl=$PluginUrl;updateBaseUrl=$UpdateBaseUrl} | ConvertTo-Json -Depth 5 | Set-Content -Encoding utf8 $descriptor
$desktop=Join-Path $stage.FullName 'desktop'
& dotnet build (Join-Path $PSScriptRoot 'PracticeConsole/PracticeConsole.csproj') -c Release --nologo "-p:ReleaseDescriptor=$descriptor" -o $desktop
if($LASTEXITCODE){throw 'Console build failed.'}
$desktopFiles=@(Get-ChildItem $desktop -File | Where-Object { $_.Extension -in '.dll','.exe','.config' })
foreach($file in $desktopFiles){Copy-Item -LiteralPath $file.FullName -Destination $release -Force}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'PracticeConsole/首次使用.txt') -Destination $release -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'PracticeConsole/THIRD-PARTY-NOTICES.txt') -Destination $release -Force
$distribution=@($desktopFiles | ForEach-Object {Join-Path $release $_.Name})+@($payload,(Join-Path $release '首次使用.txt'),(Join-Path $release 'THIRD-PARTY-NOTICES.txt'))
$zip=Join-Path $BuildRoot 'Moniqi-Practice-Windows.zip'
Compress-Archive -LiteralPath $distribution -DestinationPath $zip -CompressionLevel Optimal -Force
$distribution | Get-FileHash | Select-Object Path,Hash | ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $qa 'release-files.json')
Get-Item $zip | Select-Object FullName,Length

# Transport the content first. The per-game manifest is the final publication step.
$feed=Join-Path $BuildRoot 'practice-updates'
$package=New-Item -ItemType Directory -Path (Join-Path $feed ("packages/"+$pluginHash.ToLowerInvariant())) -Force
Copy-Item -LiteralPath $payload -Destination (Join-Path $package.FullName 'Moniqi.Practice.zip') -Force
$entry=Join-Path $feed ($clientBuild.GameVersion+'.json')
$tempEntry=$entry+'.'+[guid]::NewGuid().ToString('N')+'.tmp'
Copy-Item -LiteralPath $descriptor -Destination $tempEntry
if ([IO.File]::Exists($entry)) { [IO.File]::Replace($tempEntry,$entry,$tempEntry+'.previous'); [IO.File]::Delete($tempEntry+'.previous') } else { [IO.File]::Move($tempEntry,$entry) }
