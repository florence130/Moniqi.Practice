[CmdletBinding()]
param([int]$GameProcessId = 0, [switch]$Execute, [switch]$IncludeTraining, [switch]$IncludePractice)
$ErrorActionPreference = 'Stop'
if ($IncludeTraining -and $IncludePractice) { throw 'IncludeTraining and IncludePractice are mutually exclusive; no configuration was changed.' }
if (![Environment]::Is64BitProcess) { throw 'Use 64-bit PowerShell for the 64-bit client module check and injector.' }
$projectRoot = Split-Path -Parent $PSScriptRoot
$hostRoot = Join-Path $projectRoot 'Tools\NativeHostCN'
$frameworkRoot = Join-Path $hostRoot 'Dalamud'
$profileRoot = Join-Path $hostRoot 'Profile'
$configPath = Join-Path $profileRoot 'dalamudConfig.json'

# This entry point never edits the profile. Elevation is the normal Windows UAC flow.
if ($Execute) {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    if (!$principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        $arguments = @('-NoProfile', '-ExecutionPolicy', 'RemoteSigned', '-File', ('"{0}"' -f $PSCommandPath), '-Execute')
        if ($GameProcessId) { $arguments += @('-GameProcessId', [string]$GameProcessId) }
        if ($IncludeTraining) { $arguments += '-IncludeTraining' }
        if ($IncludePractice) { $arguments += '-IncludePractice' }
        $shellName = if ($PSEdition -eq 'Core') { 'pwsh.exe' } else { 'powershell.exe' }
        $child = Start-Process -FilePath (Join-Path $PSHOME $shellName) -ArgumentList $arguments -Verb RunAs -WindowStyle Hidden -Wait -PassThru
        if ($child.ExitCode -ne 0) { throw "Elevated loader stopped (exit $($child.ExitCode)). See Evidence/native-online/online-start-status.json." }
        return
    }
}

function Read-DalamudList($Value, [string]$Name) {
    if ($null -eq $Value) { return }
    if ($Value -is [Array]) { $Value; return }
    if ($null -ne $Value.PSObject.Properties['$values']) {
        $items = $Value.'$values'
        if ($null -eq $items -or $items -isnot [Array]) { throw "Invalid JSON array in $Name." }
        $items; return
    }
    throw "Unsupported JSON list representation in $Name. Existing configuration was preserved."
}
function Get-FullFilePath([string]$Path) {
    if ([string]::IsNullOrWhiteSpace($Path) -or ![IO.Path]::IsPathRooted($Path)) { throw 'Developer plugin paths must be absolute DLL paths.' }
    [IO.Path]::GetFullPath($Path)
}
function Assert-NoReparse([string]$Path) {
    $item = Get-Item -LiteralPath $Path -Force
    while ($null -ne $item) {
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "Reparse paths are not accepted: $($item.FullName)" }
        $parent = Split-Path -Parent $item.FullName
        if (!$parent -or $parent -eq $item.FullName) { break }
        $item = Get-Item -LiteralPath $parent -Force
    }
}
function Assert-Package([string]$Root, [string]$Archive, [string]$Sha256) {
    Assert-NoReparse $Root
    if ((Get-FileHash -LiteralPath $Archive -Algorithm SHA256).Hash -ne $Sha256) { throw "Package archive verification failed: $Archive" }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($Archive)
    try {
        foreach ($entry in $zip.Entries) {
            if (!$entry.Name) { continue }
            $file = [IO.Path]::GetFullPath((Join-Path $Root $entry.FullName))
            if (!$file.StartsWith($Root + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Archive path escaped package root.' }
            Assert-NoReparse $file
            $stream = $entry.Open(); $sha = [Security.Cryptography.SHA256]::Create()
            try { $expected = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') }
            finally { $stream.Dispose(); $sha.Dispose() }
            if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $expected) { throw "Extracted package file changed: $file" }
        }
    } finally { $zip.Dispose() }
}
function Assert-TrainingDeployment([string]$Root, $Approval) {
    if ($Approval.Approved -ne $true -or $Approval.Scope -ne 'bounded-runtime-validation') { throw 'Training approval must explicitly cover bounded runtime validation.' }
    Assert-NoReparse $Root
    $entries = @($Approval.Files.PSObject.Properties | Where-Object { $_.Name -ne '$type' })
    if (!$entries.Count) { throw 'Training approval has no deployment Files mapping.' }
    $expectedPaths = @{}
    foreach ($entry in $entries) {
        if ([IO.Path]::IsPathRooted($entry.Name) -or $entry.Name -match '(^|[\\/])\.\.([\\/]|$)' -or $entry.Value -notmatch '^[a-fA-F0-9]{64}$') { throw 'Invalid training deployment hash entry.' }
        $file = [IO.Path]::GetFullPath((Join-Path $Root $entry.Name))
        if (!$file.StartsWith($Root + '\', [StringComparison]::OrdinalIgnoreCase) -or $expectedPaths.ContainsKey($file)) { throw 'Training approval path escapes the deployment or is duplicated.' }
        Assert-NoReparse $file
        if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $entry.Value) { throw "Training deployment changed: $($entry.Name)" }
        $expectedPaths[$file] = $true
    }
    foreach ($required in @('Moniqi.Native.dll','Moniqi.Native.Core.dll','Brio.API.dll','Moniqi.Native.json','Moniqi.Native.deps.json')) {
        if (!$expectedPaths.ContainsKey((Join-Path $Root $required))) { throw "Training approval omits required deployment file: $required" }
    }
    foreach ($item in @(Get-ChildItem -LiteralPath $Root -Recurse -Force)) {
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'Training deployment contains a reparse path.' }
        if (!$item.PSIsContainer -and !$expectedPaths.ContainsKey($item.FullName)) { throw "Unreviewed training deployment file: $($item.Name)" }
    }
}
function Assert-FrozenLocalDeployment([string]$Root, [hashtable]$Files, [string]$InternalName, [string]$Version) {
    Assert-NoReparse $Root
    foreach ($name in $Files.Keys) {
        $file = Join-Path $Root $name
        Assert-NoReparse $file
        if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $Files[$name]) { throw "Frozen deployment changed: $InternalName/$name" }
    }
    $knownNonRuntimeDirectories = @($InternalName)
    if ($InternalName -eq 'Moniqi.ClientProbe') { $knownNonRuntimeDirectories += @('Metadata','Tests') }
    foreach ($item in @(Get-ChildItem -LiteralPath $Root -Recurse -Force)) {
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "Reparse item in frozen deployment: $InternalName" }
    }
    foreach ($item in @(Get-ChildItem -LiteralPath $Root -Force)) {
        if (($item.PSIsContainer -and $knownNonRuntimeDirectories -notcontains $item.Name) -or (!$item.PSIsContainer -and !$Files.ContainsKey($item.Name))) {
            throw "Unreviewed item in frozen deployment: $InternalName/$($item.Name)"
        }
    }
    $manifest = Get-Content -LiteralPath (Join-Path $Root ($InternalName + '.json')) -Encoding UTF8 -Raw | ConvertFrom-Json
    if ($manifest.InternalName -ne $InternalName -or $manifest.AssemblyVersion -ne $Version -or $manifest.DalamudApiLevel -ne 15) { throw "Frozen manifest identity/version/API changed: $InternalName" }
}
function Get-VerifiedGameModules($Process) {
    $modules = @($Process.Modules)
    foreach ($required in @('ffxiv_dx11.exe','ntdll.dll','kernel32.dll')) {
        if ($modules.ModuleName -notcontains $required) { throw 'Module enumeration is partial or unavailable; refusing an unverified duplicate-attach check. Use elevated 64-bit PowerShell.' }
    }
    $modules
}
function Assert-Profile($Config, [string[]]$AllowedPaths) {
    if ($Config.DevMode -ne $true) { throw 'Enable development mode and save the existing Dalamud configuration first.' }
    if (@(Read-DalamudList $Config.ThirdRepoList 'ThirdRepoList').Count) { throw 'Third-party repositories are configured; this restricted loader preserved the configuration and stopped.' }
    foreach ($folder in @('installedPlugins','devPlugins','plugins')) {
        $candidate = Join-Path $profileRoot $folder
        if (Test-Path -LiteralPath $candidate) {
            Assert-NoReparse $candidate
            $contents = @(Get-ChildItem -LiteralPath $candidate -Recurse -Force)
            if (@($contents | Where-Object { ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 }).Count) { throw "Reparse path in $folder." }
            if (@($contents | Where-Object { !$_.PSIsContainer }).Count) { throw "Unexpected plugin files in $folder. Existing files were preserved." }
        }
    }
    $locations = @(Read-DalamudList $Config.DevPluginLoadLocations 'DevPluginLoadLocations')
    $seen = @{}
    foreach ($location in $locations) {
        $path = Get-FullFilePath $location.Path
        $historicalNative = Join-Path $projectRoot 'Builds\NativeOnline\Moniqi.Native.dll'
        if ($IncludePractice -and $path -eq $historicalNative) {
            if ($location.IsEnabled -ne $false) { throw 'Historical Moniqi.Native location must be explicitly disabled for Practice mode.' }
            if ($seen.ContainsKey($path)) { throw "Duplicate developer plugin location: $path" }
            $seen[$path] = $false; continue
        }
        if ($AllowedPaths -notcontains $path) { throw "Unapproved developer plugin path: $path" }
        if ($IncludePractice -and $path -in @((Join-Path $projectRoot 'Builds\WorkbenchPlugin\Moniqi.Workbench.dll'), (Join-Path $projectRoot 'Builds\ClientProbe\Moniqi.ClientProbe.dll')) -and $location.IsEnabled -ne $false) {
            throw 'Historical Workbench/ClientProbe locations must be explicitly disabled for Practice mode.'
        }
        if ($seen.ContainsKey($path)) { throw "Duplicate developer plugin location: $path" }
        $seen[$path] = $location.IsEnabled -eq $true
    }
    $requiredPaths = if ($IncludePractice) { @($AllowedPaths[0], $AllowedPaths[1], (Join-Path $projectRoot 'Builds\NativePractice\Moniqi.Practice.dll')) } else { $AllowedPaths[0..1] }
    foreach ($required in $requiredPaths) {
        if (!$seen.ContainsKey($required) -or !$seen[$required]) { throw "Save and enable this developer-plugin location in Dalamud first: $required" }
    }
    $allowedNames = @('Brio','VFXEditor','Moniqi.Trace')
    if ($IncludeTraining) { $allowedNames += 'Moniqi.Native' }
    if ($IncludePractice) { $allowedNames += @('Moniqi.Workbench','Moniqi.ClientProbe','Moniqi.Practice') }
    $profiles = @(Read-DalamudList $Config.SavedProfiles 'SavedProfiles')
    if ($null -ne $Config.DefaultProfile) { $profiles += $Config.DefaultProfile }
    foreach ($profile in $profiles) {
        foreach ($plugin in @(Read-DalamudList $profile.Plugins 'Profile.Plugins')) {
            if ($IncludePractice -and $plugin.InternalName -eq 'Moniqi.Native') {
                if ($plugin.IsEnabled -ne $false) { throw 'Historical Moniqi.Native must be explicitly disabled in every saved/default profile.' }
                continue
            }
            if ($allowedNames -notcontains $plugin.InternalName) { throw "Unexpected plugin in saved/default profile: $($plugin.InternalName)" }
            if ($IncludePractice -and $plugin.InternalName -in @('Moniqi.Workbench','Moniqi.ClientProbe') -and $plugin.IsEnabled -ne $false) {
                throw 'Historical Workbench/ClientProbe must be explicitly disabled in every saved/default profile.'
            }
        }
    }
    if ($IncludePractice) {
        $defaultPlugins = @(Read-DalamudList $Config.DefaultProfile.Plugins 'DefaultProfile.Plugins')
        foreach ($requiredName in @('Brio','VFXEditor','Moniqi.Practice')) {
            $matching = @($defaultPlugins | Where-Object { $_.InternalName -eq $requiredName })
            if ($matching.Count -ne 1 -or $matching[0].IsEnabled -ne $true) { throw "Current-environment default profile must enable $requiredName exactly once." }
        }
    }
    # Dictionary metadata ($type) is not a plugin entry. Settings cannot add load locations.
    foreach ($entry in @($Config.DevPluginSettings.PSObject.Properties | Where-Object { $_.Name -ne '$type' })) {
        if ($IncludePractice) {
            $historicalNative = Join-Path $projectRoot 'Builds\NativeOnline\Moniqi.Native.dll'
            if ($entry.Name -eq $historicalNative) { continue } # No enabled location/profile may reference it.
            if ($AllowedPaths -notcontains $entry.Name) { throw "Unknown historical developer-plugin setting: $($entry.Name)" }
            if ($entry.Name -eq (Join-Path $projectRoot 'Builds\WorkbenchPlugin\Moniqi.Workbench.dll') -or $entry.Name -eq (Join-Path $projectRoot 'Builds\ClientProbe\Moniqi.ClientProbe.dll')) {
                if ($entry.Value.StartOnBoot -ne $false) { throw 'Historical Workbench/ClientProbe StartOnBoot must be explicitly false for Practice mode.' }
                continue
            }
        }
        if ($entry.Value.StartOnBoot -eq $false) { throw "A developer plugin has StartOnBoot disabled ($($entry.Name)); enable its start-on-boot option in Dalamud first." }
    }
    $locations
}

try {
    if (!(Test-Path -LiteralPath $configPath)) { throw 'The isolated profile has not been configured. Complete the first in-game setup once.' }
    Assert-NoReparse $configPath
    $configHash = (Get-FileHash -LiteralPath $configPath -Algorithm SHA256).Hash
    $config = Get-Content -LiteralPath $configPath -Encoding UTF8 -Raw | ConvertFrom-Json
    $brioRoot = Join-Path $hostRoot 'Packages\Brio-CN-0.8.0.12'
    $vfxRoot = Join-Path $hostRoot 'Packages\VFXEditor-CN-Stable-1.9.4.3'
    $allowedPaths = @((Join-Path $brioRoot 'Brio.dll'), (Join-Path $vfxRoot 'VFXEditor.dll'))
    # Optional read-only combat trace recorder; never required by a mode.
    $allowedPaths += Join-Path $projectRoot 'Builds\TracePlugin\Moniqi.Trace.dll'
    $practiceDeployments = @()
    if ($IncludePractice) {
        # Current reviewed environment only: these existing paths are not long-term product dependencies.
        $practiceDeployments = @(
            @{ Root=(Join-Path $projectRoot 'Builds\NativePractice'); Name='Moniqi.Practice'; Version='0.8.0.0'; Files=@{
                'AnoMech.Relay.dll'='50F8A7A2C69E3804F86669B5FCB4C1A9D1B762FE6B41568F6B8CFE653A0553C6'
                'LICENSE.AnoMech.md'='8486A10C4393CEE1C25392769DDD3B2D6C242D6EC7928E1414EFFF7DFB2F07EF'
                'Moniqi.Practice.deps.json'='1F2954B1B58014E8FEFC12ADD7815FC5DF350C63136EA5EACB516C4980D7494D'
                'Moniqi.Practice.dll'='96F35B01DC8BEA9E032BB8294034CE42483039D9B469B9B5168FC09676F9B5EA'
                'Moniqi.Practice.json'='E9EB7A0A86DF50BDAC62404B2F8A549516FECA1E123FBB0BC8C0F29EAF36A30C'
                'NAudio.Core.dll'='FCF493FC47A2F478A65303886B975FBDBF714CBB1F2D79F7FCE97E4BB16B01A8'
                'NAudio.WinMM.dll'='749A01EBBB5EDD8B1A03C5263B04DE6ACADECF52E4CC84D7412BC6E93F180958'
                'NOTICE.txt'='8A3EAF77534ADFACF7D89BFC1B21AEDB1BFD5F6B2134EE44DF7E1061596B9173'
                'NVorbis.dll'='D4FD7A6A7B8672B30F77DE08C0256DBCBD0D3EEE07B78554EBCE97741AA7A819'
            }}
            @{ Root=(Join-Path $projectRoot 'Builds\WorkbenchPlugin'); Name='Moniqi.Workbench'; Version='0.1.0.0'; Files=@{
                'Moniqi.Workbench.dll'='E4416BEAAAC89F799DE580813CC781B514D1731C8E770DD6B1704C8B56FE34F1'
                'Moniqi.Workbench.deps.json'='DE96DC53226E88388E0201F34291573CD61E3A40D61669C3A18D43679B3F5F67'
                'Moniqi.Workbench.json'='8C25098F6E90E18D89EE4453C80D7585BB40352882CD2FEE1D771C2260A538B6'
            }}
            @{ Root=(Join-Path $projectRoot 'Builds\ClientProbe'); Name='Moniqi.ClientProbe'; Version='0.1.0.0'; Files=@{
                'Moniqi.ClientProbe.dll'='F90E109E6F097ECF949CDCDDD47A42F5F460DCF89C34935FCDA46075EE7FC1F0'
                'Moniqi.ClientProbe.deps.json'='68AC7B9D0F65476B42FAB3887CA99AEE38107E589AB4630E3287B4CB96553290'
                'Moniqi.ClientProbe.json'='FA62C68C1604CF9EE53AFE46E629522DA32244BEE3FA4B18800C193FB811FD8B'
            }}
        )
        foreach ($deployment in $practiceDeployments) { Assert-FrozenLocalDeployment $deployment.Root $deployment.Files $deployment.Name $deployment.Version }
        $allowedPaths += @((Join-Path $projectRoot 'Builds\WorkbenchPlugin\Moniqi.Workbench.dll'), (Join-Path $projectRoot 'Builds\ClientProbe\Moniqi.ClientProbe.dll'), (Join-Path $projectRoot 'Builds\NativePractice\Moniqi.Practice.dll'))
    }
    if ($IncludeTraining) {
        $training = Join-Path $projectRoot 'Builds\NativeOnline\Moniqi.Native.dll'
        $approvalPath = Join-Path $projectRoot 'Evidence\native-online\training-plugin-approved.json'
        if (!(Test-Path -LiteralPath $approvalPath)) { throw 'Training plugin review approval is absent; community-only loading remains available.' }
        $approval = Get-Content -LiteralPath $approvalPath -Encoding UTF8 -Raw | ConvertFrom-Json
        $trainingRoot = Split-Path -Parent $training
        Assert-TrainingDeployment $trainingRoot $approval
        $manifest = Get-Content -LiteralPath (Join-Path (Split-Path -Parent $training) 'Moniqi.Native.json') -Encoding UTF8 -Raw | ConvertFrom-Json
        if ($manifest.InternalName -ne 'Moniqi.Native' -or $manifest.DalamudApiLevel -ne 15) { throw 'Training manifest identity/API mismatch.' }
        Assert-NoReparse $training
        $allowedPaths += $training
    }
    $locations = @(Assert-Profile $config $allowedPaths)
    Assert-Package $brioRoot (Join-Path $hostRoot 'downloads\Brio-CN.zip') '41FDDF60CCB687FF52BF2620DBCF4088CB065448AF735538835BB4A1F11A246E'
    Assert-Package $vfxRoot (Join-Path $hostRoot 'downloads\VFXEditor-CN-Stable.zip') '0FDF266AB74E8DBFEF58D18D1E979255D04360A0425103211A84725E7E286EE4'
    $release = Get-Content -LiteralPath (Join-Path $projectRoot 'Evidence\native-online\dalamud-cn-release.json') -Encoding UTF8 -Raw | ConvertFrom-Json
    if ($release.AssemblyVersion -ne '15.0.3.9-29-g8567fdd55' -or $release.SupportedGameVer -ne '2026.11.03.0000.0000') { throw 'This loader requires review for the changed host/client release.' }
    $hashPath = Join-Path $frameworkRoot 'hashes.json'
    if ((Get-FileHash -LiteralPath $hashPath -Algorithm MD5).Hash -ne '0743B5C4EE0A8BD989014801447CD106') { throw 'Framework manifest verification failed.' }
    $hashes = Get-Content -LiteralPath $hashPath -Encoding UTF8 -Raw | ConvertFrom-Json
    foreach ($entry in $hashes.PSObject.Properties) {
        $file = [IO.Path]::GetFullPath((Join-Path $frameworkRoot $entry.Name))
        if (!$file.StartsWith($frameworkRoot + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Manifest path escaped framework root.' }
        Assert-NoReparse $file
        if ((Get-FileHash -LiteralPath $file -Algorithm MD5).Hash -ne $entry.Value) { throw "Framework verification failed: $($entry.Name)" }
    }
    $runtimeRoot = Join-Path $env:APPDATA 'XIVLauncherCN\runtime'
    $runtimeHashPath = Join-Path $hostRoot 'downloads\runtime-hashes-10.0.1.json'
    if ((Get-FileHash -LiteralPath $runtimeHashPath -Algorithm SHA256).Hash -ne 'FA4F3427A42C458771AC7012FA2E474AA5EACFB69785FA25A3850681DC16A153') { throw 'Runtime manifest changed.' }
    $runtimeHashes = Get-Content -LiteralPath $runtimeHashPath -Encoding UTF8 -Raw | ConvertFrom-Json
    foreach ($entry in $runtimeHashes.PSObject.Properties) {
        if ($entry.Name -eq 'version') { continue }
        $file = [IO.Path]::GetFullPath((Join-Path $runtimeRoot $entry.Name))
        if (!$file.StartsWith($runtimeRoot + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Runtime path escaped runtime root.' }
        Assert-NoReparse $file
        if ((Get-FileHash -LiteralPath $file -Algorithm MD5).Hash -ne $entry.Value) { throw "Runtime verification failed: $($entry.Name)" }
    }
    $assetRoot = Join-Path $hostRoot 'Assets\117'
    $assetMetaPath = Join-Path $projectRoot 'Evidence\native-online\dalamud-assets-cn-meta.json'
    if ((Get-FileHash -LiteralPath $assetMetaPath -Algorithm SHA256).Hash -ne '46C01B785D3DC29C4F2A001C4011ED8102325988C94F7E80F7444830F7F74A43') { throw 'Asset manifest changed.' }
    $assetMeta = Get-Content -LiteralPath $assetMetaPath -Encoding UTF8 -Raw | ConvertFrom-Json
    foreach ($asset in $assetMeta.Assets) {
        $file = [IO.Path]::GetFullPath((Join-Path $assetRoot $asset.FileName))
        if (!$file.StartsWith($assetRoot + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Asset path escaped asset root.' }
        Assert-NoReparse $file
        if ((Get-FileHash -LiteralPath $file -Algorithm SHA1).Hash -ne $asset.Hash) { throw "Asset verification failed: $($asset.FileName)" }
    }
    if (!$GameProcessId) {
        $games = @(Get-Process -Name ffxiv_dx11 -ErrorAction SilentlyContinue)
        if ($games.Count -ne 1) { throw 'Open one client, or specify the intended -GameProcessId when multiple clients are open.' }
        $GameProcessId = $games[0].Id
    }
    $game = Get-Process -Id $GameProcessId
    if ($game.ProcessName -ne 'ffxiv_dx11') { throw 'Target process is not ffxiv_dx11.' }
    $gameExe = $game.MainModule.FileName
    if (!$gameExe) { throw 'Cannot inspect the game. Run at the same Windows privilege level as the game.' }
    $gameStartedUtc = $game.StartTime.ToUniversalTime().ToString('o')
    $gameVersion = (Get-Content -LiteralPath (Join-Path (Split-Path -Parent $gameExe) 'ffxivgame.ver') -Raw).Trim()
    if ($gameVersion -ne $release.SupportedGameVer) { throw "Client $gameVersion does not match framework $($release.SupportedGameVer)." }
    $modules = @(Get-VerifiedGameModules $game)
    if ($modules.ModuleName -contains 'Dalamud.Boot.dll') { throw 'Dalamud is already attached. Continue in the existing in-game UI; do not load twice.' }
    $summary = [ordered]@{ TimestampUtc=[DateTime]::UtcNow.ToString('o'); ProcessId=$GameProcessId; ProcessStartedUtc=$gameStartedUtc; GameVersion=$gameVersion; FrameworkVersion=$release.AssemblyVersion; Profile=$profileRoot; IncludeTraining=[bool]$IncludeTraining; IncludePractice=[bool]$IncludePractice; DeveloperPlugins=@($locations | ForEach-Object { @{Path=$_.Path; IsEnabled=$_.IsEnabled} }); Execute=[bool]$Execute; InitializedVerified=$false }
    $summary | ConvertTo-Json -Depth 5 | Write-Output
    if (!$Execute) { return }
    $invokeArgs = @('inject', [string]$GameProcessId, "--dalamud-working-directory=$frameworkRoot", "--dalamud-configuration-path=$configPath", "--dalamud-plugin-directory=$(Join-Path $profileRoot 'installedPlugins')", "--dalamud-asset-directory=$assetRoot", "--dalamud-temp-directory=$(Join-Path $profileRoot 'temp')", "--logpath=$(Join-Path $profileRoot 'logs')", '--logname=moniqi-native', '--dalamud-client-language=chinesesimplified', '--dalamud-platform=win32')
    $previousDotnetRoot = $env:DOTNET_ROOT
    try {
        $env:DOTNET_ROOT = Join-Path $projectRoot 'Tools\vendor\dotnet-sdk10'
        if ((Get-FileHash -LiteralPath $configPath -Algorithm SHA256).Hash -ne $configHash) { throw 'Configuration changed during validation. Retry after saving the UI.' }
        $null = Assert-Profile (Get-Content -LiteralPath $configPath -Encoding UTF8 -Raw | ConvertFrom-Json) $allowedPaths
        if ($IncludeTraining) { Assert-TrainingDeployment $trainingRoot $approval }
        foreach ($deployment in $practiceDeployments) { Assert-FrozenLocalDeployment $deployment.Root $deployment.Files $deployment.Name $deployment.Version }
        $currentGame = Get-Process -Id $GameProcessId
        if ($currentGame.StartTime.ToUniversalTime().ToString('o') -ne $gameStartedUtc -or $currentGame.MainModule.FileName -ne $gameExe) { throw 'Target game instance changed during preparation.' }
        $currentModules = @(Get-VerifiedGameModules $currentGame)
        if ($currentModules.ModuleName -contains 'Dalamud.Boot.dll') { throw 'Dalamud has already attached.' }
        & (Join-Path $frameworkRoot 'Dalamud.Injector.exe') @invokeArgs
        $code = $LASTEXITCODE
    } finally { $env:DOTNET_ROOT = $previousDotnetRoot }
    $summary.InjectorExitCode = $code
    $summary.Outcome = 'injector-returned'
    $summary | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $projectRoot 'Evidence\native-online\online-start-status.json') -Encoding utf8
    if ($code -ne 0) { throw "Injector exited with code $code. Inspect the isolated logs." }
    Write-Output 'Loader returned. Verify Dalamud and both plugins in the in-game UI. This does not start a training session.'
} catch {
    if ($Execute) {
        [ordered]@{ TimestampUtc=[DateTime]::UtcNow.ToString('o'); Outcome='stopped'; Error=$_.Exception.Message; InitializedVerified=$false } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $projectRoot 'Evidence\native-online\online-start-status.json') -Encoding utf8
    }
    throw
}

