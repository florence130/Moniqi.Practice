param(
    [Parameter(Mandatory)][int]$GamePid,
    [Parameter(Mandatory)][long]$ProcessStartUtcTicks,
    [Parameter(Mandatory)][ValidatePattern('^[0-9A-Fa-f]{64}$')][string]$CandidateAssemblySha256,
    [string]$CandidateDirectory,
    [string]$ControlCliAssembly,
    [switch]$UseBridgeIdleReadback,
    [Guid]$ExpectedRuntimeId=[Guid]::Empty
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$root=(Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$candidateRoot=if($CandidateDirectory){(Resolve-Path -LiteralPath $CandidateDirectory).Path}else{Join-Path $root 'Builds/NativeRuntimeCandidate/single-path-candidate'}
$source=Join-Path $candidateRoot 'Moniqi.Practice.dll'
$newHash=$CandidateAssemblySha256.ToUpperInvariant()
if((Get-FileHash -LiteralPath $source).Hash -ne $newHash){throw 'Explicit candidate assembly hash does not match.'}
$process=Get-Process -Id $GamePid
if($process.ProcessName -ne 'ffxiv_dx11' -or $process.StartTime.ToUniversalTime().Ticks -ne $ProcessStartUtcTicks){throw 'Process changed.'}
$observationNonce=$null;$observationRuntimeId=$null;$observationSource='native-observer'
if($UseBridgeIdleReadback){
    if($ExpectedRuntimeId -eq [Guid]::Empty){throw 'Bridge idle verification requires an explicit runtime identity.'}
    $started=[Diagnostics.Stopwatch]::StartNew()
    $cli=if($ControlCliAssembly){(Resolve-Path -LiteralPath $ControlCliAssembly).Path}else{Join-Path $root 'Builds/FinalControlCli/bin/ControlBridgeCli/release/ControlBridgeCli.dll'}
    if(!(Test-Path -LiteralPath $cli -PathType Leaf)){throw 'Build the control CLI and supply its assembly path before bridge idle verification.'}
    $lines=& (Join-Path $root 'Tools/vendor/dotnet-sdk10/dotnet.exe') $cli status --expect-runtime $ExpectedRuntimeId.ToString('D')
    if($LASTEXITCODE -ne 0){throw 'Bridge idle observation failed.'}
    $responses=@($lines|ForEach-Object {$_|ConvertFrom-Json})
    $response=$responses[-1];$view=$response.snapshot
    if(!$response.ok -or $view.runtimeId -ne $ExpectedRuntimeId.ToString('D') -or $view.state -ne 'offline' -or $view.busy -or $view.dutyId -or
        @($view.actors|Where-Object {$_.kind -in @('bot','enemy')}).Count -gt 0){throw 'Bridge does not confirm an idle runtime with no owned world.'}
    if($started.Elapsed.TotalSeconds -gt 5){throw 'Bridge idle observation became stale.'}
    $observationRuntimeId=$view.runtimeId;$observationSource='v2-framework-offline-readback'
}else{
$lines=& (Join-Path $root 'Tools/vendor/dotnet-sdk10/dotnet.exe') (Join-Path $PSScriptRoot 'control-cli/bin/Release/net10.0/CnPracticeControl.dll') $GamePid $ProcessStartUtcTicks observe 10
if($LASTEXITCODE -ne 0){throw 'Current runtime observation failed.'}
$responses=@($lines|ForEach-Object {$_|ConvertFrom-Json})
$reply=@($responses|Where-Object Status -eq 'executed')
if($reply.Count -ne 1 -or $reply[0].Pid -ne $GamePid -or $reply[0].ProcessStartUtcTicks -ne $ProcessStartUtcTicks){throw 'No exact runtime receipt.'}
$view=$reply[0].Message|ConvertFrom-Json
if($view.Build -ne '0.8.0' -or $view.Status -ne 'Offline' -or $view.IsContained -ne $false -or $null -ne $view.Zone -or $null -ne $view.Scenario){throw 'A native session may be owned; ordinary idle update refused.'}
if(([DateTimeOffset]::UtcNow-[DateTimeOffset]$reply[0].Utc).TotalSeconds -gt 5){throw 'Idle observation became stale.'}
$observationNonce=$reply[0].Nonce
}
$receiptPath=Join-Path $root 'Evidence/native-online/practice-deployment-v080.json'
$deployed=Get-Content $receiptPath -Raw|ConvertFrom-Json
$oldHash=$deployed.Files.'Moniqi.Practice.dll'
$stable=Join-Path $root 'Builds/NativePractice'
foreach($entry in $deployed.Files.PSObject.Properties){if((Get-FileHash (Join-Path $stable $entry.Name)).Hash -ne $entry.Value){throw 'Stable files changed.'}}
if($oldHash -eq $newHash -or (Get-FileHash $source).Hash -ne $newHash){throw 'New assembly is absent or changed.'}
$updates=@(foreach($relative in @('Native/start-online-cn.ps1','Tools/LoaderChecks/Check-PracticeLoader.ps1')){
    $path=Join-Path $root $relative;$text=[IO.File]::ReadAllText($path)
    if([regex]::Matches($text,[regex]::Escape($oldHash)).Count -ne 1){throw 'Loader hash pin changed.'}
    @{Path=$path;New=$text.Replace($oldHash,$newHash)}
})
# One rollback slot, overwritten by every update (user, 2026-11-10: updates overwrite the old version;
# no growing pile of dated backups). It holds only the build this update replaces.
$backup=Join-Path $root 'Builds/NativePractice-previous'
if(Test-Path -LiteralPath $backup){Remove-Item -LiteralPath $backup -Recurse -Force}
$null=New-Item -ItemType Directory -Path $backup
Copy-Item -LiteralPath (Join-Path $stable 'Moniqi.Practice.dll') -Destination $backup
Copy-Item -LiteralPath $receiptPath -Destination $backup
foreach($entry in $updates){Copy-Item -LiteralPath $entry.Path -Destination $backup}
if((Get-FileHash (Join-Path $backup 'Moniqi.Practice.dll')).Hash -ne $oldHash){throw 'Backup verification failed.'}
Copy-Item -LiteralPath $source -Destination (Join-Path $stable 'Moniqi.Practice.dll')
if((Get-FileHash (Join-Path $stable 'Moniqi.Practice.dll')).Hash -ne $newHash){throw 'Copy verification failed.'}
foreach($entry in $updates){[IO.File]::WriteAllText($entry.Path,$entry.New)}
$deployed.Files.'Moniqi.Practice.dll'=$newHash
$history=@();if($deployed.PSObject.Properties.Name -contains 'IdleUpdates'){$history=@($deployed.IdleUpdates)}
$history+=@{Utc=[DateTime]::UtcNow.ToString('o');Pid=$GamePid;ProcessStartUtcTicks=$ProcessStartUtcTicks;ObservationNonce=$observationNonce;ObservationRuntimeId=$observationRuntimeId;ObservationSource=$observationSource;PreviousHash=$oldHash;NewHash=$newHash;Backup=$backup;NativeSessionActive=$false}
$deployed|Add-Member -NotePropertyName IdleUpdates -NotePropertyValue $history -Force
$deployed|ConvertTo-Json -Depth 12|Set-Content $receiptPath -Encoding utf8
[pscustomobject]@{Updated=$true;ProcessId=$GamePid;ObservationNonce=$observationNonce;ObservationRuntimeId=$observationRuntimeId;ObservationSource=$observationSource;NewHash=$newHash;AutomaticReloadExpected=$true}
