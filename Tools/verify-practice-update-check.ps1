param([Parameter(Mandatory)][string]$BuildRoot, [Parameter(Mandatory)][string]$WorkRoot)
$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath $WorkRoot) { throw 'Use a new fixture directory.' }
$releaseDir = Join-Path $BuildRoot 'PracticeConsole'
$desktop = Join-Path $releaseDir 'MoniqiConsole.exe'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $desktop).Path)
$static = [Reflection.BindingFlags]'Static, NonPublic'
$instance = [Reflection.BindingFlags]'Instance, NonPublic'
$releaseType = $assembly.GetType('Moniqi.Desktop.ReleaseInfo', $true)
$installerType = $assembly.GetType('Moniqi.Desktop.EnvironmentInstaller', $true)
$embedded = $releaseType.GetMethod('Read', $static).Invoke($null, $null)
$method = $installerType.GetMethod('CheckAvailable', $instance)
$checks = New-Object 'Collections.Generic.List[string]'
function Assert([bool]$condition, [string]$label) { if (!$condition) { throw $label }; $checks.Add($label) }
$work = (New-Item -ItemType Directory -Path $WorkRoot).FullName
$bundle = (New-Item -ItemType Directory -Path (Join-Path $work 'PracticeConsole')).FullName
$feed = (New-Item -ItemType Directory -Path (Join-Path $work 'practice-updates')).FullName
$profileDir = Join-Path $work 'profile'
$downloadDir = Join-Path $work 'cache'
$probe = $installerType.GetConstructors($instance)[0].Invoke(@($profileDir.psobject.BaseObject, $downloadDir.psobject.BaseObject, $bundle.psobject.BaseObject, $embedded.psobject.BaseObject))
$game = Join-Path $work 'ffxiv_dx11.exe'; [IO.File]::WriteAllText($game, 'Version check fixture. This file is never executed.')
$ver = Join-Path $work 'ffxivgame.ver'; [IO.File]::WriteAllText($ver, $embedded.gameVersion)
$fileName = $embedded.gameVersion + '.json'
$published = Get-Content (Join-Path (Join-Path $BuildRoot 'practice-updates') $fileName) -Raw -Encoding UTF8 | ConvertFrom-Json
$entry = Join-Path $feed $fileName
function Offer { $published | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $entry -Encoding UTF8 }
function Inspect([bool]$looks) { $method.Invoke($probe, @($game.psobject.BaseObject, '', $looks)).GetAwaiter().GetResult() }
$published.revision++; $published.gameHash = (Get-FileHash -LiteralPath $game).Hash; Offer
$full = Inspect $true
Assert ($full.Contains('Moniqi.Practice '+$embedded.version) -and $full.Contains('卫月 '+$embedded.frameworkVersion) -and $full.Contains('Penumbra '+$published.appearance.Penumbra.version) -and $full.Contains('Glamourer '+$published.appearance.Glamourer.version)) 'Reports each selected component and the release versions'
Assert ($full.Contains('练习暂不可用')) 'A diagnostic package identifies the missing client qualification before installation'
$referenceHash = $published.keepaliveReferenceHash
$published.keepaliveReferenceHash = $published.gameHash; Offer
Assert (!(Inspect $false).Contains('练习暂不可用')) 'A matching executable identity accepts the same heartbeat reference'
$published.keepaliveReferenceHash = 'bad'; Offer
$rejected = $false
try { Inspect $false | Out-Null } catch { $rejected = $_.Exception.GetBaseException().Message.Contains('心跳配置') }
Assert $rejected 'Malformed compatibility metadata is rejected'
$published.PSObject.Properties.Remove('keepaliveReferenceHash'); Offer
Assert (!(Inspect $false).Contains('练习暂不可用')) 'Older release manifests remain readable without a qualification stamp'
$published | Add-Member -NotePropertyName keepaliveReferenceHash -NotePropertyValue $referenceHash; Offer
$basic = Inspect $false
Assert (!$basic.Contains('Penumbra') -and !$basic.Contains('Glamourer')) 'Optional appearance packages follow the checkbox'
Assert (!(Test-Path $profileDir) -and !(Test-Path $downloadDir)) 'Inspecting does not create the profile or cache'
$published.appearance.Penumbra.version = '9.1.0.0'; Offer
Assert ((Inspect $true).Contains('Penumbra 9.1.0.0')) 'A feed change updates the required appearance version without a new console'
$published.appearance.Penumbra.sha256 = 'bad'; Offer
$rejected = $false
try { Inspect $true | Out-Null } catch { $rejected = $_.Exception.GetBaseException().Message.Contains('校验值') }
Assert $rejected 'Invalid dependency hash is rejected'
$published.PSObject.Properties.Remove('appearance'); Offer
Assert ((Inspect $true).Contains('Penumbra 1.7.2.4')) 'Existing releases use their original appearance defaults'
$published.gameHash = 'F' * 64; Offer
Assert ((Inspect $false).Contains('文件与版本')) 'Wrong game image is identified'
[IO.File]::WriteAllText($ver, '2099.01.01.0000.0000')
Assert ((Inspect $false).Contains('没有适配游戏')) 'Unknown game build is reported'
[ordered]@{desktop=(Get-FileHash $desktop).Hash; checks=$checks; count=$checks.Count} | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $work 'results.json') -Encoding UTF8
Write-Output "$($checks.Count) automatic-version checks passed."
