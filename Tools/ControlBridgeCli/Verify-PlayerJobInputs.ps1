param(
    [Parameter(Mandatory)][int]$GamePid,
    [Parameter(Mandatory)][long]$ProcessStartUtcTicks,
    [string]$CliPath='E:/moniqi/Builds/AllJobsLoadingGuard20261026/cli-artifacts/bin/ControlBridgeCli/release/ControlBridgeCli.dll',
    [int[]]$JobIds=@(19,21,32,37,24,28,33,40,20,22,30,34,39,41,23,31,38,25,27,35,42)
)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$dotnet=Join-Path $root 'Tools/vendor/dotnet-sdk10/dotnet.exe'
$evidence=Join-Path $root ('Evidence/native-online/player-job-inputs-'+[DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffffffZ'))
$null=New-Item -ItemType Directory -Path $evidence
$runtime='';$serial=0;$claimed=$false;$original=$null;$mutationUncertain=$false;$inputUncertain=$false;$lastReceipt=$null
$standard=@(19,21,32,37,24,28,33,40,20,22,30,34,39,41,23,31,38,25,27,35,42)
if(!$JobIds.Count -or @($JobIds|Where-Object {$_ -notin $standard}).Count -or @($JobIds|Sort-Object -Unique).Count -ne $JobIds.Count){throw 'Select distinct standard jobs; Blue Mage is excluded.'}
$summary=[ordered]@{outcome='failed';runtimeId='';jobs=@();restored=$false;offline=$false;errors=@();evidence=$evidence;scope='One source-ready native direct-damage input per selected job, unchanged native gates, sequence-matched confirmed source delivery; not full-kit, hotbar layout or numeric calibration acceptance.'}
function Save($name,$value){$value|ConvertTo-Json -Depth 64|Set-Content (Join-Path $evidence $name) -Encoding utf8}
function Assert-Process {
    $process=Get-Process -Id $GamePid
    if($process.ProcessName -ne 'ffxiv_dx11' -or $process.StartTime.ToUniversalTime().Ticks -ne $ProcessStartUtcTicks){throw 'Client process identity changed.'}
}
function Invoke-Control([string[]]$wire){
    Assert-Process
    $script:serial++;$prefix='{0:D4}' -f $script:serial
    if($script:runtime){$wire+=@('--expect-runtime',$script:runtime)}
    Save "$prefix.request.json" $wire
    if($wire[0] -ne 'status'){$script:mutationUncertain=$true}
    $lines=& $dotnet $CliPath @wire 2> (Join-Path $evidence "$prefix.stderr.txt")
    $code=$LASTEXITCODE;$lines|Set-Content (Join-Path $evidence "$prefix.stdout.jsonl")
    $responses=@($lines|Where-Object {$_ -match '^\s*\{'}|ForEach-Object {$_|ConvertFrom-Json})
    if(!$responses.Count){throw 'No complete control response; no mutation will be retried.'}
    $reply=$responses[-1]
    if($script:runtime -and $reply.snapshot.runtimeId -ne $script:runtime){throw 'Runtime identity changed.'}
    if($code -ne 0 -or !$reply.ok){throw 'Control request failed; inspect its saved receipt.'}
    if($wire[0] -ne 'status' -and $reply.receipt.status -ne 'completed'){throw 'Mutation is unconfirmed; recovery remains read-only.'}
    if($wire[0] -ne 'status'){$script:mutationUncertain=$false}
    $script:lastReceipt=$reply.receipt
    return $reply.snapshot
}
function Wait-State([string]$state,[int]$job=0){
    $watch=[Diagnostics.Stopwatch]::StartNew()
    do{
        $view=Invoke-Control @('status')
        $ready=$view.state -eq $state -and !$view.busy
        if($state -eq 'offline'){$ready=$ready -and !$view.blockReason -and !$view.practiceJob.restorationPending}
        if($state -eq 'running'){$ready=$ready -and @($view.combat.jobModels|Where-Object {$_.localPlayer -and $_.classJob -eq $job}).Count -eq 1}
        if($ready){return $view}
        Start-Sleep -Milliseconds 250
    }while($watch.Elapsed.TotalSeconds -lt 20)
    throw "Client did not settle to $state."
}
function Read-Native([string]$name){
    Assert-Process
    $lines=& $dotnet (Join-Path $root 'Tools/AnoMechReuse/integration/control-cli/bin/Release/net10.0/CnPracticeControl.dll') $GamePid $ProcessStartUtcTicks observe 10
    $code=$LASTEXITCODE;$lines|Set-Content (Join-Path $evidence ($name+'.jsonl'))
    $replies=@($lines|Where-Object {$_ -match '^\s*\{'}|ForEach-Object {$_|ConvertFrom-Json}|Where-Object Status -eq 'executed')
    if($code -ne 0 -or $replies.Count -ne 1 -or $replies[0].Pid -ne $GamePid -or $replies[0].ProcessStartUtcTicks -ne $ProcessStartUtcTicks){throw 'Native readback did not confirm the exact client.'}
    $native=$replies[0].Message|ConvertFrom-Json
    Save ($name+'.json') $native
    return $native
}
function Test-UnstartedInput($native,$request){
    $inputState=$native.CombatSettlement.PlayerInputProbe
    $fields=@('ActionQueued','AnimationLock','CastActionId','AreaTargetingActionId','LastUsedActionSequence','LastHandledActionSequence','IsCasting')
    if(!$inputState -or @($fields|Where-Object {$null -eq $inputState.$_}).Count){return $false}
    return !$inputState.ActionQueued -and !$inputState.IsCasting -and $inputState.CastActionId -eq 0 -and
        $inputState.AreaTargetingActionId -eq 0 -and [double]::IsFinite([double]$inputState.AnimationLock) -and $inputState.AnimationLock -le 0 -and
        $inputState.LastUsedActionSequence -eq $request.SequenceBefore -and $inputState.LastHandledActionSequence -eq $request.SequenceBefore -and
        @($native.CombatSettlement.PlayerInputSettlement|Where-Object {$_.SourceSequence -ne $request.SequenceBefore}).Count -eq 0
}
try{
    $original=Invoke-Control @('status');$runtime=$original.runtimeId;$summary.runtimeId=$runtime
    if($original.state -ne 'offline' -or $original.busy -or !$original.loggedIn -or $original.practiceJob.restorationPending){throw 'Begin logged in outside practice with no active override.'}
    Save 'original.json' $original
    $null=Wait-State 'offline';$claimed=$true
    $null=Invoke-Control @('--set-invincible','true');$null=Invoke-Control @('--set-speed','1')
    foreach($job in $JobIds){
        $null=Wait-State 'offline'
        $null=Invoke-Control @('--enter','dsr');$null=Wait-State 'ready'
        $null=Invoke-Control @('--practice-job',[string]$job)
        $null=Invoke-Control @('--start','P1Knights');$view=Wait-State 'running' $job
        if(@($view.combat.jobModels|Where-Object {$_.localPlayer -and $_.faulted}).Count){throw 'The player source session faulted before input.'}
        if($view.capabilities -notcontains 'command.validatePracticeJobInput'){throw 'The bounded source-player input capability is unavailable.'}
        $nativeReady=$false
        for($stream=0;$stream -lt 6;$stream++){
            $native=Read-Native "job-$job-pre-input-$stream"
            $drawn=@($native.CombatSettlement.PlayerInputProbe.ProbeCandidates|Where-Object HasDrawObject)
            if($drawn.Count){$nativeReady=$true}
            if(@($drawn|Where-Object {$_.CanTarget -eq $true -and $null -ne $_.RangeOrLineOfSight -and $_.RangeOrLineOfSight -in @(0,565) -and $null -ne $_.Status -and $_.Status -eq 0}).Count){break}
            Start-Sleep -Seconds 1
        }
        if(!$nativeReady){throw 'Owned native target models did not finish streaming before the bounded probe.'}
        $view=Invoke-Control @('--validate-practice-job-input');$request=$lastReceipt.message|ConvertFrom-Json
        Save "job-$job-input.json" $request
        if(!$request.InputSubmitted){
            $summary.jobs+=@{job=$job;outcome='native-gated';request=$request}
            Write-Host "job=$job native gate accepted no source-ready candidate; no input submitted."
        }else{
            $inputUncertain=$true
            if(!$request.NativeRequestAccepted){
                $native=Read-Native "job-$job-refused-native"
                if(!(Test-UnstartedInput $native $request)){throw 'A refused request has unconfirmed native state; no replay or automatic exit.'}
                $inputUncertain=$false
                $summary.jobs+=@{job=$job;outcome='native-request-refused';request=$request;diagnostics=$native.CombatSettlement.PlayerInputProbe}
                Write-Host "job=$job native request refused; settled unchanged sequence confirmed, no replay."
                $null=Invoke-Control @('--leave');$null=Wait-State 'offline'
                continue
            }
            if($request.SequenceAfter -eq $request.SequenceBefore){throw 'Native input admission has not advanced its sequence; no replay or automatic exit.'}
            $watch=[Diagnostics.Stopwatch]::StartNew();$matched=@()
            do{
                $view=Invoke-Control @('status');Save "job-$job-last.json" $view
                if($view.state -ne 'running' -or $view.practiceJob.effectiveJob -ne $job){throw 'Player input lost its owned run identity.'}
                $matched=@($view.combat.events|Where-Object {$_.source -eq '玩家' -and $_.actionId -eq $request.ActionId -and $_.state -eq 'applied' -and $_.healthBefore -gt $_.healthAfter -and $_.appliedDelta -gt 0})
                if($matched.Count){break};Start-Sleep -Milliseconds 400
            }while($watch.Elapsed.TotalSeconds -lt 15)
            $native=Read-Native "job-$job-native"
            $model=$native.CombatSettlement.JobModels.Player
            $confirmed=@($model.Confirmations|Where-Object {$_.SourceSequence -eq $request.SequenceAfter -and $_.InputActionId -eq $request.ActionId -and $_.GlobalSequence -gt 0 -and $_.DirectDamage})
            $after=@($native.CombatSettlement.PlayerInputSettlement|Where-Object {$_.SourceSequence -eq $request.SequenceAfter -and $_.ActionId -eq $request.ActionId -and $_.Stage -eq 'afterHandlers'})
            if(!$matched.Count -or $confirmed.Count -ne 1 -or $after.Count -ne 1 -or $model.Faulted -or $model.InputFailure){throw 'Sequence-matched native source damage and completed input were not confirmed; recovery remains read-only.'}
            $inputUncertain=$false
            $summary.jobs+=@{job=$job;outcome='source-native-input-confirmed';request=$request;events=$matched;confirmation=$confirmed[0];recastFailure=$model.RecastFailure;recastStatus=$model.RecastStatus}
            Write-Host "job=$job action=$($request.ActionId) sequence=$($request.SequenceAfter) native source delivery confirmed."
        }
        $null=Invoke-Control @('--leave');$null=Wait-State 'offline'
    }
    $confirmedCount=@($summary.jobs|Where-Object outcome -eq 'source-native-input-confirmed').Count
    $summary.outcome=if($confirmedCount -eq $JobIds.Count){'selected-player-source-inputs-confirmed'}else{'native-gate-gaps-recorded'}
}catch{$summary.errors+=@($_.Exception.Message)}
finally{
    if($claimed -and ($mutationUncertain -or $inputUncertain)){
        $summary.errors+=@('Recovery kept read-only after an unconfirmed command or native input; inspect evidence before another mutation.')
        try{Save 'final-unconfirmed.json' (Invoke-Control @('status'))}catch{$summary.errors+=@('Readback: '+$_.Exception.Message)}
    }elseif($claimed){
        try{
            $view=Invoke-Control @('status')
            if($view.state -ne 'offline'){$null=Invoke-Control @('--leave')}
            $view=Wait-State 'offline'
            $null=Invoke-Control @('--set-speed',([double]$original.speed).ToString([Globalization.CultureInfo]::InvariantCulture))
            $null=Invoke-Control @('--set-invincible',([bool]$original.invincible).ToString().ToLowerInvariant())
            $view=Wait-State 'offline';Save 'final.json' $view
            $summary.offline=$true
            $summary.restored=$view.speed -eq $original.speed -and $view.invincible -eq $original.invincible -and !$view.practiceJob.restorationPending -and
                $view.practiceJob.effectiveJob -eq $original.practiceJob.effectiveJob -and $view.practiceJob.effectiveLevel -eq $original.practiceJob.effectiveLevel
        }catch{$summary.errors+=@('Recovery: '+$_.Exception.Message)}
    }
    Save 'summary.json' $summary
}
([pscustomobject]$summary)|Select-Object outcome,runtimeId,@{n='confirmedJobs';e={@($_.jobs|Where-Object outcome -eq 'source-native-input-confirmed').Count}},@{n='gatedJobs';e={@($_.jobs|Where-Object outcome -eq 'native-gated').job}},restored,offline,errors,evidence|ConvertTo-Json -Depth 4
if($summary.errors.Count -or !$summary.restored -or !$summary.offline){exit 1}
