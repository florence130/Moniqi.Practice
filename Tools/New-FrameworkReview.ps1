param(
    [Parameter(Mandatory)][ValidateSet('blue','soil')][string]$Channel,
    [Parameter(Mandatory)][string]$Desktop,
    [Parameter(Mandatory)][string]$FrameworkDirectory,
    [Parameter(Mandatory)][string]$Archive,
    [Parameter(Mandatory)][ValidatePattern('^[0-9A-Fa-f]{64}$')][string]$PublisherSha256,
    [Parameter(Mandatory)][string]$OutputRoot
)
# Generate a review candidate from verified distribution inputs. Publication is separate.
$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -ne 'Desktop') { throw 'Use Windows PowerShell 5.1 with the matching desktop build.' }
$Channel = $Channel.ToLowerInvariant()
$archiveFile = (Resolve-Path -LiteralPath $Archive).Path
$folder = (Resolve-Path -LiteralPath $FrameworkDirectory).Path
$digest = (Get-FileHash -LiteralPath $archiveFile -Algorithm SHA256).Hash
if ($digest -ne $PublisherSha256) { throw 'The archive does not match the publisher digest.' }
$desktopAssembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $Desktop).Path)
$installer = $desktopAssembly.GetType('Moniqi.Desktop.EnvironmentInstaller',$true)
$patch = $desktopAssembly.GetType('AnoMech.Cn.CnFrameworkPatch',$true)
$flags = [Reflection.BindingFlags]'Static,NonPublic'
$contract = $desktopAssembly.GetType('AnoMech.Cn.CnClientRelease',$true).GetField('Current',$flags).GetValue($null)
$list = $installer.GetMethod('ArchiveListDigest',$flags).Invoke($null,@([string]$archiveFile))
if (!$installer.GetMethod('OfficialFilesReady',$flags).Invoke($null,@([string]$folder,[string]$list))) {
    throw 'The extracted framework differs from the official file list.'
}
$candidate = $patch.GetMethod('Inspect',$flags).Invoke($null,@([string]$folder,$Channel,[string]$digest,[string]$list,$null))
if (!$candidate) { throw 'The framework falls outside the supported API or native version family.' }
$directory = Join-Path $OutputRoot "compatibility/$($contract.GameVersion)/$Channel"
$path = Join-Path $directory ($digest.ToLowerInvariant() + '.json')
if (Test-Path -LiteralPath $path) { throw 'A review already exists at the output path.' }
[void][IO.Directory]::CreateDirectory($directory)
$json = $candidate | Select-Object Game,Channel,BaselineStructs,Archive,List,Dalamud,Structs,Lumina | ConvertTo-Json
[IO.File]::WriteAllText($path,$json,[Text.UTF8Encoding]::new($false))
if (!$patch.GetProperty('NeedsReview',[Reflection.BindingFlags]'Instance,NonPublic').GetValue($candidate)) {
    Write-Output 'The native library is already approved for this channel. No published review is needed.'
} else {
    Write-Output 'Review the changed native library against the baseline and verify the existing plugin before publication.'
}
Get-Item -LiteralPath $path
