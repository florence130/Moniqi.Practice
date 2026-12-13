param(
    [string]$CliPath='E:/moniqi/Builds/AllJobsControl/cli/bin/ControlBridgeCli/release/ControlBridgeCli.dll',
    [int]$GamePid=52172,
    [long]$ProcessStartUtcTicks=639284583888827067
)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$dotnet=Join-Path $root 'Tools/vendor/dotnet-sdk10/dotnet.exe'
$evidence=Join-Path $root ('Evidence/native-online/practice-jobs-'+[DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffffffZ'))
$null=New-Item -ItemType Directory -Path $evidence
$runtime='';$claimed=$false;$serial=0;$original=$null;$mutationUncertain=$false
$summary=[ordered]@{scope='Actual21job native practice identity/level/profile application and restoration; no player-input or full-kit acceptance';outcome='failed';jobs=@();restored=$false;offline=$false;errors=@();evidence=$evidence}
function Invoke-Control([string[]]$wire){
    $process=Get-Process -Id $GamePid
    if($process.ProcessName -ne 'ffxiv_dx11' -or $process.StartTime.ToUniversalTime().Ticks -ne $ProcessStartUtcTicks){throw 'Client identity changed.'}
    $script:serial++;$prefix='{0:D4}' -f $script:serial
    if($script:runtime){$wire+=@('--expect-runtime',$script:runtime)}
    $wire|ConvertTo-Json|Set-Content (Join-Path $evidence "$prefix.request.json")
    if($wire[0] -ne 'status'){$script:mutationUncertain=$true}
    $lines=& $dotnet $CliPath @wire 2> (Join-Path $evidence "$prefix.stderr.txt")
    $code=$LASTEXITCODE;$lines|Set-Content (Join-Path $evidence "$prefix.stdout.jsonl")
    $reply=@($lines|Where-Object {$_ -match '^\s*\{'}|ForEach-Object {$_|ConvertFrom-Json})[-1]
    if($code -ne 0 -or !$reply.ok -or ($script:runtime -and $reply.snapshot.runtimeId -ne $script:runtime)){throw 'Control request failed; inspect evidence without replaying it.'}
    if($wire[0] -ne 'status' -and $reply.receipt.status -ne 'completed'){throw 'Mutation is unconfirmed; inspect its receipt.'}
    if($wire[0] -ne 'status'){$script:mutationUncertain=$false}
    $script:lastReceipt=$reply.receipt
    return $reply.snapshot
}
function Wait-State($expected){
    $watch=[Diagnostics.Stopwatch]::StartNew()
    do{$view=Invoke-Control @('status');if($view.state -eq $expected -and !$view.busy -and ($expected -ne 'offline' -or !$view.blockReason)){return $view};Start-Sleep -Milliseconds 250}while($watch.Elapsed.TotalSeconds -lt 20)
    throw "Client did not settle to $expected."
}
try{
    $original=Invoke-Control @('status');$runtime=$original.runtimeId
    if($original.state -ne 'offline' -or $original.busy -or $original.blockReason -or $original.practiceJob.restorationPending){throw 'Begin from settled offline state with no active practice override.'}
    $original|ConvertTo-Json -Depth 30|Set-Content (Join-Path $evidence 'original.json')
    $claimed=$true;$null=Invoke-Control @('--enter','dsr');$view=Wait-State 'ready'
    $jobs=@($view.practiceJob.supportedJobs|Where-Object {$_.jobId -ne 0})
    if($jobs.Count -ne 21 -or @($jobs|Where-Object jobId -eq 36).Count){throw 'Expected21 standard practice identities without Blue Mage.'}
    foreach($job in $jobs){
        $view=Invoke-Control @('--practice-job',[string]$job.jobId)
        $detail=$lastReceipt.message|ConvertFrom-Json
        if($view.practiceJob.selectedJob -ne $job.jobId -or $view.practiceJob.effectiveJob -ne $job.jobId -or $view.practiceJob.effectiveLevel -ne 90 -or !$view.practiceJob.restorationPending){throw "Native identity/level did not confirm for $($job.jobId)."}
        if(!$detail.NativeProfileConfirmed -or $detail.NativePlayerStateJob -ne $job.jobId -or $detail.NativeGaugeJob -ne $job.jobId){throw "Native profile and gauge did not confirm for $($job.jobId)."}
        $summary.jobs+=@{job=$job.jobId;name=$job.name;state=$view.practiceJob.state;nativeProfileConfirmed=$detail.NativeProfileConfirmed;nativeGaugeJob=$detail.NativeGaugeJob}
        Write-Host "Native job $($job.jobId) $($job.name) level90 confirmed."
    }
    $view=Invoke-Control @('--practice-job','0')
    $detail=$lastReceipt.message|ConvertFrom-Json
    if($view.practiceJob.restorationPending -or $view.practiceJob.effectiveJob -ne $original.practiceJob.effectiveJob -or $view.practiceJob.effectiveLevel -ne $original.practiceJob.effectiveLevel){throw 'Original native identity did not restore.'}
    if(!$detail.OriginalArraysMatch -or $detail.OriginalGaugeFieldsMatch -ne $true){throw 'Original level/experience arrays and typed gauge fields did not restore.'}
    $summary.restored=$true;$summary.outcome='all21-native-identities-restored'
}catch{$summary.errors+=@($_.Exception.Message)}
finally{
    if($claimed -and $mutationUncertain){
        $summary.errors+=@('Recovery kept read-only because a mutation outcome is unconfirmed; inspect receipts before another command.')
        try{$view=Invoke-Control @('status');$view|ConvertTo-Json -Depth 30|Set-Content (Join-Path $evidence 'final-unconfirmed.json')}catch{$summary.errors+=@('Readback: '+$_.Exception.Message)}
    }
    elseif($claimed){try{
        $view=Invoke-Control @('status')
        if($view.state -eq 'ready' -and $view.practiceJob.restorationPending){$null=Invoke-Control @('--practice-job','0')}
        if($view.state -ne 'offline'){$null=Invoke-Control @('--leave')}
        $view=Wait-State 'offline';$summary.offline=$true
        $summary.restored=!$view.practiceJob.restorationPending -and $view.practiceJob.effectiveJob -eq $original.practiceJob.effectiveJob -and $view.practiceJob.effectiveLevel -eq $original.practiceJob.effectiveLevel
        $view|ConvertTo-Json -Depth 30|Set-Content (Join-Path $evidence 'final.json')
    }catch{$summary.errors+=@('Recovery: '+$_.Exception.Message)}}
    $summary|ConvertTo-Json -Depth 8|Set-Content (Join-Path $evidence 'summary.json')
}
$summary|ConvertTo-Json -Depth 5
if($summary.errors.Count -or !$summary.restored -or !$summary.offline){exit 1}
