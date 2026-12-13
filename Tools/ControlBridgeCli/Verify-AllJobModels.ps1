param(
    [string]$CliPath='E:/moniqi/Builds/AllJobsControl/cli/bin/ControlBridgeCli/release/ControlBridgeCli.dll',
    [int]$GamePid=52172,
    [long]$ProcessStartUtcTicks=639284583888827067,
    [ValidateRange(10,120)][int]$SecondsPerBatch=45
)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$dotnet=Join-Path $root 'Tools/vendor/dotnet-sdk10/dotnet.exe'
$evidence=Join-Path $root ('Evidence/native-online/all-jobs-'+[DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffffffZ'))
$null=New-Item -ItemType Directory -Path $evidence
$runtime='';$serial=0;$dirty=$false;$entered=$false;$claimed=$false;$original=$null;$mutationUncertain=$false
$observed=[Collections.Generic.HashSet[int]]::new()
$summary=[ordered]@{outcome='failed';runtimeId='';jobs=@();batches=@();offlineConfirmed=$false;settingsRestored=$false;errors=@();scope='Actual21job NPC ordinary source execution in four role-preserving parties; no full-kit or calibrated numeric acceptance';evidence=$evidence}
function Save($name,$value){$value|ConvertTo-Json -Depth 48|Set-Content -LiteralPath (Join-Path $evidence $name) -Encoding utf8}
function Invoke-Control([string[]]$arguments){
    $process=Get-Process -Id $GamePid
    if($process.ProcessName -ne 'ffxiv_dx11' -or $process.StartTime.ToUniversalTime().Ticks -ne $ProcessStartUtcTicks){throw 'Game process identity changed.'}
    $script:serial++;$prefix='{0:D4}' -f $script:serial
    $wire=@($arguments);if($script:runtime){$wire+=@('--expect-runtime',$script:runtime)}
    Save "$prefix.request.json" $wire
    if($arguments[0] -ne 'status'){$script:mutationUncertain=$true}
    $lines=& $dotnet $CliPath @wire 2> (Join-Path $evidence "$prefix.stderr.txt")
    $code=$LASTEXITCODE;$lines|Set-Content -LiteralPath (Join-Path $evidence "$prefix.stdout.jsonl")
    $responses=@($lines|Where-Object {$_ -match '^\s*\{'}|ForEach-Object {$_|ConvertFrom-Json})
    if(!$responses.Count){throw "No control response; inspect$prefix. Never resubmit an uncertain mutation."}
    $response=$responses[-1]
    if($script:runtime -and $response.snapshot.runtimeId -ne $script:runtime){throw 'Runtime changed; no further commands allowed.'}
    if($code -ne 0 -or !$response.ok){throw "Control request did not complete; inspect$prefix."}
    if($arguments[0] -ne 'status' -and $response.receipt.status -ne 'completed'){throw "Unconfirmed mutation$prefix; it will not be retried."}
    if($arguments[0] -ne 'status'){$script:mutationUncertain=$false}
    return $response.snapshot
}
function Wait-State([string]$expected){
    $watch=[Diagnostics.Stopwatch]::StartNew()
    do{
        $view=Invoke-Control @('status')
        $settled=$view.state -eq $expected -and !$view.busy
        if($expected -eq 'offline'){$settled=$settled -and !$view.blockReason}
        if($expected -eq 'running'){$settled=$settled -and @($view.actors|Where-Object {$_.kind -eq 'bot' -and $_.classJob -gt 0}).Count -eq 7 -and @($view.actors|Where-Object kind -eq 'enemy').Count -gt 0}
        if($settled){return $view}
        Start-Sleep -Milliseconds 200
    }while($watch.Elapsed.TotalSeconds -lt 20)
    throw "Native state did not become$expected."
}
function Wait-NativeEntry{
    $watch=[Diagnostics.Stopwatch]::StartNew()
    do{
        $script:serial++;$prefix='{0:D4}' -f $script:serial
        $lines=& $dotnet (Join-Path $root 'Tools/AnoMechReuse/integration/control-cli/bin/Release/net10.0/CnPracticeControl.dll') $GamePid $ProcessStartUtcTicks observe 10
        $code=$LASTEXITCODE;$lines|Set-Content -LiteralPath (Join-Path $evidence "$prefix.entry-observation.jsonl")
        if($code -ne 0){throw 'Native entry observation failed.'}
        $reply=@($lines|ForEach-Object {$_|ConvertFrom-Json}|Where-Object Status -eq 'executed')
        if($reply.Count -ne 1 -or $reply[0].Pid -ne $GamePid -or $reply[0].ProcessStartUtcTicks -ne $ProcessStartUtcTicks){throw 'Native observation identity changed.'}
        $native=$reply[0].Message|ConvertFrom-Json
        if($native.IsContained -or $native.Zone){throw 'Native observation still owns a world.'}
        if($native.KeepaliveReady -and !$native.KeepaliveRevoked -and !$native.StartBlockedReason){$null=Invoke-Control @('status');return}
        Start-Sleep -Seconds 2
    }while($watch.Elapsed.TotalSeconds -lt 45)
    throw 'No fresh ordinary online heartbeat permits another local entry.'
}
$batches=@(
    @('war-af1','pld-af1','whm-af1','mnk-af1','drg-af1','brd-af1','blm-af1'),
    @('drk-605','gnb-605','ast-605','nin-605','sam-605','mch-605','smn-605'),
    @('war-af1','gnb-605','sge-605','rpr-605','vpr-605','dnc-605','rdm-605'),
    @('drk-605','pld-af1','sch-af1','mnk-af1','drg-af1','brd-af1','pct-605')
)
$roles=@(0,1,2,4,5,6,7)
try{
    $original=Invoke-Control @('status');$runtime=$original.runtimeId;$summary.runtimeId=$runtime
    if($original.state -ne 'offline' -or $original.busy -or $original.blockReason){throw 'Begin outside any owned duty after native scene restoration has settled.'}
    Save 'original.json' $original
    $claimed=$true
    for($batch=0;$batch -lt $batches.Count;$batch++){
        Wait-NativeEntry
        $null=Invoke-Control @('--enter','dsr');$entered=$true;$ready=Wait-State 'ready'
        $dirty=$true;$null=Invoke-Control @('--set-player-role','3')
        $null=Invoke-Control @('--set-invincible','true');$null=Invoke-Control @('--set-speed','1')
        for($seat=0;$seat -lt $roles.Count;$seat++){$null=Invoke-Control @('--npc-preset',[string]$roles[$seat],$batches[$batch][$seat])}
        $null=Invoke-Control @('--start','P1Knights');$started=Wait-State 'running'
        $expected=@($started.actors|Where-Object kind -eq 'bot'|Select-Object classJob,name)
        if($expected.Count -ne 7){throw 'The role-preserving party did not contain seven owned bots.'}
        $watch=[Diagnostics.Stopwatch]::StartNew();$positive=[Collections.Generic.HashSet[string]]::new();$complete=$false
        do{
            $view=Invoke-Control @('status');Save "batch-$batch-last.json" $view
            if($view.state -ne 'running' -or !$view.invincible){throw 'Protected native practice is no longer active.'}
            $models=@($view.combat.jobModels|Where-Object {!$_.localPlayer})
            if(@($models|Where-Object faulted).Count){throw ('A source session faulted: '+(($models|Where-Object faulted|ForEach-Object {$_.job+':'+$_.failure}) -join ';'))}
            foreach($event in @($view.combat.events|Where-Object {$_.state -eq 'applied' -and $_.appliedDelta -gt 0 -and $_.healthBefore -gt $_.healthAfter})){
                $null=$positive.Add($event.source)
            }
            $missing=@($expected|Where-Object {$actor=$_;!$positive.Contains($actor.name) -or !@($models|Where-Object {$_.classJob -eq $actor.classJob -and $_.appliedEvents -ge 3}).Count})
            Write-Host "batch=$($batch+1)/4 elapsed=$($view.elapsed) models=$($models.Count) waiting=$($missing.name -join ',')"
            if(!$missing.Count){$complete=$true;break}
            Start-Sleep -Seconds 2
        }while($watch.Elapsed.TotalSeconds -lt $SecondsPerBatch)
        if(!$complete){throw "Batch$batch did not demonstrate repeated native HP delivery for every selected job."}
        foreach($actor in $expected){$null=$observed.Add([int]$actor.classJob)}
        $summary.batches+=@{batch=$batch;expected=$expected;models=$models;positiveSources=@($positive)}
        $null=Invoke-Control @('--leave');$null=Wait-State 'offline';$entered=$false
    }
    if($observed.Count -ne 21){throw 'Not all21standard jobs produced actual native applications.'}
    $summary.outcome='all21-source-npc-execution-observed'
}catch{$summary.errors+=@($_.Exception.Message);Write-Warning $_.Exception.Message}
finally{
    if($runtime -and $claimed -and $mutationUncertain){
        $summary.errors+=@('Recovery kept read-only because a mutation outcome is unconfirmed; inspect receipts before another command.')
        try{Save 'final-unconfirmed.json' (Invoke-Control @('status'))}catch{$summary.errors+=@('Readback: '+$_.Exception.Message)}
    }
    elseif($runtime -and $claimed){
        try{
            $view=Invoke-Control @('status')
            if($view.state -ne 'offline'){$null=Invoke-Control @('--leave');$null=Wait-State 'offline'}
            if($dirty){
                Wait-NativeEntry
                $null=Invoke-Control @('--enter','dsr');$null=Wait-State 'ready'
                foreach($role in $roles){$preset=@($original.npcPresets|Where-Object {$_.selectedRoles -contains $role});if($preset.Count -ne 1){throw 'Original preset is ambiguous.'};$null=Invoke-Control @('--npc-preset',[string]$role,$preset[0].id)}
                $null=Invoke-Control @('--set-player-role',[string]$original.playerRoleOverride)
                $null=Invoke-Control @('--set-speed',[string]$original.speed)
                $null=Invoke-Control @('--set-invincible',$original.invincible.ToString().ToLowerInvariant())
                $null=Invoke-Control @('--leave');$view=Wait-State 'offline'
                $summary.settingsRestored=$view.speed -eq $original.speed -and $view.invincible -eq $original.invincible -and $view.playerRoleOverride -eq $original.playerRoleOverride
                foreach($role in $roles){
                    $before=@($original.npcPresets|Where-Object {$_.selectedRoles -contains $role})
                    $after=@($view.npcPresets|Where-Object {$_.selectedRoles -contains $role})
                    if($before.Count -ne 1 -or $after.Count -ne 1 -or $before[0].id -ne $after[0].id){$summary.settingsRestored=$false}
                }
            }
            else{$summary.settingsRestored=$true}
            $view=Wait-State 'offline';$summary.offlineConfirmed=$true;Save 'final.json' $view
        }catch{$summary.errors+=@('Recovery: '+$_.Exception.Message)}
    }
    $summary.jobs=@($observed|Sort-Object);Save 'summary.json' $summary
}
([pscustomobject]$summary)|Select-Object outcome,runtimeId,jobs,offlineConfirmed,settingsRestored,errors,evidence|ConvertTo-Json -Depth 4
if($summary.errors.Count -or !$summary.offlineConfirmed -or !$summary.settingsRestored){exit 1}
