[CmdletBinding()]
param(
    [string]$CliPath = "$PSScriptRoot/../../Builds/FinalControlCli/bin/ControlBridgeCli/release/ControlBridgeCli.dll",
    [switch]$VerifyControlsOnly,
    [switch]$VerifyObservedConfiguration,
    [switch]$CaptureNativePresentation,
    [switch]$VerifyEnvironmentAndGauge,
    [switch]$VerifyEyeFeedback,
    [switch]$VerifyNpcRotations,
    [switch]$VerifyPeriodicCombat,
    [switch]$VerifyHealingCombat,
    [switch]$VerifyDefenseCombat,
    [switch]$VerifyHealerBarrier,
    [switch]$VerifyPracticeJob,
    [switch]$VerifyPracticeCure,
    [switch]$VerifyPracticeAdlo,
    [ValidateSet(24,28)][int]$PracticeJobId = 24,
    [string]$DotnetPath = "$PSScriptRoot/../vendor/dotnet-sdk10/dotnet.exe",
    [int]$ExpectedProcessId = 52172,
    [long]$ExpectedStartTicks = 639284583888827067,
    [ValidateSet('P1Knights','P1PureHeart','P2Thordan','P3Nidhogg','P4Eyes','P4Rescue','P5Thordan','P6Dragons','P7DragonKing')][string]$StartPhase = 'P1Knights',
    [ValidateRange(1,3600)][int]$MaxDurationSeconds = 600,
    [ValidateRange(1,60)][int]$PollSeconds = 10,
    [ValidateSet('', 'success', 'unknown-start', 'runtime-change', 'timeout', 'leave-failure', 'pid-mismatch', 'control-restore-failure')][string]$MockScenario = ''
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$evidence = Join-Path $root ('Evidence/control-v2/native-full-flow-' + [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffffffZ') + $(if($MockScenario){'-mock-'+$MockScenario}else{''}))
[IO.Directory]::CreateDirectory($evidence) | Out-Null
$script:runtime = ''
$script:serial = 0
$script:virtualSeconds = 0
$script:mockReads = 0
$script:mockRunStart = 0
$script:mockRestoreFailed = $false
$script:mock = [ordered]@{runtimeId='11111111-1111-1111-1111-111111111111';state='offline';busy=$false;dutyId='';phaseId='';elapsed=0;dutyComplete=$false;speed=1;invincible=$false;actors=@();combat=@{events=@()}}
$script:mock.generation=1
$script:mock.playerRoleOverride=-1
$script:mock.npcPresets=@(@{id='war';roleFamily='tank';selectedRoles=@(0)},@{id='pld';roleFamily='tank';selectedRoles=@(1)})
$script:last = $null
$script:uncertainMutations = [Collections.Generic.HashSet[string]]::new()
$script:roleDirty=$false;$script:presetDirty=$false;$script:originalRole=-1;$script:originalPreset=""
$applied = [Collections.Generic.HashSet[string]]::new()
$phases = [Collections.Generic.HashSet[string]]::new()
$summary = [ordered]@{controlsOnly=[bool]$VerifyControlsOnly;controlScope='role/preset readback; seven NPC actors; jump/restart phase, clock, generation, HP; no MP/recast claim';mock=[bool]$MockScenario;outcome='failed';startPhase=$StartPhase;protectedPractice=$true;numericCalibration=$false;runtimeId='';offlineConfirmed=$false;settingsRestored=$false;observedAppliedIdsLowerBound=0;phases=@();errors=@();evidence=$evidence}
function Save-Json($Path, $Value) { $Value | ConvertTo-Json -Depth 64 | Set-Content -LiteralPath $Path -Encoding utf8 }
function Assert-Process {
    if ($MockScenario) { if($MockScenario -eq 'pid-mismatch'){throw 'Process identity changed (mock).'}; return }
    $process = Get-Process -Id $ExpectedProcessId -ErrorAction Stop
    if ($process.StartTime.ToUniversalTime().Ticks -ne $ExpectedStartTicks) { throw 'Process start identity changed; no command submitted.' }
}
function Pause-Driver([int]$Seconds) { if($MockScenario){$script:virtualSeconds += $Seconds}else{Start-Sleep -Seconds $Seconds} }
function Invoke-Cli([string[]]$Arguments) {
    Assert-Process
    $script:serial++
    $prefix = Join-Path $evidence ('{0:D4}' -f $script:serial)
    $allArgs = @($Arguments)
    if ($script:runtime) { $allArgs += @('--expect-runtime', $script:runtime) }
    Save-Json "$prefix.request.json" $allArgs
    if ($MockScenario) {
        if($script:runtime -and $script:runtime -ne $script:mock.runtimeId){ throw 'Runtime changed; mock refused before submission.' }
        $code=0; $err=''; $receipt=$null; $id=[Guid]::NewGuid().ToString()
        switch ($Arguments[0]) {
            '--set-speed' {$script:mock.speed=[double]$Arguments[1]}
            '--set-invincible' {$script:mock.invincible=[bool]::Parse($Arguments[1])}
            '--set-player-role' {if($MockScenario -eq 'control-restore-failure' -and $Arguments[1] -eq '-1' -and !$script:mockRestoreFailed){$code=2;$script:mockRestoreFailed=$true}else{$script:mock.playerRoleOverride=[int]$Arguments[1]}}
            '--npc-preset' {foreach($preset in $script:mock.npcPresets){$preset.selectedRoles=@($preset.selectedRoles|Where-Object {$_ -ne 0});if($preset.id -eq $Arguments[2]){$preset.selectedRoles+=0}}}
            '--enter' {$script:mock.state='ready';$script:mock.dutyId='dsr'}
            '--start' {$script:mock.state='running';$script:mock.phaseId=$Arguments[1];if($MockScenario -eq 'unknown-start'){$code=3}}
            '--jump' {$script:mock.phaseId=$Arguments[1]}
            '--restart' {}
            '--leave' {if($MockScenario -eq 'leave-failure'){$code=2}else{$script:mock.state='offline';$script:mock.dutyId='';$script:mock.phaseId='';$script:mock.actors=@()}}
            '--receipt' {$id=$Arguments[1]}
            'status' {
                if($script:mock.state -eq 'running'){
                    $script:mockReads++;$script:mock.elapsed=($script:virtualSeconds-$script:mockRunStart)*$script:mock.speed
                    if($MockScenario -eq 'runtime-change'){$script:mock.runtimeId='22222222-2222-2222-2222-222222222222'}
                    elseif(!$VerifyControlsOnly -and $MockScenario -ne 'timeout' -and $script:mockReads -ge 2){$script:mock.dutyComplete=$true;$script:mock.phaseId='P7DragonKing'}
                }
            }
        }
        if($VerifyControlsOnly -and $Arguments[0] -in @('--start','--jump','--restart')){
            $script:mock.generation++;$script:mock.elapsed=0;$script:mockRunStart=$script:virtualSeconds
            $script:mock.actors=@(0..6|ForEach-Object {@{id="bot-$($_)-$($script:mock.generation)";kind='bot';hp=100;maxHp=100}})+@(@{id="boss-$($script:mock.generation)";kind='enemy';hp=1000000;maxHp=1000000})
        }
        if($Arguments[0] -ne 'status'){$receipt=@{commandId=$id;status=$(if($code -eq 2){'failed'}else{'completed'})};$err="commandId=$id"}
        $response=@{ok=($code -ne 2);snapshot=$script:mock;receipt=$receipt}
        $out=$response | ConvertTo-Json -Depth 64 -Compress
    } else {
        $info=[Diagnostics.ProcessStartInfo]::new()
        $info.FileName=[IO.Path]::GetFullPath($DotnetPath)
        $info.UseShellExecute=$false;$info.CreateNoWindow=$true
        $info.RedirectStandardOutput=$true;$info.RedirectStandardError=$true
        $info.ArgumentList.Add([IO.Path]::GetFullPath($CliPath))
        foreach($item in $allArgs){$info.ArgumentList.Add($item)}
        $child=[Diagnostics.Process]::Start($info)
        $stdout=$child.StandardOutput.ReadToEndAsync();$stderr=$child.StandardError.ReadToEndAsync()
        if(!$child.WaitForExit(20000)){$child.Kill();$child.WaitForExit();$code=3}else{$code=$child.ExitCode}
        $out=$stdout.GetAwaiter().GetResult();$err=$stderr.GetAwaiter().GetResult();$child.Dispose()
    }
    $out | Set-Content -LiteralPath "$prefix.stdout.jsonl" -Encoding utf8
    $err | Set-Content -LiteralPath "$prefix.stderr.txt" -Encoding utf8
    $responses=@($out -split '\r?\n' | Where-Object {$_ -match '^\s*\{'} | ForEach-Object {$_ | ConvertFrom-Json})
    Save-Json "$prefix.result.json" @{exitCode=$code;responses=$responses}
    if(!$responses.Count){throw "No JSON response: $prefix"}
    $response=$responses[-1]
    if($script:runtime -and $response.snapshot.runtimeId -ne $script:runtime){throw 'Runtime identity changed; no further commands permitted.'}
    $script:last=$response.snapshot
    return @{code=$code;response=$response;stderr=$err}
}
function Get-Snapshot {
    $result=Invoke-Cli @('status')
    if($result.code -ne 0 -or !$result.response.ok){throw 'Status failed.'}
    return $result.response.snapshot
}
function Invoke-Once {
    param([string[]]$Arguments,[switch]$PassThru)
    $key=$Arguments -join '|'
    if($script:uncertainMutations.Contains($key)){throw "Uncertain mutation cannot be resubmitted: $key"}
    try{$result=Invoke-Cli $Arguments}catch{[void]$script:uncertainMutations.Add($key);throw}
    $match=[regex]::Match($result.stderr,'commandId=([0-9a-fA-F-]{36})')
    if(!$match.Success){[void]$script:uncertainMutations.Add($key);throw 'Mutation has no command identity; outcome cannot be assumed.'}
    $id=$match.Groups[1].Value
    for($attempt=0;$attempt -lt 6;$attempt++){
        $receipt=$result.response.receipt
        if($receipt -and $receipt.commandId -eq $id -and $receipt.status -eq 'completed' -and $result.code -eq 0){if($PassThru){return $receipt};return}
        if($receipt -and $receipt.commandId -eq $id -and $receipt.status -in @('failed','rejected','cancelled')){throw "Command $id ended $($receipt.status)."}
        Pause-Driver 1
        try{$result=Invoke-Cli @('--receipt',$id)}catch{[void]$script:uncertainMutations.Add($key);throw}
        if($result.response.receipt -and $result.response.receipt.commandId -ne $id){[void]$script:uncertainMutations.Add($key);throw 'Receipt identity mismatch.'}
    }
    [void]$script:uncertainMutations.Add($key)
    throw "Command $id remains unknown; never resent."
}
function Is-Offline($Snapshot) {
    return ($Snapshot.state -eq 'offline' -and !$Snapshot.busy -and !$Snapshot.dutyId -and @($Snapshot.actors | Where-Object {$_.kind -in @('bot','enemy')}).Count -eq 0)
}
function Save-Step([string]$Name,$Snapshot) { Save-Json (Join-Path $evidence ($Name+'.json')) $Snapshot }
function Restore-ControlFields {
    if($script:roleDirty){
        Invoke-Once @('--set-player-role',[string]$script:originalRole)
        $read=Get-Snapshot;Save-Step 'role-restored' $read
        if($read.playerRoleOverride -ne $script:originalRole){throw 'Player-role restoration readback failed.'}
        $script:roleDirty=$false
    }
    if($script:presetDirty){
        Invoke-Once @('--npc-preset','0',$script:originalPreset)
        $read=Get-Snapshot;Save-Step 'preset-restored' $read
        if(!@($read.npcPresets|Where-Object {$_.id -eq $script:originalPreset -and $_.selectedRoles -contains 0}).Count){throw 'NPC preset restoration readback failed.'}
        $script:presetDirty=$false
    }
}
function Wait-Actors([string]$Phase) {
    for($i=0;$i -lt 20;$i++){
        $read=Get-Snapshot
        if($read.state -eq 'running' -and !$read.busy -and $read.phaseId -eq $Phase -and
            @($read.actors|Where-Object {$_.kind -eq 'bot' -and $_.maxHp -gt 0 -and $_.hp -gt 0}).Count -eq 7 -and
            @($read.actors|Where-Object {$_.kind -eq 'enemy' -and $_.maxHp -gt 0}).Count -gt 0){return $read}
        Pause-Driver 1
    }
    throw "Seven native NPC actors were not ready in $Phase."
}
function Check-Reset([string]$Name,$Before,$After) {
    Save-Step $Name $After
    if($After.phaseId -ne 'P7DragonKing' -or $After.generation -le $Before.generation -or $After.elapsed -ge $Before.elapsed){throw "$Name did not reset phase/clock/generation."}
    $enemies=@($After.actors|Where-Object {$_.kind -eq 'enemy'})
    if(!$enemies.Count -or @($enemies|Where-Object {$_.hp -ne $_.maxHp -or $_.maxHp -le 0}).Count){throw "$Name did not expose full enemy HP on fresh actor readback."}
}
function Wait-Clock($Snapshot) {
    $read=$Snapshot
    for($i=0;$i -lt 20 -and $read.elapsed -lt 1.5;$i++){Pause-Driver 1;$read=Get-Snapshot}
    if($read.elapsed -lt 1.5){throw 'Scenario clock did not advance before reset verification.'}
    return $read
}
function Verify-Controls {
    $ready=Get-Snapshot;Save-Step 'control-ready' $ready
    if($ready.state -ne 'ready' -or $ready.busy){throw 'Controls require ready state.'}
    $script:originalRole=[int]$ready.playerRoleOverride
    $selected=@($ready.npcPresets|Where-Object {$_.selectedRoles -contains 0})
    if($selected.Count -ne 1){throw 'Cannot identify unique original role-0 preset.'}
    $script:originalPreset=$selected[0].id
    $alternative=@($ready.npcPresets|Where-Object {$_.roleFamily -eq $selected[0].roleFamily -and $_.id -ne $script:originalPreset})
    if(!$alternative.Count){throw 'No alternate standard preset in the same role family.'}
    $script:roleDirty=$true
    Invoke-Once @('--set-player-role','0')
    $read=Get-Snapshot;Save-Step 'role-zero' $read
    if($read.playerRoleOverride -ne 0){throw 'Role selection did not read back.'}
    Restore-ControlFields
    $script:presetDirty=$true
    Invoke-Once @('--npc-preset','0',$alternative[0].id)
    $read=Get-Snapshot;Save-Step 'preset-alternative' $read
    if(!@($read.npcPresets|Where-Object {$_.id -eq $alternative[0].id -and $_.selectedRoles -contains 0}).Count){throw 'Preset selection did not read back.'}
    Restore-ControlFields
    Invoke-Once @('--start','P1Knights')
    $started=Wait-Actors 'P1Knights';Save-Step 'p1-native-actors' $started
    if(!$MockScenario){
        $knights=@($started.actors|Where-Object {$_.kind -eq 'enemy' -and $_.maxHp -eq 3337516})
        if($knights.Count -ne 2){throw 'Both P1 knights must expose the source-derived 3337516 maximum HP.'}
    }
    $before=Wait-Clock $started;Save-Step 'before-jump' $before
    Invoke-Once @('--jump','P7DragonKing')
    $jumped=Wait-Actors 'P7DragonKing';Check-Reset 'jump-p7' $before $jumped
    $before=Wait-Clock $jumped;Save-Step 'before-restart' $before
    Invoke-Once @('--restart')
    $restarted=Wait-Actors 'P7DragonKing';Check-Reset 'restart-p7' $before $restarted
    $summary.outcome='controls-verified'
}
function Verify-ObservedConfiguration {
    $expected=[ordered]@{P2Thordan=@(7439000);P3Nidhogg=@(6449440);P5Thordan=@(5821796);P6Dragons=@(4535368,4535368);P7DragonKing=@(12178508)}
    foreach($phase in $expected.Keys){
        Invoke-Once @('--start',$phase)
        $read=Wait-Actors $phase;Save-Step ('observed-hp-'+$phase) $read
        $values=@($read.actors|Where-Object {$_.kind -eq 'enemy'}|ForEach-Object {[long]$_.maxHp})
        foreach($maximum in @($expected[$phase]|Select-Object -Unique)){
            $required=@($expected[$phase]|Where-Object {$_ -eq $maximum}).Count
            if(@($values|Where-Object {$_ -eq $maximum}).Count -lt $required){throw "Observed HP configuration was not present in $phase."}
        }
        [void]$phases.Add($phase)
        Write-Host "observed configuration phase=$phase maxHP=$($values -join ',')"
    }
    $before=Wait-Clock $read
    Invoke-Once @('--restart')
    $restarted=Wait-Actors 'P7DragonKing';Check-Reset 'observed-hp-restart' $before $restarted
    Invoke-Once @('--jump','P2Thordan')
    $read=Wait-Actors 'P2Thordan';Save-Step 'eye-window-start' $read
    Invoke-Once @('--set-speed','3')
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $slowed=$false
    while($read.elapsed -lt 114){
        if($watch.Elapsed.TotalSeconds -gt 80){throw 'Eye presentation window did not complete within bound.'}
        Pause-Driver $(if($CaptureNativePresentation -and $read.elapsed -gt 95){1}else{3});$read=Get-Snapshot
        if($read.phaseId -ne 'P2Thordan' -or $read.state -ne 'running'){throw 'Eye presentation lost the expected run.'}
        Save-Step ('eye-window-'+$script:serial) $read
        if($CaptureNativePresentation -and $read.elapsed -ge 98){
            if(!$slowed){Invoke-Once @('--set-speed','1');$slowed=$true}
            Assert-Process
            $observation=& $DotnetPath (Join-Path $root 'Tools/AnoMechReuse/integration/control-cli/bin/Release/net10.0/CnPracticeControl.dll') $ExpectedProcessId $ExpectedStartTicks observe 10
            if($LASTEXITCODE -ne 0){throw 'Read-only native presentation observation failed.'}
            $observation|Set-Content (Join-Path $evidence ('native-presentation-'+$script:serial+'.jsonl')) -Encoding utf8
        }
        Write-Host "eye presentation observation elapsed=$($read.elapsed)"
    }
    $summary.controlScope='Observed HP spawn/restart/jump and scheduled eye presentation; native log readback and pixels require separate evaluation.'
    $summary.outcome='observed-configuration-verified'
}
function Read-NativeObservation([string]$Name) {
    Assert-Process
    $lines=& $DotnetPath (Join-Path $root 'Tools/AnoMechReuse/integration/control-cli/bin/Release/net10.0/CnPracticeControl.dll') $ExpectedProcessId $ExpectedStartTicks observe 10
    $lines|Set-Content (Join-Path $evidence ($Name+'.jsonl')) -Encoding utf8
    if($LASTEXITCODE -ne 0){throw 'Native environment readback failed.'}
    $terminal=@($lines|ForEach-Object {$_|ConvertFrom-Json}|Where-Object Status -eq 'executed')
    if($terminal.Count -ne 1 -or $terminal[0].Pid -ne $ExpectedProcessId -or $terminal[0].ProcessStartUtcTicks -ne $ExpectedStartTicks){throw 'Native readback process identity mismatch.'}
    $view=$terminal[0].Message|ConvertFrom-Json
    Save-Step $Name $view
    return $view
}
function Verify-EnvironmentAndGauge {
    $summary.controlScope='Reference phase weather/director cues, actual arena-model states and native LB display; no original numeric or pixel acceptance.'
    foreach($case in @(@('P1Knights',2,6),@('P2Thordan',45,4),@('P3Nidhogg',3,6),@('P4Eyes',3,4),@('P5Thordan',46,4),@('P6Dragons',3,4),@('P1Knights',2,4))){
        $phase=[string]$case[0]
        Invoke-Once @('--start',$phase)
        $started=Wait-Actors $phase;Save-Step ('environment-start-'+$script:serial) $started
        Pause-Driver ([int]$case[2])
        $read=Get-Snapshot;Save-Step ('environment-state-'+$script:serial) $read
        $native=Read-NativeObservation ('environment-native-'+$script:serial)
        if($native.SceneLoad.Weather.Current -ne [int]$case[1] -or $native.SceneLoad.Weather.ActiveEnvironment -ne [int]$case[1]){throw "Reference weather did not persist in $phase."}
        if(!$read.limitBreak -or !$read.limitBreak.generationEnabled -or $read.limitBreak.sourceKind -ne 'reference' -or $read.limitBreak.currentUnits -le 0){throw "Reference LB did not advance in $phase."}
        $display=$native.LimitBreak.NativeClientDisplay
        if(!$display -or $display.BarCount -ne 3 -or $display.BarUnits -ne 10000 -or $display.CurrentUnits -lt $read.limitBreak.currentUnits -or $display.CurrentUnits -gt $read.limitBreak.currentUnits+220){throw "Native LB display is inconsistent in $phase."}
        [void]$phases.Add($phase)
        Write-Host "phase=$phase weather=$($native.SceneLoad.Weather.Current) localLB=$($read.limitBreak.currentUnits) nativeLB=$($display.CurrentUnits)"
    }
    $summary.outcome='environment-and-gauge-readback-verified'
}
function Assert-EyePreset($View) {
    $left=@($View.actors|Where-Object {$_.kind -eq 'enemy' -and $_.maxHp -eq 3979000})
    $right=@($View.actors|Where-Object {$_.kind -eq 'enemy' -and $_.maxHp -eq 4860608})
    if($left.Count -ne 1 -or $right.Count -ne 1 -or $left[0].hp -ne 3979000 -or $right[0].hp -ne 2430304 -or
        [Math]::Abs($left[0].x-10) -gt .1 -or [Math]::Abs($right[0].x+10) -gt .1){throw 'Eye maximum/initial HP or east/west positions did not match the sourced preset.'}
}
function Verify-NpcRotations {
    $summary.startPhase='P1Knights'
    $summary.controlScope='Source-reviewed NPC direct combos and independent BRD lanes through actual native HP settlement; protected P1 only, no complete job or full-duty acceptance.'
    $expected=@{'19'=@(9,15,3539);'21'=@(31,37,42);'22'=@(75,78,25771,3554,36952,16479);'23'=@(16495,110)}
    Invoke-Once @('--start','P1Knights')
    $started=Wait-Actors 'P1Knights';Save-Step 'npc-initial' $started
    $jobs=@{}
    foreach($actor in @($started.actors|Where-Object {$_.kind -eq 'bot'})) {
        if($jobs.ContainsKey($actor.name)){throw 'NPC display names are ambiguous for event attribution.'}
        $jobs[$actor.name]=[int]$actor.classJob
    }
    foreach($job in $expected.Keys){if($jobs.Values -notcontains [int]$job){throw "Required NPC job $job is absent."}}
    $events=@{};$seen=[Collections.Generic.HashSet[string]]::new();$watch=[Diagnostics.Stopwatch]::StartNew()
    while($watch.Elapsed.TotalSeconds -lt [Math]::Min(120,$MaxDurationSeconds)) {
        $read=Get-Snapshot;Save-Step ('npc-state-'+$script:serial) $read
        if($read.phaseId -ne 'P1Knights'){throw 'P1 ended before the bounded NPC verification completed.'}
        foreach($event in @($read.combat.events|Where-Object {$_.state -eq 'applied'})) {
            if(!$jobs.ContainsKey($event.source)){continue}
            if($event.appliedDelta -le 0 -or [long]$event.healthBefore-[long]$event.healthAfter -ne [long]$event.appliedDelta){throw 'NPC event did not retain an actual positive HP damage delta.'}
            $events[$event.executionId]=$event
            [void]$applied.Add($event.executionId)
            [void]$seen.Add("$($jobs[$event.source]):$($event.actionId)")
        }
        $missing=@(foreach($job in $expected.Keys){foreach($action in $expected[$job]){if(!$seen.Contains("${job}:$action")){"${job}:$action"}}})
        Write-Host "NPC phase=$($read.phaseId) elapsed=$($read.elapsed) actualApplications=$($events.Count) missing=$($missing -join ',')"
        if(!$missing.Count){break}
        Pause-Driver 2
    }
    Save-Json (Join-Path $evidence 'npc-applications.json') @($events.Values)
    Save-Json (Join-Path $evidence 'npc-action-coverage.json') @{expected=$expected;seen=@($seen);missing=$missing}
    if($missing.Count){throw "NPC action coverage incomplete: $($missing -join ',')"}
    $native=Read-NativeObservation 'npc-final-native'
    if($native.Status -notin @('Running','Failed') -or $native.Paused -or !$native.IsContained -or !$read.invincible -or $read.state -ne 'running'){
        throw 'Independent native observation did not retain the active unpaused protected practice world.'
    }
    [void]$phases.Add('P1Knights')
    $summary.outcome='npc-direct-rotations-readback-verified'
}
function Verify-PracticeJob {
    $summary.startPhase='P1Knights'
    $summary.controlScope='Ready-state local WHM/SCH90 benchmark job/level/gauge override, real native basic-heal input, exact MP settlement and owned response, followed by automatic original-job restoration; no account unlock, complete job, appearance or hotbar acceptance.'
    $ready=Get-Snapshot;Save-Step 'practice-job-ready' $ready
    if(!@($ready.practiceJob.supportedJobs|Where-Object {$_.jobId -eq $PracticeJobId -and $_.available}).Count){throw 'The requested native healer90 override is unavailable; inspect its actual backend reason.'}
    Invoke-Once @('--practice-job',([string]$PracticeJobId))
    $selected=Get-Snapshot;Save-Step 'practice-job-selected' $selected
    if($selected.practiceJob.selectedJob -ne $PracticeJobId -or $selected.practiceJob.effectiveJob -ne $PracticeJobId -or $selected.practiceJob.effectiveLevel -ne 90 -or !$selected.practiceJob.restorationPending){throw 'Practice job identity did not read back.'}
    $native=Read-NativeObservation 'practice-job-selected-native'
    if(!$native.PracticeJob.NativeProfileConfirmed -or $native.PracticeJob.NativePlayerStateJob -ne $PracticeJobId -or $native.PracticeJob.NativeGaugeJob -ne $PracticeJobId){throw 'Native player-state/gauge/benchmark confirmation failed.'}
    Invoke-Once @('--start','P1Knights')
    $started=Wait-Actors 'P1Knights';Save-Step 'practice-job-started' $started
    if(@($started.actors|Where-Object {$_.kind -eq 'player' -and $_.classJob -eq $PracticeJobId}).Count -ne 1){throw 'The roster did not use the selected practice job.'}
    if($VerifyPracticeCure){Verify-PracticeCure;return}
    if($VerifyPracticeAdlo){Verify-PracticeAdloquium;return}
    $inputReceipt=Invoke-Once -Arguments @('--validate-practice-action') -PassThru
    $inputRequest=$inputReceipt.message|ConvertFrom-Json
    Save-Json (Join-Path $evidence 'practice-job-input.json') $inputRequest
    $expectedAction=if($PracticeJobId -eq 24){135}else{190}
    $expectedCost=if($PracticeJobId -eq 24){1000}else{400}
    if(!$inputRequest.NativeRequestAccepted -or $inputRequest.ActionId -ne $expectedAction -or $inputRequest.SequenceBefore -eq $inputRequest.SequenceAfter){throw 'Fixed healer input admission mismatch.'}
    $watch=[Diagnostics.Stopwatch]::StartNew();$matched=@()
    while($watch.Elapsed.TotalSeconds -lt [Math]::Min(25,$MaxDurationSeconds)) {
        $read=Get-Snapshot;Save-Step ('practice-job-action-'+$script:serial) $read
        if($read.phaseId -ne 'P1Knights' -or $read.practiceJob.effectiveJob -ne $PracticeJobId){throw 'Practice job ownership changed while observing the actual cast.'}
        $matched=@($read.combat.events|Where-Object {$_.actionId -eq $expectedAction -and $_.source -eq '玩家' -and $_.state -eq 'applied'})
        if($matched.Count){break}
        Pause-Driver 1
    }
    Save-Json (Join-Path $evidence 'practice-job-player-responses.json') $matched
    if($matched.Count -ne 1){throw 'The fixed native healer cast did not produce exactly one confirmed owned response.'}
    foreach($event in $matched){if([long]$event.healthAfter-[long]$event.healthBefore -ne [long]$event.appliedDelta){throw 'Player practice heal HP readback differs from its bounded delta.'};[void]$applied.Add($event.executionId)}
    $resolved=Read-NativeObservation 'practice-job-resolved-native'
    if(!$resolved.PracticeJob.NativeProfileConfirmed){throw 'Native practice job confirmation was lost after resolution.'}
    $mana=@($resolved.CombatSettlement.PlayerManaSettlement|Where-Object {$_.SourceSequence -eq $inputRequest.SequenceAfter -and $_.ActionId -eq $expectedAction})
    $telemetry=@($resolved.CombatSettlement.PlayerInputSettlement|Where-Object {$_.SourceSequence -eq $inputRequest.SequenceAfter -and $_.ActionId -eq $expectedAction})
    $before=@($telemetry|Where-Object Stage -eq beforeHandlers);$after=@($telemetry|Where-Object Stage -eq afterHandlers)
    if($mana.Count -ne 1 -or $before.Count -ne 1 -or $after.Count -ne 1 -or $mana[0].Result.State -ne 'applied' -or
        $mana[0].NativeBaselineCost -ne $expectedCost -or $mana[0].NativeContextualCost -ne $expectedCost -or
        $before[0].Mana -ne $mana[0].Result.Before -or $after[0].Mana -ne $mana[0].Result.After -or
        [long]$before[0].Mana-[long]$after[0].Mana -ne $expectedCost){throw 'Exact healer MP settlement and native pre/post handler readback mismatch.'}
    Save-Json (Join-Path $evidence 'practice-job-mana-result.json') @{jobId=$PracticeJobId;actionId=$expectedAction;expectedCost=$expectedCost;mana=$mana;telemetry=$telemetry;positiveInjuredTargetHealingVerified=$false}
    [void]$phases.Add('P1Knights');$summary.outcome='practice-job-input-readback-verified'
}
function Verify-PracticeAdloquium {
    $summary.controlScope='Two actual native SCH90 Adlo inputs on an owned WAR: ordinary cast completion, exact900 MP debit and paired native barrier on first; existing-barrier refusal without extra debit or barrier overwrite on second. Reference numeric benchmark; no critical/ET/full-job acceptance.'
    $firstReceipt=Invoke-Once -Arguments @('--validate-practice-adlo') -PassThru
    $first=$firstReceipt.message|ConvertFrom-Json;Save-Json (Join-Path $evidence 'adlo-first-input.json') $first
    if(!$first.NativeRequestAccepted -or !$first.CastStarted -or $first.CastActionId -ne 185 -or $first.SequenceBefore -eq $first.SequenceAfter -or
        $first.NativeBaselineCost -ne 900 -or $first.NativeContextualCost -ne 900){throw 'Native Adlo input, cast or MP quote did not match.'}
    $watch=[Diagnostics.Stopwatch]::StartNew();$native=$null;$paired=@()
    while($watch.Elapsed.TotalSeconds -lt 20){
        $native=Read-NativeObservation ('adlo-first-native-'+$script:serial)
        $paired=@($native.CombatSettlement.Adloquium|Where-Object SourceSequence -eq $first.SequenceAfter)
        if($paired.Count){break};Pause-Driver 1
    }
    if($paired.Count -ne 1 -or !$paired[0].Result.Applied -or $paired[0].Result.Healing.State -ne 'applied' -or
        $paired[0].Result.Healing.SourceEntityId -ne $first.SourceEntityId -or $paired[0].Result.Healing.TargetEntityId -ne $first.TargetEntityId -or
        $paired[0].Result.Healing.NominalAmount -ne 6401 -or $paired[0].Result.Barrier.State -ne 'registered'){throw 'The normal cast did not confirm one paired healing/barrier result.'}
    $mana=@($native.CombatSettlement.PlayerManaSettlement|Where-Object {$_.ActionId -eq 185 -and $_.SourceSequence -eq $first.SequenceAfter})
    $phasesNative=@($native.CombatSettlement.PlayerInputSettlement|Where-Object {$_.ActionId -eq 185 -and $_.SourceSequence -eq $first.SequenceAfter})
    $before=@($phasesNative|Where-Object Stage -eq beforeHandlers);$after=@($phasesNative|Where-Object Stage -eq afterHandlers)
    if($mana.Count -ne 1 -or $mana[0].Result.State -ne 'applied' -or $mana[0].Result.Cost -ne 900 -or
        $before.Count -ne 1 -or $after.Count -ne 1 -or [long]$before[0].Mana-[long]$after[0].Mana -ne 900 -or
        $before[0].Mana -ne $mana[0].Result.Before -or $after[0].Mana -ne $mana[0].Result.After){throw 'Exact normal-input Adlo MP debit did not read back.'}
    $shield=@($native.CombatSettlement.ExactShields|Where-Object {$_.TargetEntityId -eq $first.TargetEntityId -and $_.StatusId -eq 297})
    $status=@($native.CombatSettlement.NativePeriodicStatuses|Where-Object EntityId -eq $first.TargetEntityId)
    if($shield.Count -ne 1 -or $shield[0].SourceEntityId -ne $first.SourceEntityId -or $shield[0].RemainingHp -ne 11521 -or
        $status.Count -ne 1 -or @($status[0].Statuses|Where-Object {$_.StatusId -eq 297 -and $_.SourceEntityId -eq $first.SourceEntityId}).Count -ne 1 -or
        $status[0].ShieldPercent -ne [Math]::Floor(11521*100/$status[0].MaxHealth)){throw 'Normal-input sourced status297 or exact native HUD did not match.'}
    Save-Json (Join-Path $evidence 'adlo-first-resolved.json') @{input=$first;paired=$paired;mana=$mana;telemetry=$phasesNative;shield=$shield;status=$status}
    $earlierIds=@($native.CombatSettlement.LastResults|ForEach-Object ExecutionId)
    Pause-Driver 2
    $attackWatch=[Diagnostics.Stopwatch]::StartNew();$newAttacks=@()
    while($attackWatch.Elapsed.TotalSeconds -lt 8){
        $continued=Read-NativeObservation ('adlo-shielded-npc-'+$script:serial)
        $newAttacks=@($continued.CombatSettlement.LastResults|Where-Object {$_.SourceEntityId -eq $first.TargetEntityId -and $_.State -eq 'applied' -and $_.ExecutionId -notin $earlierIds})
        if($newAttacks.Count){break};Pause-Driver 1
    }
    if(!$newAttacks.Count){throw 'The shielded WAR did not continue its original ordinary attack flow.'}
    Save-Json (Join-Path $evidence 'adlo-shielded-npc-continuity.json') $newAttacks
    $secondReceipt=Invoke-Once -Arguments @('--validate-practice-adlo') -PassThru
    $second=$secondReceipt.message|ConvertFrom-Json;Save-Json (Join-Path $evidence 'adlo-second-input.json') $second
    if(!$second.NativeRequestAccepted -or $second.SequenceBefore -eq $second.SequenceAfter -or $second.TargetEntityId -ne $first.TargetEntityId){throw 'The bounded second Adlo input did not target the same owned recipient.'}
    $watch.Restart();$secondTelemetry=@()
    while($watch.Elapsed.TotalSeconds -lt 20){
        $native=Read-NativeObservation ('adlo-second-native-'+$script:serial)
        $secondTelemetry=@($native.CombatSettlement.PlayerInputSettlement|Where-Object {$_.ActionId -eq 185 -and $_.SourceSequence -eq $second.SequenceAfter})
        if(@($secondTelemetry|Where-Object Stage -eq afterHandlers).Count){break};Pause-Driver 1
    }
    $before=@($secondTelemetry|Where-Object Stage -eq beforeHandlers);$after=@($secondTelemetry|Where-Object Stage -eq afterHandlers)
    $secondMana=@($native.CombatSettlement.PlayerManaSettlement|Where-Object {$_.ActionId -eq 185 -and $_.SourceSequence -eq $second.SequenceAfter})
    $remaining=@($native.CombatSettlement.ExactShields|Where-Object {$_.TargetEntityId -eq $first.TargetEntityId -and $_.StatusId -eq 297})
    $responses=@($native.CombatSettlement.Adloquium)
    $refused=@($native.CombatSettlement.LastResults|Where-Object {$_.ActionId -eq 185 -and $_.State -eq 'unsupported' -and $_.Reason -like '*replacement rule*'})
    if($before.Count -ne 1 -or $after.Count -ne 1 -or $before[0].Mana -ne $after[0].Mana -or $secondMana.Count -ne 0 -or
        $remaining.Count -ne 1 -or $remaining[0].RemainingHp -ne 11521 -or $remaining[0].Expiry -ne $shield[0].Expiry -or
        $responses.Count -ne 1 -or $refused.Count -ne 1){throw 'Existing-shield refusal changed MP, replayed healing or replaced/refreshed the original shield.'}
    Save-Json (Join-Path $evidence 'adlo-second-refused.json') @{input=$second;telemetry=$secondTelemetry;mana=$secondMana;remaining=$remaining;refused=$refused;pairedCount=$responses.Count}
    [void]$phases.Add('P1Knights');$summary.outcome='practice-adlo-input-cast-mana-barrier-verified'
}
function Verify-PracticeCure {
    $summary.controlScope='At most24 actual native Cure120 inputs, followed by one CureII135 only after naturally observed native Freecure155, then one normal CureII after consumption; raw MP/cost/status telemetry, no forced random result, no arbitrary action ID, automatic original-job restoration.'
    $attempts=[Collections.Generic.List[object]]::new();$watch=[Diagnostics.Stopwatch]::StartNew();$freecure=$false;$cureII=$false;$normalCureII=$false
    for($attempt=1;$attempt -le 26;$attempt++) {
        if($watch.Elapsed.TotalSeconds -ge [Math]::Min(180,$MaxDurationSeconds)){break}
        $ready=Get-Snapshot
        if($ready.state -ne 'running' -or $ready.phaseId -ne 'P1Knights' -or $ready.practiceJob.effectiveJob -ne 24){throw 'Bounded Cure probe lost owned running WHM90.'}
        if($ready.capabilities -notcontains 'command.validatePracticeCure'){break}
        $receipt=Invoke-Once -Arguments @('--validate-practice-cure') -PassThru
        $request=$receipt.message|ConvertFrom-Json
        Save-Json (Join-Path $evidence ('practice-cure-input-'+$attempt+'.json')) $request
        if(!$request.NativeRequestAccepted -or $request.SequenceAfter -eq $request.SequenceBefore){throw 'Native Cure input was not accepted; no replay will be attempted.'}
        if($request.ActionId -notin @(120,135) -or $request.ProbeStage -notin @('cure','freecure-cureII','normal-cureII')){throw 'Fixed Cure probe action/stage admission mismatch.'}
        switch($request.ProbeStage){
            'cure' {if($request.ActionId -ne 120 -or $request.NativeBaselineCost -ne 400 -or $request.NativeContextualCost -ne 400){throw 'Native Cure cost readback differs from the fixed WHM90 probe.'}}
            'freecure-cureII' {if($cureII -or $request.ActionId -ne 135 -or $request.FreecureSecondsBefore -le 0 -or $request.NativeBaselineCost -ne 1000 -or $request.NativeContextualCost -ne 0){throw 'Native Freecure CureII did not retain1000 baseline and0 contextual cost.'}}
            'normal-cureII' {if(!$cureII -or $request.ActionId -ne 135 -or $request.FreecureSecondsBefore -gt 0 -or $request.NativeBaselineCost -ne 1000 -or $request.NativeContextualCost -ne 1000){throw 'Normal CureII requires observed prior proc consumption and native1000 cost.'}}
        }
        $resolved=$null;$records=@();$events=@();$mana=@()
        for($poll=0;$poll -lt 10;$poll++) {
            Pause-Driver 1
            $read=Get-Snapshot;Save-Step ('practice-cure-state-'+$script:serial) $read
            if($read.phaseId -ne 'P1Knights' -or $read.practiceJob.effectiveJob -ne 24){throw 'Practice Cure run identity changed.'}
            $native=Read-NativeObservation ('practice-cure-native-'+$attempt+'-'+$poll)
            $records=@($native.CombatSettlement.PlayerInputSettlement|Where-Object {$_.SourceSequence -eq $request.SequenceAfter -and $_.ActionId -eq $request.ActionId})
            $mana=@($native.CombatSettlement.PlayerManaSettlement|Where-Object {$_.SourceSequence -eq $request.SequenceAfter -and $_.ActionId -eq $request.ActionId})
            $resolved=@($records|Where-Object {$_.Stage -eq 'afterHandlers'})
            $events=@($read.combat.events|Where-Object {$_.actionId -eq $request.ActionId -and $_.source -eq '玩家' -and $_.state -eq 'applied' -and !$applied.Contains($_.executionId)})
            if($resolved.Count -and $events.Count -and $mana.Count){break}
        }
        $row=@{request=$request;telemetry=$records;manaSettlement=$mana;events=$events;resolved=($resolved.Count -gt 0)}
        $attempts.Add($row);Save-Json (Join-Path $evidence 'practice-cure-observations.json') @($attempts)
        if(!$resolved.Count -or !$events.Count){throw 'Cure native resolution or actual shared response was not observed; the result remains incomplete.'}
        $beforeHandlers=@($records|Where-Object {$_.Stage -eq 'beforeHandlers'})
        if($mana.Count -ne 1 -or $beforeHandlers.Count -ne 1 -or $resolved.Count -ne 1){throw 'Expected exactly one sequence-matched mana settlement and before/after handler observation.'}
        $settlement=$mana[0];$mp=$settlement.Result
        if($mp.State -ne 'applied' -or $null -eq $mp.After -or
            $settlement.NativeBaselineCost -ne $request.NativeBaselineCost -or $settlement.NativeContextualCost -ne $request.NativeContextualCost -or
            $mp.Cost -ne $request.NativeContextualCost -or [long]$mp.Before-[long]$mp.After -ne [long]$request.NativeContextualCost -or
            $beforeHandlers[0].Mana -ne $mp.Before -or $resolved[0].Mana -ne $mp.After -or
            [bool]$mp.WriteStarted -ne ($request.NativeContextualCost -gt 0)){throw 'Exact intra-frame mana spending/native quote/zero-cost no-write telemetry mismatch.'}
        foreach($event in $events){if([long]$event.healthAfter-[long]$event.healthBefore -ne [long]$event.appliedDelta){throw 'Cure response HP delta mismatch.'};[void]$applied.Add($event.executionId)}
        if(@($resolved[0].NativeFreecure).Count -gt 0){$freecure=$true}
        if($request.ProbeStage -eq 'freecure-cureII'){
            if(@($resolved[0].NativeFreecure).Count -gt 0 -or $resolved[0].SimulatedFreecure){throw 'Freecure was not consumed after CureII.'}
            $cureII=$true
        }
        if($request.ProbeStage -eq 'normal-cureII'){$normalCureII=$true;break}
        Pause-Driver 2
    }
    if(!$attempts.Count){throw 'The bounded Cure validation produced no accepted input or mana observation.'}
    Save-Json (Join-Path $evidence 'practice-cure-result.json') @{actualInputs=$attempts.Count;naturalFreecureObserved=$freecure;cureIIResolved=$cureII;normalCureIIResolved=$normalCureII;exactManaSettlementVerified=$true;skillComplete=$false;scope='Each input requires a matching applied mana settlement and exact intra-frame pre/post handler delta equal to the frozen native contextual quote. Zero-cost requires no MP write; passive regeneration outside the frame is separate. Full skill/visual acceptance remains separate.'}
    [void]$phases.Add('P1Knights')
    $summary.outcome=if($cureII -and $normalCureII){'practice-cure-natural-proc-observed'}else{'practice-cure-proc-inconclusive'}
}
function Verify-HealerBarrier {
    $summary.startPhase='P1Knights';$summary.protectedPractice=$false
    $summary.controlScope='Fixed source-backed SCH Adlo healing/barrier component, nominal overheal, source-owned native status297, exact HUD and two synthetic incoming pulses; no complete skill input or original DSR calibration.'
    $ready=Get-Snapshot
    $script:originalRole=[int]$ready.playerRoleOverride;$script:roleDirty=$true
    Invoke-Once @('--set-player-role','7')
    Invoke-Once @('--start','P1Knights')
    $started=Wait-Actors 'P1Knights';Save-Step 'barrier-initial' $started
    if($started.invincible -or @($started.actors|Where-Object {$_.kind -eq 'bot' -and $_.classJob -eq 28}).Count -ne 1){throw 'Healer barrier fixture requires one owned SCH in unprotected P1.'}
    Invoke-Once @('--validate-healer-barrier')
    $native=Read-NativeObservation 'healer-barrier-native'
    $probe=$native.CombatSettlement.HealingValidation
    Save-Json (Join-Path $evidence 'healer-barrier-fixture.json') $probe
    if(!$probe -or !$probe.Source.StartsWith('SYNTHETIC controlled healing validation') -or !$probe.ComponentOnly -or $probe.OriginalDsrDamageCalibrated -or
        $probe.RuleProfile -ne 'cn-2026.10.06-healer-barriers-v1' -or $probe.Healing.State -ne 'applied' -or $probe.Healing.AppliedDelta -ne 0 -or
        $probe.Healing.NominalAmount -le 0 -or $probe.BarrierCommit.State -ne 'registered' -or
        $probe.InitialShieldHp -ne [Math]::Floor($probe.Healing.NominalAmount*1.8)){throw 'Confirmed nominal overheal and versioned barrier grant did not match.'}
    $first=@($probe.First.Targets)[0].Result;$second=@($probe.Second.Targets)[0].Result
    if($probe.First.State -ne 'applied' -or $probe.Second.State -ne 'applied' -or $first.ShieldAbsorbed -le 0 -or $first.ShieldRemaining -le 0 -or
        $first.AppliedDelta -ne 0 -or $first.HealthBefore -ne $first.HealthAfter -or
        $first.ShieldAbsorbed+$first.ShieldRemaining -ne $probe.InitialShieldHp -or $second.ShieldAbsorbed -ne $first.ShieldRemaining -or
        $second.ShieldRemaining -ne 0 -or $second.AppliedDelta -le 0 -or $second.HealthBefore-$second.HealthAfter -ne $second.AppliedDelta -or
        @($probe.Initial).Count -ne 1 -or @($probe.Partial).Count -ne 1 -or @($probe.Depleted).Count -ne 0){throw 'Shared incoming partial/full barrier absorption or actual HP delta did not match.'}
    foreach($step in @(@{Rows=$probe.InitialNative;Amount=$probe.InitialShieldHp;Present=$true},@{Rows=$probe.PartialNative;Amount=$first.ShieldRemaining;Present=$true},@{Rows=$probe.NativeStatuses;Amount=0;Present=$false})) {
        $target=@($step.Rows|Where-Object EntityId -eq $probe.Target.EntityId)
        $status=@($target[0].Statuses|Where-Object {$_.StatusId -eq 297 -and $_.SourceEntityId -eq $probe.Healer.EntityId})
        $expected=[Math]::Min(100,[Math]::Floor([double]$step.Amount*100/$target[0].MaxHealth))
        if($target.Count -ne 1 -or !$target[0].Supported -or $target[0].ShieldPercent -ne $expected -or
            $status.Count -ne $(if($step.Present){1}else{0})){throw 'Native status source, removal or exact HUD readback did not match.'}
    }
    $read=Get-Snapshot
    if($read.capabilities -contains 'command.validateHealerBarrier'){throw 'One-shot barrier fixture remained available.'}
    [void]$phases.Add('P1Knights');$summary.outcome='healer-barrier-native-readback-verified'
}
function Verify-HealingCombat {
    $summary.startPhase='P1Knights';$summary.protectedPractice=$false
    $summary.controlScope=if($VerifyDefenseCombat){'Reviewed Rampart and Shake shield components with two fixed SYNTHETIC pulses; exact partial/full shield consumption, native HUD and healing; no complete skill or original DSR damage calibration.'}else{'One bounded SYNTHETIC nonlethal WAR injury through shared incoming settlement, followed by native NPC direct healing and Regen; no original DSR damage calibration.'}
    Invoke-Once @('--start','P1Knights')
    $started=Wait-Actors 'P1Knights';Save-Step 'healing-initial' $started
    $war=@($started.actors|Where-Object {$_.kind -eq 'bot' -and $_.classJob -eq 21})
    $whm=@($started.actors|Where-Object {$_.kind -eq 'bot' -and $_.classJob -eq 24})
    if($war.Count -ne 1 -or $whm.Count -ne 1 -or $war[0].hp -ne $war[0].maxHp -or $started.invincible){throw 'Fixture requires a full-health owned WAR and one WHM NPC in unprotected P1.'}
    Invoke-Once @($(if($VerifyDefenseCombat){'--validate-npc-defense'}else{'--validate-npc-healing'}))
    $fixture=Read-NativeObservation 'healing-fixture-native'
    $probe=$fixture.CombatSettlement.HealingValidation
    if(!$probe -or !$probe.Source.StartsWith('SYNTHETIC controlled healing validation') -or $probe.OriginalDsrDamageCalibrated) {throw 'The synthetic incoming fixture was not explicitly labelled.'}
    if($VerifyDefenseCombat) {
        $first=@($probe.First.Targets)[0].Result;$second=@($probe.Second.Targets)[0].Result
        $targetNative=@($probe.NativeStatuses|Where-Object {$_.EntityId -eq $probe.Target.EntityId})
        if(!$probe.ComponentOnly -or $probe.InitialShieldHp -ne 12714 -or $probe.First.State -ne 'applied' -or $probe.Second.State -ne 'applied' -or
            $first.AppliedDelta -ne 0 -or $first.ShieldAbsorbed -ne 3856 -or $first.ShieldRemaining -ne 8858 -or $first.HealthBefore -ne $first.HealthAfter -or
            $second.AppliedDelta -ne 29705 -or $second.ShieldAbsorbed -ne 8858 -or $second.ShieldRemaining -ne 0 -or $second.HealthBefore-$second.HealthAfter -ne 29705 -or
            @($probe.Initial).Count -ne 1 -or @($probe.Initial)[0].NativeHud -ne 15 -or @($probe.Partial).Count -ne 1 -or @($probe.Partial)[0].NativeHud -ne 10 -or
            @($probe.Depleted).Count -ne 0 -or $targetNative.Count -ne 1 -or $targetNative[0].ShieldPercent -ne 0 -or
            @($targetNative[0].Statuses|Where-Object StatusId -eq 1457).Count -ne 0 -or
            @($targetNative[0].Statuses|Where-Object {$_.StatusId -eq 1191 -and $_.SourceEntityId -eq $probe.Target.EntityId}).Count -ne 1){throw 'Mitigation, exact partial/full shield consumption or actual native HUD/status readback failed.'}
    } else {
        if($probe.NativeResult.State -ne 'applied'){throw 'Synthetic injury was not confirmed.'}
        $damage=@($probe.NativeResult.Targets)[0].Result
        if($damage.AppliedDelta -ne 48204 -or $damage.HealthBefore-$damage.HealthAfter -ne 48204 -or $damage.HealthAfter -le 0){throw 'Synthetic incoming damage did not match its nonlethal prediction and actual readback.'}
    }
    Save-Json (Join-Path $evidence 'healing-fixture.json') $probe
    $events=@{};$nativeStatuses=@{};$watch=[Diagnostics.Stopwatch]::StartNew();$direct=0;$hot=0;$seenStatus=$false
    $warId=[uint32]::Parse(($war[0].id -replace '^actor:',''),[Globalization.NumberStyles]::HexNumber)
    $whmId=[uint32]::Parse(($whm[0].id -replace '^actor:',''),[Globalization.NumberStyles]::HexNumber)
    while($watch.Elapsed.TotalSeconds -lt [Math]::Min(45,$MaxDurationSeconds)) {
        $read=Get-Snapshot;Save-Step ('healing-state-'+$script:serial) $read
        if($read.state -ne 'running' -or $read.phaseId -ne 'P1Knights' -or $read.invincible){throw 'Bounded healing validation left unprotected running P1.'}
        if($read.capabilities -contains 'command.validateNpcHealing' -or $read.capabilities -contains 'command.validateNpcDefense'){throw 'The one-shot fixture capability remained enabled after submission.'}
        foreach($event in @($read.combat.events|Where-Object {$_.actionId -in @(135,137) -and $_.state -in @('applied','tick-applied')})) {
            if($event.source -ne $whm[0].name -or $event.target -ne $war[0].name -or [long]$event.healthAfter-[long]$event.healthBefore -ne [long]$event.appliedDelta){throw 'Healing event source/target or actual HP delta is inconsistent.'}
            $events[$event.executionId]=$event;[void]$applied.Add($event.executionId)
        }
        $native=Read-NativeObservation ('healing-native-'+$script:serial)
        foreach($actor in @($native.CombatSettlement.NativePeriodicStatuses|Where-Object {$_.Supported -and $_.EntityId -eq $warId})) {
            foreach($status in @($actor.Statuses|Where-Object {$_.StatusId -eq 158 -and $_.RemainingTime -gt 0})) {
                if($status.SourceEntityId -ne $whmId){throw 'Native Regen has the wrong source identity.'}
                $seenStatus=$true;$nativeStatuses["$($actor.EntityId):$($status.SourceEntityId)"]=$status
            }
        }
        $direct=@($events.Values|Where-Object {$_.actionId -eq 135 -and $_.state -eq 'applied' -and $_.appliedDelta -gt 0}).Count
        $hot=@($events.Values|Where-Object {$_.actionId -eq 137 -and $_.state -eq 'tick-applied' -and $_.appliedDelta -gt 0}).Count
        Write-Host "Healing elapsed=$($read.elapsed) positiveCureII=$direct positiveRegenTicks=$hot native158=$seenStatus"
        if($direct -ge 1 -and $hot -ge 1 -and $seenStatus){break}
        Pause-Driver 1
    }
    Save-Json (Join-Path $evidence 'healing-applications-and-ticks.json') @($events.Values)
    Save-Json (Join-Path $evidence 'healing-native-statuses.json') @($nativeStatuses.Values)
    if($direct -lt 1 -or $hot -lt 1 -or !$seenStatus){throw 'Direct heal, positive Regen HP tick or native source-aware status158 remained unconfirmed.'}
    [void]$phases.Add('P1Knights');$summary.outcome=if($VerifyDefenseCombat){'defense-combat-readback-verified'}else{'healing-combat-readback-verified'}
}
function Verify-PeriodicCombat {
    $summary.startPhase='P1Knights'
    $summary.controlScope='Protected P1 native Dia/Biolysis periodic applications and ticks, plus finite NPC Lucid MP recovery; reference formula/timing, no full-duty calibration.'
    $ready=Get-Snapshot
    $script:originalRole=[int]$ready.playerRoleOverride;$script:roleDirty=$true
    Invoke-Once @('--set-player-role','7')
    Invoke-Once @('--start','P1Knights')
    $started=Wait-Actors 'P1Knights';Save-Step 'periodic-initial' $started
    if(@($started.actors|Where-Object {$_.kind -eq 'bot' -and $_.classJob -in @(24,28)}).Count -ne 2){throw 'Both healer NPCs are required for periodic/MP validation.'}
    $events=@{};$mana=@{};$nativeStatuses=@{};$statusSeen=[Collections.Generic.HashSet[int]]::new();$watch=[Diagnostics.Stopwatch]::StartNew()
    $healers=@{}
    foreach($bot in @($started.actors|Where-Object {$_.kind -eq 'bot' -and $_.classJob -in @(24,28)})){
        $healers[[uint32]::Parse(($bot.id -replace '^actor:',''),[Globalization.NumberStyles]::HexNumber)]=[int]$bot.classJob
    }
    while($watch.Elapsed.TotalSeconds -lt [Math]::Min(150,$MaxDurationSeconds)) {
        $read=Get-Snapshot;Save-Step ('periodic-state-'+$script:serial) $read
        if($read.phaseId -ne 'P1Knights'){throw 'P1 ended before bounded periodic verification.'}
        foreach($event in @($read.combat.events|Where-Object {$_.actionId -in @(16532,16540) -and $_.state -in @('applied','tick-applied')})) {
            if([long]$event.healthBefore-[long]$event.healthAfter -ne [long]$event.appliedDelta){throw 'Periodic event HP readback is inconsistent.'}
            if($event.state -eq 'tick-applied' -and $event.appliedDelta -le 0){throw 'The hostile periodic tick has no positive actual HP delta.'}
            $events[$event.executionId]=$event;[void]$applied.Add($event.executionId)
        }
        $native=Read-NativeObservation ('periodic-native-'+$script:serial)
        foreach($actor in @($native.CombatSettlement.NativePeriodicStatuses|Where-Object Supported)) {
            foreach($status in @($actor.Statuses)) {
                if($status.StatusId -notin @(1204,1871,1895) -or $status.RemainingTime -le 0){continue}
                if(!$healers.ContainsKey([uint32]$status.SourceEntityId)){throw 'Native periodic status has an unexpected source identity.'}
                if($status.StatusId -eq 1204 -and $status.SourceEntityId -ne $actor.EntityId){throw 'Lucid status is not on its owned source NPC.'}
                [void]$statusSeen.Add([int]$status.StatusId)
                $nativeStatuses["$($actor.EntityId):$($status.SourceEntityId):$($status.StatusId)"]=@{entityId=$actor.EntityId;status=$status}
            }
        }
        foreach($entry in @($native.CombatSettlement.ManaRecovery|Where-Object {$_.State -eq 'applied'})) {
            if($entry.MpAfter-$entry.MpBefore -ne $entry.Applied -or $entry.Applied -gt $entry.Expected -or $entry.Expected -ne 550){throw 'NPC Lucid actual MP delta differs from its finite reference tick.'}
            $mana["$($entry.ExecutionId):$($entry.EntityId):$($entry.At)"]=$entry
        }
        $dia=@($events.Values|Where-Object {$_.actionId -eq 16532 -and $_.state -eq 'tick-applied'}).Count
        $bio=@($events.Values|Where-Object {$_.actionId -eq 16540 -and $_.state -eq 'tick-applied'}).Count
        $positiveMp=@($mana.Values|Where-Object {$_.Applied -gt 0}).Count
        Write-Host "Periodic elapsed=$($read.elapsed) DiaTicks=$dia BioTicks=$bio positiveLucidTicks=$positiveMp"
        if($dia -ge 3 -and $bio -ge 3 -and $positiveMp -ge 3 -and $statusSeen.Count -eq 3){break}
        Pause-Driver 2
    }
    Save-Json (Join-Path $evidence 'periodic-applications-and-ticks.json') @($events.Values)
    Save-Json (Join-Path $evidence 'periodic-mana-recovery.json') @($mana.Values)
    Save-Json (Join-Path $evidence 'periodic-native-statuses.json') @($nativeStatuses.Values)
    if($dia -lt 3 -or $bio -lt 3 -or $positiveMp -lt 3 -or $statusSeen.Count -ne 3){throw 'Periodic damage, finite MP recovery or actual native status coverage remained incomplete.'}
    [void]$phases.Add('P1Knights')
    $summary.outcome='periodic-combat-readback-verified'
}
function Verify-EyeFeedback {
    $summary.startPhase='P4Eyes'
    $summary.controlScope='P4 sourced HP/initial fraction/positions; fixed red-eye binary resource change and restart. No original incoming damage or blue recovery calibration.'
    Invoke-Once @('--start','P4Eyes')
    $started=Wait-Actors 'P4Eyes';Save-Step 'eyes-initial' $started;Assert-EyePreset $started
    $initialNative=Read-NativeObservation 'eyes-initial-native'
    $watch=[Diagnostics.Stopwatch]::StartNew();$seenOrb=$false;$seenDive=$false
    while($watch.Elapsed.TotalSeconds -lt 50){
        Pause-Driver 2
        $read=Get-Snapshot;Save-Step ('eyes-state-'+$script:serial) $read
        $native=Read-NativeObservation ('eyes-feedback-'+$script:serial)
        foreach($entry in @($native.Dsr.EyeFeedback|Where-Object {$_.State -eq 'applied'})){
            $expected=if($entry.ActionId -in @(26815,26817)){159160}elseif($entry.ActionId -eq 26820){198950}else{throw 'Unsupported action entered the applied eye feedback stream.'}
            if($entry.Requested -ne $expected -or $entry.Applied -ne $expected -or $entry.MaxHealth -ne 3979000 -or
                $entry.HealthBefore-$entry.HealthAfter -ne $entry.Applied){throw 'Actual eye resource delta did not match the recorded candidate outcome.'}
            if($entry.ActionId -eq 26820){$seenDive=$true}else{$seenOrb=$true}
        }
        Write-Host "eye phase=$($read.phaseId) elapsed=$($read.elapsed) orb=$seenOrb dive=$seenDive"
        if($seenOrb -and $seenDive){break}
        if($read.phaseId -ne 'P4Eyes'){throw 'P4 ended before both feedback candidates were observed.'}
    }
    if(!$seenOrb -or !$seenDive){throw 'Both orb and Mirage Dive feedback were not observed within the bound.'}
    Invoke-Once @('--restart')
    $restarted=Wait-Actors 'P4Eyes';Save-Step 'eyes-restarted' $restarted;Assert-EyePreset $restarted
    $restartNative=Read-NativeObservation 'eyes-restarted-native'
    if($restarted.generation -le $started.generation -or @($restartNative.Dsr.EyeFeedback).Count -ne 0 -or
        $restartNative.Dsr.DamageContext.RunEpoch -eq $initialNative.Dsr.DamageContext.RunEpoch){throw 'Restart did not invalidate the old eye feedback run and restore its preset.'}
    $summary.outcome='eye-feedback-readback-verified'
}
$settingsTouched=$false;$entryAttempted=$false;$original=$null
try {
    if($VerifyPracticeAdlo -and ($VerifyPracticeCure -or $VerifyPracticeJob)){throw 'Select the dedicated Adlo input verification mode.'}
    if($VerifyPracticeAdlo){$VerifyPracticeJob=$true;$PracticeJobId=28}
    if($VerifyPracticeCure -and $VerifyPracticeJob){throw 'Select either practice job validation or bounded Cure validation.'}
    if($VerifyPracticeCure -and $PracticeJobId -ne 24){throw 'The bounded Freecure probe requires WHM24.'}
    if($VerifyPracticeCure){$VerifyPracticeJob=$true}
    if($VerifyHealerBarrier -and ($VerifyPracticeJob -or $VerifyDefenseCombat -or $VerifyHealingCombat -or $VerifyPeriodicCombat -or $VerifyControlsOnly -or $VerifyObservedConfiguration -or $VerifyEnvironmentAndGauge -or $VerifyEyeFeedback -or $VerifyNpcRotations -or $MockScenario)){throw 'Healer barrier verification requires its dedicated native mode.'}
    if($VerifyPracticeJob -and ($VerifyDefenseCombat -or $VerifyHealingCombat -or $VerifyPeriodicCombat -or $VerifyControlsOnly -or $VerifyObservedConfiguration -or $VerifyEnvironmentAndGauge -or $VerifyEyeFeedback -or $VerifyNpcRotations -or $MockScenario)){throw 'Practice job verification requires its dedicated native mode.'}
    if(($VerifyDefenseCombat -and $VerifyHealingCombat) -or (($VerifyDefenseCombat -or $VerifyHealingCombat) -and ($VerifyPeriodicCombat -or $VerifyControlsOnly -or $VerifyObservedConfiguration -or $VerifyEnvironmentAndGauge -or $VerifyEyeFeedback -or $VerifyNpcRotations -or $MockScenario))){throw 'Healing or defense combat verification requires its dedicated native mode.'}
    if($VerifyPeriodicCombat -and ($VerifyControlsOnly -or $VerifyObservedConfiguration -or $VerifyEnvironmentAndGauge -or $VerifyEyeFeedback -or $VerifyNpcRotations -or $MockScenario)){throw 'Periodic combat verification requires its dedicated native mode.'}
    if($VerifyNpcRotations -and ($VerifyControlsOnly -or $VerifyObservedConfiguration -or $VerifyEnvironmentAndGauge -or $VerifyEyeFeedback -or $MockScenario)){throw 'NPC rotation verification requires its dedicated native mode.'}
    if($VerifyEyeFeedback -and ($VerifyControlsOnly -or $VerifyObservedConfiguration -or $VerifyEnvironmentAndGauge -or $MockScenario)){throw 'Eye feedback verification requires its dedicated native mode.'}
    if($VerifyEnvironmentAndGauge -and ($VerifyControlsOnly -or $VerifyObservedConfiguration -or $MockScenario)){throw 'Environment/gauge verification requires its dedicated native mode.'}
    if($VerifyObservedConfiguration -and ($VerifyControlsOnly -or $MockScenario)){throw 'Observed configuration requires its dedicated native mode.'}
    if($CaptureNativePresentation -and !$VerifyObservedConfiguration){throw 'Native presentation capture requires observed configuration mode.'}
    $original=Get-Snapshot
    if(!(Is-Offline $original)){throw 'Initial state must be offline with no active duty/world.'}
    if(!$original.PSObject.Properties['dutyComplete']){throw 'Snapshot lacks explicit dutyComplete contract.'}
    $runtimeGuid=[Guid]::Parse($original.runtimeId)
    if($runtimeGuid -eq [Guid]::Empty){throw 'Empty runtime identity.'}
    $script:runtime=$runtimeGuid.ToString();$summary.runtimeId=$script:runtime
    Save-Json (Join-Path $evidence 'initial.json') $original
    if($VerifyPeriodicCombat){$null=Read-NativeObservation 'periodic-pre-entry-native'}
    if($VerifyHealingCombat -or $VerifyDefenseCombat -or $VerifyHealerBarrier){$null=Read-NativeObservation 'healing-pre-entry-native'}
    if($VerifyPracticeJob){$null=Read-NativeObservation 'practice-job-pre-entry-native'}
    $settingsTouched=$true
    Invoke-Once @('--set-invincible',$(if($VerifyHealingCombat -or $VerifyDefenseCombat -or $VerifyHealerBarrier){'false'}else{'true'}))
    Invoke-Once @('--set-speed',$(if($VerifyPracticeAdlo){'1'}elseif($VerifyPracticeJob){'0.1'}elseif($VerifyHealingCombat -or $VerifyDefenseCombat -or $VerifyHealerBarrier){'0.5'}elseif($VerifyEnvironmentAndGauge){'1'}elseif($VerifyControlsOnly -or $VerifyObservedConfiguration){'0.1'}else{'3'}))
    $entryAttempted=$true
    Invoke-Once @('--enter','dsr')
    if($VerifyHealerBarrier){Verify-HealerBarrier}elseif($VerifyPracticeJob){Verify-PracticeJob}elseif($VerifyHealingCombat -or $VerifyDefenseCombat){Verify-HealingCombat}elseif($VerifyPeriodicCombat){Verify-PeriodicCombat}elseif($VerifyNpcRotations){Verify-NpcRotations}elseif($VerifyEyeFeedback){Verify-EyeFeedback}elseif($VerifyEnvironmentAndGauge){Verify-EnvironmentAndGauge}elseif($VerifyObservedConfiguration){Verify-ObservedConfiguration}elseif($VerifyControlsOnly){Verify-Controls}else{
    Invoke-Once @('--start',$StartPhase)
    $watch=[Diagnostics.Stopwatch]::StartNew();$startVirtual=$script:virtualSeconds
    while($true){
        $snapshot=Get-Snapshot
        if($snapshot.dutyId -ne 'dsr'){throw 'DSR ownership unexpectedly lost.'}
        if($snapshot.phaseId){[void]$phases.Add($snapshot.phaseId)}
        foreach($event in $snapshot.combat.events){if($event.state -eq 'applied' -and $event.executionId){[void]$applied.Add($event.executionId)}}
        Save-Json (Join-Path $evidence ('snapshot-{0:D4}.json' -f $script:serial)) $snapshot
        $bosses=@($snapshot.actors | Where-Object {$_.kind -eq 'enemy'} | ForEach-Object {"$($_.name)=$($_.hp)/$($_.maxHp)"}) -join ', '
        Write-Host "phase=$($snapshot.phaseId) elapsed=$($snapshot.elapsed) bossHP=[$bosses] observedAppliedIds>=$($applied.Count)"
        if($snapshot.dutyComplete -eq $true){$summary.outcome='completed';break}
        $duration=if($MockScenario){$script:virtualSeconds-$startVirtual}else{$watch.Elapsed.TotalSeconds}
        if($duration -ge $MaxDurationSeconds){$summary.outcome='timeout';break}
        Pause-Driver ([Math]::Min($PollSeconds,[Math]::Max(1,[int]($MaxDurationSeconds-$duration))))
    }
    }
} catch { $summary.errors+= $_.Exception.Message; Write-Warning $_.Exception.Message }
finally {
    if($settingsTouched){
        try {
            Assert-Process
            $current=Get-Snapshot
            if($script:roleDirty -or $script:presetDirty){
                if($current.state -eq 'running' -and !$current.busy){
                    Invoke-Once @('--leave');$current=Get-Snapshot
                    if($VerifyHealerBarrier){Pause-Driver 3;$null=Read-NativeObservation 'barrier-restore-settled-native';$current=Get-Snapshot}
                }
                if((Is-Offline $current) -and $entryAttempted){
                    for($settle=0;$settle -lt 10 -and $current.blockReason;$settle++){
                        Pause-Driver 1;$current=Get-Snapshot
                    }
                    if($current.blockReason){throw 'The restored zone is still settling; no new entry submitted.'}
                    Invoke-Once @('--enter','dsr');$current=Get-Snapshot
                }
                if($current.state -eq 'ready' -and !$current.busy){
                    try{Restore-ControlFields}catch{$summary.errors+=('Control settings: '+$_.Exception.Message)}
                }else{$summary.errors+='Control configuration restoration requires ready state; values may remain changed.'}
            }
            if($entryAttempted){Invoke-Once @('--leave');$current=Get-Snapshot}
            if(!(Is-Offline $current)){throw 'Leave not confirmed offline; settings not restored.'}
            $summary.offlineConfirmed=$true
            Invoke-Once @('--set-speed',([double]$original.speed).ToString([Globalization.CultureInfo]::InvariantCulture))
            Invoke-Once @('--set-invincible',([bool]$original.invincible).ToString().ToLowerInvariant())
            $restored=Get-Snapshot
            $summary.settingsRestored=(!$script:roleDirty -and !$script:presetDirty -and (Is-Offline $restored) -and [double]$restored.speed -eq [double]$original.speed -and [bool]$restored.invincible -eq [bool]$original.invincible)
            if(!$summary.settingsRestored){throw 'Settings restoration readback failed.'}
            if($VerifyPeriodicCombat){$null=Read-NativeObservation 'periodic-restored-native'}
            if($VerifyHealingCombat -or $VerifyDefenseCombat -or $VerifyHealerBarrier){$null=Read-NativeObservation 'healing-restored-native'}
            if($VerifyPracticeJob){$restoredNative=Read-NativeObservation 'practice-job-restored-native';if($restoredNative.PracticeJob.Active -or !$restoredNative.PracticeJob.OriginalArraysMatch -or $restoredNative.PracticeJob.EffectiveJob -ne $restored.practiceJob.originalJob){throw 'Original practice job or recorded level/experience arrays were not restored.'}}
        } catch {$summary.errors+=('Recovery: '+$_.Exception.Message);Write-Warning ('RECOVERY UNCONFIRMED: '+$_.Exception.Message)}
    }
    $summary.observedAppliedIdsLowerBound=$applied.Count;$summary.phases=@($phases)
    if($summary.errors.Count -gt 0 -and $summary.outcome -in @('completed','controls-verified','observed-configuration-verified','environment-and-gauge-readback-verified','eye-feedback-readback-verified','npc-direct-rotations-readback-verified','periodic-combat-readback-verified','healing-combat-readback-verified','defense-combat-readback-verified','practice-job-input-readback-verified','practice-cure-natural-proc-observed','practice-cure-proc-inconclusive')){$summary.outcome='completed-recovery-unconfirmed'}
    Save-Json (Join-Path $evidence 'summary.json') $summary
    $summary | ConvertTo-Json -Depth 8
}
