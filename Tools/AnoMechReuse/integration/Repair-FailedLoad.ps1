param([Parameter(Mandatory)][int]$GamePid, [Parameter(Mandatory)][long]$ProcessStartUtcTicks)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$root=(Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$process=Get-Process -Id $GamePid
if($process.ProcessName -ne 'ffxiv_dx11' -or $process.StartTime.ToUniversalTime().Ticks -ne $ProcessStartUtcTicks){throw 'Process identity changed.'}
$logPath=Join-Path $root 'Tools/NativeHostCN/Profile/logs/dalamud-moniqi-native.log'
$logStream=[IO.FileStream]::new($logPath,[IO.FileMode]::Open,[IO.FileAccess]::Read,([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
$logReader=[IO.StreamReader]::new($logStream)
try { $log=$logReader.ReadToEnd() } finally { $logReader.Dispose() }
$load=$log.LastIndexOf('[LocalPlugin] Loading Moniqi.Practice.dll',[StringComparison]::Ordinal)
$failure=$log.LastIndexOf('Moniqi.Practice: Dev plugin failed to load',[StringComparison]::Ordinal)
if($load -lt 0 -or $failure -lt $load){throw 'The last plugin load is not a confirmed failure.'}
$tail=$log.Substring($load)
if(!$tail.Contains('Not on main thread!') -or !$tail.Contains('ZoneControl.RefreshKeepaliveObservation()') -or
    $tail.Contains('Finished loading Moniqi.Practice') -or $tail.Contains('[ZoneControl] Initialized.') -or
    $tail.Contains('[ZoneControl] Entered territory') -or $tail.Contains('[ZoneGuard] Armed for territory')){throw 'Unexpected load state; no repair performed.'}
$startup=Get-Content (Join-Path $root 'Evidence/native-online/online-start-status.json') -Raw | ConvertFrom-Json
if($startup.ProcessId -ne $GamePid -or ([DateTime]$startup.ProcessStartedUtc).ToUniversalTime().Ticks -ne $ProcessStartUtcTicks){throw 'Startup receipt differs from process.'}
$receiptPath=Join-Path $root 'Evidence/native-online/practice-deployment-v080.json'
$deployed=Get-Content $receiptPath -Raw | ConvertFrom-Json
$manifest=Get-Content (Join-Path $PSScriptRoot 'manifest.json') -Raw | ConvertFrom-Json
$oldHash=$deployed.Files.'Moniqi.Practice.dll'
$newHash=($manifest.SinglePathCandidate | Where-Object Name -eq 'Moniqi.Practice.dll').Sha256
if($newHash -eq $oldHash){throw 'No changed candidate assembly.'}
$stable=Join-Path $root 'Builds/NativePractice'
foreach($entry in $deployed.Files.PSObject.Properties){
    if((Get-FileHash (Join-Path $stable $entry.Name)).Hash -ne $entry.Value){throw 'Deployed files changed.'}
    if($entry.Name -ne 'Moniqi.Practice.dll' -and ($manifest.SinglePathCandidate | Where-Object Name -eq $entry.Name).Sha256 -ne $entry.Value){
        if($entry.Name -ne 'Moniqi.Practice.json'){throw 'Only the failed-load assembly may change.'}
        $oldJson=Get-Content (Join-Path $stable $entry.Name) -Raw | ConvertFrom-Json
        $newJson=Get-Content (Join-Path $PSScriptRoot ('single-path-candidate/'+$entry.Name)) -Raw | ConvertFrom-Json
        if(Compare-Object @($oldJson.PSObject.Properties.Name) @($newJson.PSObject.Properties.Name)){throw 'Manifest shape changed.'}
        foreach($property in $oldJson.PSObject.Properties){
            if((ConvertTo-Json -InputObject $property.Value -Depth 10 -Compress) -cne (ConvertTo-Json -InputObject $newJson.($property.Name) -Depth 10 -Compress)){throw 'Manifest contents changed.'}
        }
    }
}
$source=Join-Path $PSScriptRoot 'single-path-candidate/Moniqi.Practice.dll'
if((Get-FileHash $source).Hash -ne $newHash){throw 'Candidate assembly changed.'}
$updates=@(foreach($relative in @('Native/start-online-cn.ps1','Tools/LoaderChecks/Check-PracticeLoader.ps1')){
    $path=Join-Path $root $relative
    $text=[IO.File]::ReadAllText($path)
    if([regex]::Matches($text,[regex]::Escape($oldHash)).Count -ne 1){throw 'Loader pin is not the exact old assembly hash.'}
    @{Path=$path;Old=$text;New=$text.Replace($oldHash,$newHash)}
})
$backup=Join-Path $root 'Builds/NativePractice-v080-failed-load'
if(Test-Path -LiteralPath $backup){throw 'Failed-load backup already exists.'}
$null=New-Item -ItemType Directory -Path $backup
Copy-Item -LiteralPath (Join-Path $stable 'Moniqi.Practice.dll') -Destination $backup
foreach($entry in $updates){Copy-Item -LiteralPath $entry.Path -Destination $backup}
Copy-Item -LiteralPath $receiptPath -Destination $backup
if((Get-FileHash (Join-Path $backup 'Moniqi.Practice.dll')).Hash -ne $oldHash){throw 'Backup verification failed.'}
$process=Get-Process -Id $GamePid
if($process.StartTime.ToUniversalTime().Ticks -ne $ProcessStartUtcTicks){throw 'Process changed before repair.'}
Copy-Item -LiteralPath $source -Destination (Join-Path $stable 'Moniqi.Practice.dll')
if((Get-FileHash (Join-Path $stable 'Moniqi.Practice.dll')).Hash -ne $newHash){throw 'Assembly repair hash failed.'}
foreach($entry in $updates){[IO.File]::WriteAllText($entry.Path,$entry.New)}
$deployed.Files.'Moniqi.Practice.dll'=$newHash
$deployed | Add-Member -NotePropertyName FailedLoadRepair -NotePropertyValue ([ordered]@{Utc=[DateTime]::UtcNow.ToString('o');Pid=$GamePid;ProcessStartUtcTicks=$ProcessStartUtcTicks;Backup=$backup;PreviousHash=$oldHash;NewHash=$newHash;Reason='Move new player-context sampling from plugin construction to existing Framework TickGuard';RuntimeVerified=$false}) -Force
$deployed | ConvertTo-Json -Depth 10 | Set-Content $receiptPath -Encoding utf8
[pscustomobject]@{AssemblyUpdated=$true;AutomaticReloadExpected=$true;RuntimeVerified=$false;Backup=$backup;NewHash=$newHash}
