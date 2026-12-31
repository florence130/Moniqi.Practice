param([string]$PluginDirectory, [string]$PluginUrl='', [string]$BuildRoot, [string]$UpdateBaseUrl='', [string]$FrameworkDirectory, [string]$GitHubRepository='florence130/Moniqi.Practice', [switch]$DiagnosticBuild, [string]$ExistingPluginArchive,
    [string]$SoilPluginDirectory, [string]$SoilFrameworkDirectory, [string]$SoilPluginUrl='', [string]$ExistingSoilPluginArchive, [switch]$DevelopmentBuild,
    [string]$ActDirectory=$env:MONIQI_ACT_DIRECTORY, [string]$CafeActDirectory=$env:MONIQI_CAFE_ACT_DIRECTORY)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'Use-ProjectCache.ps1')
Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
function Write-Package([string[]]$Files, [string]$Destination) {
    $temp = $Destination + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
    try {
        $archive = [IO.Compression.ZipFile]::Open($temp, [IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($file in $Files) {
                # Files pulled from a clean build must keep their content address across repacks.
                $entry = $archive.CreateEntry([IO.Path]::GetFileName($file), [IO.Compression.CompressionLevel]::Optimal)
                $entry.LastWriteTime = [DateTimeOffset]::new(2000, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
                $source = [IO.File]::OpenRead($file)
                try {
                    $output = $entry.Open()
                    try { $source.CopyTo($output) } finally { $output.Dispose() }
                } finally { $source.Dispose() }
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
# The launcher serializes DownloadUrl while the publication uses downloadUrl.
# Keep the descriptor readable by older, case-sensitive desktops and omit
# unrelated fields when building from a local development profile.
if ($DevelopmentBuild -or $meta.PSObject.Properties.Name -ccontains 'DownloadUrl') {
    $metaText = [ordered]@{
        AssemblyVersion = $meta.AssemblyVersion
        SupportedGameVer = $meta.SupportedGameVer
        RuntimeVersion = $meta.RuntimeVersion
        downloadUrl = $meta.downloadUrl
    } | ConvertTo-Json -Compress
}
# A development package can target a reviewed Blue build that carries the same
# assembly version. Select the complete pinned set by its archive, never by version alone.
$blueContract = $clientBuild
if ($DevelopmentBuild) {
    $reviewed = @($clientBuild.PreviousBlue | Where-Object { $_.ArchiveSha256 -eq $archiveHash })
    if ($reviewed.Count -gt 1) { throw 'Ambiguous Blue archive in the client contract.' }
    if ($reviewed.Count -eq 1) { $blueContract = $reviewed[0] }
}
if ($meta.AssemblyVersion -ne $blueContract.DalamudVersion) { throw 'Blue metadata differs from the CN client contract.' }
$blueFiles = @{
    'Dalamud.dll' = $blueContract.DalamudSha256
    'FFXIVClientStructs.dll' = $blueContract.FfcsSha256
    'hashes.json' = $blueContract.HashListSha256
}
foreach ($dll in $blueFiles.GetEnumerator()) {
    if ((Get-FileHash -LiteralPath (Join-Path $FrameworkDirectory $dll.Key)).Hash -ne $dll.Value) { throw "$($dll.Key) differs from the CN client contract." }
}
if (!$clientBuild.Soil.Release -or !(Test-Path -LiteralPath $SoilFrameworkDirectory -PathType Container)) {
    throw "Provide -SoilFrameworkDirectory for the verified Soil $($clientBuild.Soil.Release) release."
}
foreach ($file in @{'Dalamud.dll'=$clientBuild.Soil.DalamudSha256; 'FFXIVClientStructs.dll'=$clientBuild.Soil.FfcsSha256; 'hashes.json'=$clientBuild.Soil.HashListSha256}.GetEnumerator()) {
    if ((Get-FileHash -LiteralPath (Join-Path $SoilFrameworkDirectory $file.Key)).Hash -ne $file.Value) { throw "$($file.Key) differs from the Soil contract." }
}

New-Item -ItemType Directory -Force $qa,$release | Out-Null
if (!$PluginDirectory) {
    & (Join-Path $PSScriptRoot 'AnoMechReuse/integration/Build-SinglePathCandidate.ps1') -ValidationRoot (Join-Path $qa 'native') -DalamudPath $FrameworkDirectory
    $PluginDirectory=Join-Path $qa 'native/single-path-candidate'
}
if (!$SoilPluginDirectory) {
    & (Join-Path $PSScriptRoot 'AnoMechReuse/integration/Build-SinglePathCandidate.ps1') -ValidationRoot (Join-Path $qa 'native-soil') -DalamudPath $SoilFrameworkDirectory
    $SoilPluginDirectory=Join-Path $qa 'native-soil/single-path-candidate'
}
# Reject any new native dependency until both contracts have been reviewed.
$layoutProject = Join-Path $PSScriptRoot 'LoaderChecks/NativeLayoutCheck'
$layoutCheck = Join-Path $layoutProject 'bin/Release/net10.0/NativeLayoutCheck.dll'
$nativeSurface = Join-Path $PSScriptRoot 'PracticeConsole/Updates/native-references.tsv'
& dotnet build $layoutProject -c Release -v:q -p:NuGetAudit=false
if ($LASTEXITCODE) { throw 'Unable to build the native layout verifier.' }
& dotnet $layoutCheck (Join-Path $PluginDirectory 'tataruhelper.dll') $FrameworkDirectory $nativeSurface $clientBuild.BlueNativeLayout
if ($LASTEXITCODE) { throw 'Blue native layout validation failed.' }
& dotnet $layoutCheck (Join-Path $SoilPluginDirectory 'tataruhelper.dll') $SoilFrameworkDirectory $nativeSurface $clientBuild.SoilNativeLayout
if ($LASTEXITCODE) { throw 'Soil native layout validation failed.' }
foreach ($url in $PluginUrl,$SoilPluginUrl) {
    if ($url -and (([uri]$url).Scheme -ne 'https' -or ([uri]$url).UserInfo -or ([uri]$url).Fragment)) { throw 'Use an HTTPS plugin URL.' }
}
if ($UpdateBaseUrl -and (([uri]$UpdateBaseUrl).Scheme -ne 'https' -or ([uri]$UpdateBaseUrl).UserInfo -or ([uri]$UpdateBaseUrl).Query -or ([uri]$UpdateBaseUrl).Fragment)) { throw 'UpdateBaseUrl must be an HTTPS directory URL.' }
$stage=New-Item -ItemType Directory -Path (Join-Path $qa ([guid]::NewGuid().ToString('N')))
$layout = Get-Content -Raw -Encoding utf8 (Join-Path $root 'Native/Shared/Distribution/PluginPackage.json') | ConvertFrom-Json
$files = @($layout.entry, $layout.manifest) + $layout.build + @($layout.license, $layout.notice)
$manifest=Get-Content -Raw -Encoding utf8 (Join-Path $PluginDirectory 'tataruhelper.json')|ConvertFrom-Json
if($manifest.InternalName -cne 'tataruhelper' -or $manifest.Name -cne '塔塔露帮手' -or
    [Reflection.AssemblyName]::GetAssemblyName((Join-Path $PluginDirectory 'tataruhelper.dll')).Name -cne 'tataruhelper' -or $manifest.DalamudApiLevel -ne 15){throw 'Unexpected plugin identity.'}
if ([Reflection.AssemblyName]::GetAssemblyName((Join-Path $PluginDirectory 'tataruhelper.dll')).Version.ToString() -ne $manifest.AssemblyVersion) { throw 'Practice assembly version differs from the manifest.' }
$project = [xml][IO.File]::ReadAllText((Join-Path $PSScriptRoot 'PracticeConsole/PracticeConsole.csproj'))
$previous = [string]$project.Project.PropertyGroup.PreviousConsoleVersion
if ($previous -notmatch '^\d+\.\d+\.\d+\.\d+$' -or ([version]$previous).ToString() -cne $previous -or [version]$previous -ge [version]$manifest.AssemblyVersion) {
    throw 'Set PreviousConsoleVersion to the immediately preceding published desktop version.'
}
$baseline = [string]$project.Project.PropertyGroup.ConsolePatchBaseline
$targetVersion = [version]$manifest.AssemblyVersion
if ($baseline -and ($baseline -notmatch '^\d+\.\d+\.\d+\.\d+$' -or ([version]$baseline).ToString() -cne $baseline -or
    [version]$baseline -lt [version]'1.0.3.2' -or [version]$baseline -gt $targetVersion)) {
    throw 'ConsolePatchBaseline must name a supported four-part desktop version no newer than the target.'
}
if (!$clientBuild.GameVersion -or $manifest.ApplicableVersion -notin 'any',$clientBuild.GameVersion) { throw 'The plugin manifest and the desktop installer target different game builds.' }
$identity = Get-Content -Raw -Encoding utf8 (Join-Path $PSScriptRoot 'AnoMechReuse/integration/tataruhelper.json') | ConvertFrom-Json
foreach ($field in @('Name','Author','RepoUrl','Description','Punchline','Tags')) {
    $manifest | Add-Member -Force -NotePropertyName $field -NotePropertyValue $identity.$field
}
foreach ($field in @('IconUrl','WorkingPluginId','InstalledFromUrl','Disabled','Testing','ScheduledForDeletion')) {
    $manifest.PSObject.Properties.Remove($field)
}
# The 1.0.3.1 patch replaces the assets on the existing 1.0.3 release.
$releaseTag = if ($manifest.AssemblyVersion -ceq '1.0.3.1') { 'v1.0.3.0' } else { "v$($manifest.AssemblyVersion)" }
$repoIndex = $null
$soilRepoIndex = 'https://raw.githubusercontent.com/florence130/Moniqi.Practice/updates/dalamud-repo-soil.json'
if ($GitHubRepository) {
    if ($GitHubRepository -notmatch '\A[A-Za-z0-9-]+/[A-Za-z0-9_.-]+\z' -or $GitHubRepository.Split('/')[1] -in '.','..') { throw 'Use a GitHub owner/repository name.' }
    $manifest.RepoUrl = "https://github.com/$GitHubRepository"
    $repoIndex = "https://raw.githubusercontent.com/$GitHubRepository/updates/dalamud-repo.json"
    $soilRepoIndex = "https://raw.githubusercontent.com/$GitHubRepository/updates/dalamud-repo-soil.json"
    if (!$UpdateBaseUrl) { $UpdateBaseUrl = "https://raw.githubusercontent.com/$GitHubRepository/updates" }
    if (!$PluginUrl) { $PluginUrl = "https://github.com/$GitHubRepository/releases/download/$releaseTag/tataruhelper.zip" }
    if (!$SoilPluginUrl) { $SoilPluginUrl = "https://github.com/$GitHubRepository/releases/download/$releaseTag/tataruhelper-soil.zip" }
}
if ($PluginUrl -and $PluginUrl -eq $SoilPluginUrl) { throw 'Blue and Soil require distinct plugin URLs.' }
$roomBuilds = [ordered]@{
    version = $manifest.AssemblyVersion
    blue = (Get-FileHash -LiteralPath (Join-Path $PluginDirectory 'tataruhelper.dll')).Hash
    soil = (Get-FileHash -LiteralPath (Join-Path $SoilPluginDirectory 'tataruhelper.dll')).Hash
}
$manifest | Add-Member -Force -NotePropertyName roomBuilds -NotePropertyValue $roomBuilds
$channelManifests = @{}
function Write-PracticePlugin($channel, $source, $framework, $payload, $existing, $url, $repository) {
    $folder = (New-Item -ItemType Directory -Path (Join-Path $stage.FullName $channel)).FullName
    foreach ($name in $files) { Copy-Item -LiteralPath (Join-Path $source $name) -Destination $folder }
    $raw = Get-Content -Raw -Encoding utf8 -LiteralPath (Join-Path $folder 'tataruhelper.json') | ConvertFrom-Json
    foreach ($field in 'InternalName','Name','AssemblyVersion','ApplicableVersion','DalamudApiLevel') {
        if ($raw.$field -cne $manifest.$field) { throw "Unexpected $channel plugin manifest field $field." }
    }
    # The repository and the ZIP must advertise the same minimum for this loader.
    $channelManifest = $manifest.PSObject.Copy()
    $minimum = $clientBuild.MinimumDalamudVersion
    $compiled = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $framework 'Dalamud.dll')).Version
    if (!$minimum -or ([version]$minimum).Revision -lt 0 -or ([version]$minimum).Major -ne $manifest.DalamudApiLevel -or
        $compiled.Major -ne $manifest.DalamudApiLevel -or $compiled -lt [version]$minimum) {
        throw "Invalid $channel Dalamud compatibility range."
    }
    $channelManifest | Add-Member -Force -NotePropertyName MinimumDalamudVersion -NotePropertyValue $minimum
    if ($repository) { $channelManifests[$repository] = $channelManifest }
    $channelManifest | ConvertTo-Json -Depth 8 | Set-Content -Encoding utf8 -LiteralPath (Join-Path $folder 'tataruhelper.json')
    $pluginAssembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $folder 'tataruhelper.dll')))
    if ($DevelopmentBuild) {
        $symbols = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes((Join-Path $folder 'tataruhelper.dll')))
        foreach ($symbol in 'TopControlDuty','TopP5SigmaMlmAi','CombatAiBonus','ActionLabScenario','CardRoomController') {
            if (!$symbols.Contains($symbol)) { throw "The $channel development plugin lacks $symbol." }
        }
    }
    if ($pluginAssembly.GetName().Name -cne 'tataruhelper' -or $pluginAssembly.GetName().Version.ToString() -ne $manifest.AssemblyVersion) {
        throw "Unexpected $channel assembly identity."
    }
    $references = $pluginAssembly.GetReferencedAssemblies()
    foreach ($name in 'Dalamud','FFXIVClientStructs','Lumina','Lumina.Excel') {
        $actual = $references | Where-Object Name -ceq $name
        $expected = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $framework "$name.dll"))
        if (!$actual -or $actual.Version -ne $expected.Version) { throw "Wrong $channel plugin reference for $name. Expected $($expected.Version)." }
    }
    $resource = $pluginAssembly.GetManifestResourceStream('Moniqi.CnClientBuild.json')
    if (!$resource) { throw 'The plugin is missing its embedded client contract.' }
    try { $embeddedContract = (Get-FileHash -InputStream $resource).Hash } finally { $resource.Dispose() }
    if ($embeddedContract -ne (Get-FileHash -LiteralPath (Join-Path $root 'Native/Runtime/AnoMech/Cn/cn-client-build.json')).Hash) {
        throw "$channel and console must embed the same compatibility sets."
    }
    $hashes = [ordered]@{}
    foreach ($name in $files) { $hashes[$name] = (Get-FileHash -LiteralPath (Join-Path $folder $name)).Hash }
    if ($hashes['tataruhelper.dll'] -cne $roomBuilds[$channel]) { throw "The $channel room build changed while packaging." }
    if ($existing) {
        # Preserve the digest during a desktop-only refresh, after checking every entry.
        $archive = [IO.Compression.ZipFile]::OpenRead($existing)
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
        if ([IO.Path]::GetFullPath($existing) -ne [IO.Path]::GetFullPath($payload)) { Copy-Item -LiteralPath $existing -Destination $payload -Force }
    } else {
        Write-Package -Files @($files | ForEach-Object { Join-Path $folder $_ }) -Destination $payload
    }
    return [ordered]@{pluginBuildId=$pluginAssembly.ManifestModule.ModuleVersionId.ToString('D');pluginHash=(Get-FileHash -LiteralPath $payload).Hash;pluginUrl=$url;pluginRepository=$repository;files=$hashes}
}
$payload = Join-Path $release 'tataruhelper.zip'
$soilPayload = Join-Path $release 'tataruhelper-soil.zip'
$blue = Write-PracticePlugin 'blue' $PluginDirectory $FrameworkDirectory $payload $ExistingPluginArchive $PluginUrl $repoIndex
$soil = Write-PracticePlugin 'soil' $SoilPluginDirectory $SoilFrameworkDirectory $soilPayload $ExistingSoilPluginArchive $SoilPluginUrl $soilRepoIndex
if ($blue.pluginBuildId -eq $soil.pluginBuildId -or $blue.files.'tataruhelper.dll' -eq $soil.files.'tataruhelper.dll') { throw 'Blue and Soil require separate plugin builds.' }
$descriptor=Join-Path $stage.FullName 'release.json'
$details = [ordered]@{pluginGameVersion=$manifest.ApplicableVersion;keepaliveReferenceHash=$reference.ExecutableSha256;revision=[datetime]::UtcNow.Ticks;version=$manifest.AssemblyVersion;gameVersion=$clientBuild.GameVersion;gameHash=$clientBuild.ExecutableSha256;frameworkGameVersion=$frameworkGameVersion;frameworkVersion=$meta.AssemblyVersion;frameworkMetadata=$metaText;frameworkArchive=$archiveHash;frameworkHashList=$blueContract.HashListSha256;frameworkDll=$blueContract.DalamudSha256;structsDll=$blueContract.FfcsSha256;updateBaseUrl=$UpdateBaseUrl;soilRelease=$clientBuild.Soil.Release;soilPlugin=$soil}
foreach ($key in $blue.Keys) { $details[$key] = $blue[$key] }
$details.roomBuilds = $roomBuilds
$details.previousConsoleVersion = $previous
# The shipped 1.0.3.2 reader understands only an exact previousConsoleVersion.
# Keep that entry point stable and let newer readers accept the intervening patches.
if ($baseline -and [version]$baseline -lt $targetVersion -and ([version]$baseline).ToString(3) -ceq $targetVersion.ToString(3)) {
    if ([version]$previous -lt [version]$baseline) { throw 'The patch baseline cannot follow the preceding desktop.' }
    $details.previousConsoleVersion = $baseline
    $details.latestSourceConsoleVersion = $previous
}
# The bundled descriptor and the modern feed share the exact notes for this version.
$notesFile = Join-Path $PSScriptRoot "PracticeConsole/ReleaseNotes/$($manifest.AssemblyVersion).txt"
if (Test-Path -LiteralPath $notesFile) {
    $notes = [IO.File]::ReadAllText($notesFile).Replace("`r", "").Trim()
    if (!$notes -or $notes.Length -gt 240 -or $notes.Split("`n").Length -gt 5) { throw 'Use one to five lines and at most 240 characters for the console release notes.' }
    $details.updateNotes = $notes
}
$details | ConvertTo-Json -Depth 5 | Set-Content -Encoding utf8 $descriptor
$desktop=Join-Path $stage.FullName 'desktop'
$actArgs=@()
if ($ActDirectory) {
    # Compile against the host's public reference. Only our own reader is embedded in the EXE.
    $actOut=Join-Path $stage.FullName 'act'
    $actRoot=(Resolve-Path -LiteralPath $ActDirectory).Path
    & dotnet build (Join-Path $PSScriptRoot 'PracticeAct/PracticeAct.csproj') -c Release --nologo "-p:ActDirectory=$actRoot" -o $actOut
    if ($LASTEXITCODE) { throw 'Practice ACT reader build failed.' }
    $reader=Join-Path $actOut 'Moniqi.Practice.ACT.dll'
    $readerName=[Reflection.AssemblyName]::GetAssemblyName($reader)
    if ($readerName.Name -cne 'Moniqi.Practice.ACT' -or $readerName.Version.ToString() -ne $manifest.AssemblyVersion) { throw 'The ACT reader identity or version differs from the console.' }
    $actArgs+=@("-p:PracticeActPlugin=$reader")
} else { Write-Warning 'ACT reader omitted. Set -ActDirectory to build DieMoe one-click integration.' }
if ($CafeActDirectory) {
    $cafeOut=Join-Path $stage.FullName 'cafe-act'
    $cafeApi=(Resolve-Path -LiteralPath (Join-Path $CafeActDirectory 'Advanced Combat Tracker.dll')).Path
    & dotnet build (Join-Path $PSScriptRoot 'PracticeAct/PracticeAct.csproj') -c Release --nologo "-p:ActApi=$cafeApi" -o $cafeOut
    if ($LASTEXITCODE) { throw 'Cafe ACT reader build failed.' }
    $cafeReader=Join-Path $cafeOut 'Moniqi.Practice.ACT.dll'
    $cafeName=[Reflection.AssemblyName]::GetAssemblyName($cafeReader)
    if ($cafeName.Name -cne 'Moniqi.Practice.ACT' -or $cafeName.Version.ToString() -ne $manifest.AssemblyVersion) { throw 'The Cafe reader differs from the console.' }
    $actArgs+=@("-p:CafeActPlugin=$cafeReader")
}
& dotnet build (Join-Path $PSScriptRoot 'PracticeConsole/PracticeConsole.csproj') -c Release --nologo "-p:ReleaseDescriptor=$descriptor" "-p:DevelopmentBuild=$($DevelopmentBuild.IsPresent)" @actArgs -o $desktop
if($LASTEXITCODE){throw 'Console build failed.'}
if ([Reflection.AssemblyName]::GetAssemblyName((Join-Path $desktop 'MoniqiConsole.exe')).Version.ToString() -ne $manifest.AssemblyVersion) { throw 'Console and plugin versions differ.' }
if ($DevelopmentBuild) {
    # Run the .NET Framework reader used by both login buttons before emitting a ZIP.
    $previousDesktop = $env:MONIQI_PACKAGED_DESKTOP
    try {
        $env:MONIQI_PACKAGED_DESKTOP = Join-Path $desktop 'MoniqiConsole.exe'
        & powershell.exe -NoProfile -Command '$ErrorActionPreference="Stop"; $a=[Reflection.Assembly]::LoadFrom($env:MONIQI_PACKAGED_DESKTOP); $r=$a.GetType("Moniqi.Desktop.ReleaseInfo",$true).GetMethod("Read",[Reflection.BindingFlags]"Static,NonPublic").Invoke($null,$null); if (!$r.roomBuilds -or !$r.soilPlugin -or $r.version -ne $a.GetName().Version.ToString()) { throw "Invalid dual-channel desktop." }'
        if ($LASTEXITCODE) { throw 'The desktop rejected the embedded development descriptor.' }
    } finally { $env:MONIQI_PACKAGED_DESKTOP = $previousDesktop }
}
$firstUseName = [string]::new([char[]]@(0x9996,0x6B21,0x4F7F,0x7528)) + '.txt'
$desktopFiles=@(Get-ChildItem $desktop -File | Where-Object { $_.Extension -in '.dll','.exe','.config' })
foreach($file in $desktopFiles){Copy-Item -LiteralPath $file.FullName -Destination $release -Force}
$guide = [IO.File]::ReadAllText((Join-Path $PSScriptRoot ('PracticeConsole/' + $firstUseName)))
$displayVersion = $targetVersion.ToString($(if ($targetVersion.Revision -eq 0) { 3 } else { 4 }))
$guide = [regex]::Replace($guide, '\A(\S+\s+)\d+(?:\.\d+){2,3}(?=\s+\|)', '${1}' + $displayVersion)
if ($DevelopmentBuild) {
    $guide += "`r`n`r`n" +
        [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'PracticeConsole/GameHall/开发版说明.txt'))
}
[IO.File]::WriteAllText((Join-Path $release $firstUseName), $guide, [Text.UTF8Encoding]::new($false))
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'PracticeConsole/THIRD-PARTY-NOTICES.txt') -Destination $release -Force
$distribution=@($desktopFiles | ForEach-Object {Join-Path $release $_.Name})+@($payload,$soilPayload,(Join-Path $release $firstUseName),(Join-Path $release 'THIRD-PARTY-NOTICES.txt'))
$zip=Join-Path $BuildRoot 'Moniqi-Practice-Windows.zip'
Write-Package -Files $distribution -Destination $zip
Get-FileHash -LiteralPath $distribution | Select-Object Path,Hash | ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $qa 'release-files.json')
Get-Item $zip | Select-Object FullName,Length

$consoleHash=(Get-FileHash -LiteralPath (Join-Path $release 'MoniqiConsole.exe')).Hash
$consoleZipHash=(Get-FileHash -LiteralPath $zip).Hash
$consoleZipUrl=if ($GitHubRepository) { "https://github.com/$GitHubRepository/releases/download/$releaseTag/Moniqi-Practice-Windows.zip" } else { '' }

# Transport the content first. The per-game manifest is the final publication step.
$feed=Join-Path $BuildRoot 'practice-updates'
# Only the published descriptor indexes the desktop. Its EXE already embeds release.json.
$consoleFiles = [ordered]@{}
foreach ($file in $distribution) {
    $name = [IO.Path]::GetFileName($file)
    $hash = (Get-FileHash -LiteralPath $file).Hash
    $consoleFiles.Add($name, $hash)
    $package = New-Item -ItemType Directory -Path (Join-Path $feed ("packages/" + $hash.ToLowerInvariant())) -Force
    $asset = if ($name -in 'tataruhelper.zip','tataruhelper-soil.zip') { $name } else { 'Moniqi-Desktop-File.bin' }
    Copy-Item -LiteralPath $file -Destination (Join-Path $package.FullName $asset) -Force
}
$consolePackage=New-Item -ItemType Directory -Path (Join-Path $feed ("packages/"+$consoleZipHash.ToLowerInvariant())) -Force
Copy-Item -LiteralPath $zip -Destination (Join-Path $consolePackage.FullName 'Moniqi-Practice-Windows.zip') -Force
foreach ($plugin in $blue,$soil) {
    if (!$repoIndex) { continue }
    $repositoryEntry = $channelManifests[$plugin.pluginRepository].PSObject.Copy()
    foreach ($property in @('DownloadLinkInstall','DownloadLinkUpdate')) { $repositoryEntry | Add-Member -Force -NotePropertyName $property -NotePropertyValue $plugin.pluginUrl }
    ConvertTo-Json -InputObject @($repositoryEntry) -Depth 8 | Set-Content -LiteralPath (Join-Path $feed ([IO.Path]::GetFileName($plugin.pluginRepository))) -Encoding utf8
}
$official = $UpdateBaseUrl.TrimEnd('/') -ceq 'https://raw.githubusercontent.com/florence130/Moniqi.Practice/updates'
$manifestDir = if ($official) { (New-Item -ItemType Directory -Path (Join-Path $feed 'desktop') -Force).FullName } else { $feed }
$entry=Join-Path $manifestDir ($clientBuild.GameVersion+'.json')
$tempEntry=$entry+'.'+[guid]::NewGuid().ToString('N')+'.tmp'
$modern = Get-Content -Raw -Encoding utf8 -LiteralPath $descriptor | ConvertFrom-Json
# The 1.0.3.1 updater rejects its own AppDomain base directory before copying the new EXE.
# Keep the embedded predecessor for history and request a full download on this transition only.
if ($modern.version -ceq '1.0.3.2' -and $previous -ceq '1.0.3.1') { $modern.previousConsoleVersion = $null }
$modern | Add-Member -NotePropertyName consoleFiles -NotePropertyValue $consoleFiles
$modern | Add-Member -NotePropertyName consoleHash -NotePropertyValue $consoleHash
$modern | Add-Member -NotePropertyName consoleZipHash -NotePropertyValue $consoleZipHash
if ($consoleZipUrl) { $modern | Add-Member -NotePropertyName consoleZipUrl -NotePropertyValue $consoleZipUrl }
$modern | ConvertTo-Json -Depth 8 | Set-Content -Encoding utf8 -LiteralPath $tempEntry
if ([IO.File]::Exists($entry)) { [IO.File]::Replace($tempEntry,$entry,$tempEntry+'.previous'); [IO.File]::Delete($tempEntry+'.previous') } else { [IO.File]::Move($tempEntry,$entry) }
# The last pre-policy reader must see the correct hashes when the same assets are replaced.
if ($official -and (($previous -ceq '1.0.2.0' -and $modern.version -ceq '1.0.3.0') -or
                   ($previous -ceq '1.0.3.0' -and $modern.version -ceq '1.0.3.1'))) {
    Copy-Item -LiteralPath $entry -Destination (Join-Path $feed ($clientBuild.GameVersion+'.json')) -Force
}
