$ErrorActionPreference='Stop'
$driver=Join-Path $PSScriptRoot 'Verify-DsrNativeFlow.ps1'
$tokens=$null;$errors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile($driver,[ref]$tokens,[ref]$errors)
if($errors.Count){throw 'Driver parse failed.'}
$function=$ast.Find({param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Verify-PracticeCure'},$true)
Invoke-Expression $function.Extent.Text
$evidence=Join-Path $PSScriptRoot '../../Builds/CureComponentProbe/driver-mocks'
[IO.Directory]::CreateDirectory($evidence)|Out-Null
function Save-Json($Path,$Value){}
function Save-Step($Name,$Value){}
function Pause-Driver($Seconds){}
function Get-Snapshot {
    $caps=if($script:count -lt 24 -or ($script:procAfter -gt 0 -and $script:count -eq $script:procAfter)) {@('command.validatePracticeCure')}else{@()}
    return @{state='running';phaseId='P1Knights';practiceJob=@{effectiveJob=24};capabilities=$caps;combat=@{events=@(@{actionId=$script:action;source='玩家';state='applied';executionId="input-$script:count";healthBefore=100;healthAfter=100;appliedDelta=0})}}
}
function Invoke-Once {
    param([string[]]$Arguments,[switch]$PassThru)
    if($Arguments.Count -ne 1 -or $Arguments[0] -ne '--validate-practice-cure' -or !$PassThru){throw 'Unexpected probe input.'}
    $stage=if($script:action -eq 135){'normal-cureII'}elseif($script:procAfter -gt 0 -and $script:count -eq $script:procAfter){'freecure-cureII'}else{'cure'}
    $script:action=if($stage -eq 'cure'){120}else{135}
    $script:cost=if($stage -eq 'freecure-cureII'){0}elseif($script:action -eq 120){400}else{1000}
    $script:baseline=if($script:action -eq 120){400}else{1000}
    $script:count++
    return @{message=(@{NativeRequestAccepted=($script:case -ne 'refused');SequenceBefore=($script:count-1);SequenceAfter=$script:count;ActionId=$script:action;ProbeStage=$stage;NativeBaselineCost=$(if($script:action -eq 120){400}else{1000});NativeContextualCost=$(if($stage -eq 'freecure-cureII'){0}elseif($script:action -eq 120){400}else{1000});FreecureSecondsBefore=$(if($stage -eq 'freecure-cureII'){14}else{0})}|ConvertTo-Json -Compress)}
}
function Read-NativeObservation($Name) {
    $stage=if($script:case -eq 'unresolved'){'accepted'}else{'afterHandlers'}
    $proc=if($script:procAfter -gt 0 -and $script:count -eq $script:procAfter){@(@{StatusId=155})}else{@()}
    $before=10000;$after=10000-$script:cost
    $mp=@{State='applied';Before=$before;After=$after;Cost=$script:cost;WriteStarted=($script:cost -gt 0)}
    if($script:case -eq 'wrong-mp'){$mp.After=$after-1}
    return @{CombatSettlement=@{PlayerInputSettlement=@(@{ActionId=$script:action;SourceSequence=$script:count;Stage='beforeHandlers';Mana=$before},@{ActionId=$script:action;SourceSequence=$script:count;Stage=$stage;Mana=$after;NativeFreecure=$proc});PlayerManaSettlement=@(@{ActionId=$script:action;SourceSequence=$script:count;NativeBaselineCost=$script:baseline;NativeContextualCost=$script:cost;Result=$mp})}}
}
$results=@()
foreach($script:case in @('natural-proc','no-proc','refused','unresolved','wrong-mp')) {
    $script:count=0;$script:action=0;$script:procAfter=if($script:case -eq 'natural-proc'){1}else{0}
    $summary=@{};$applied=[Collections.Generic.HashSet[string]]::new();$phases=[Collections.Generic.HashSet[string]]::new();$MaxDurationSeconds=180
    $threw=$false
    try{Verify-PracticeCure}catch{$threw=$true}
    switch($script:case){
        'natural-proc' {if($threw -or $script:count -ne 3 -or $summary.outcome -ne 'practice-cure-natural-proc-observed'){throw 'Natural proc did not lead to one free and one normal CureII.'}}
        'no-proc' {if($threw -or $script:count -ne 24 -or $summary.outcome -ne 'practice-cure-proc-inconclusive'){throw 'No-proc attempt bound or inconclusive outcome failed.'}}
        'refused' {if(!$threw -or $script:count -ne 1){throw 'Refused native input was replayed.'}}
        'unresolved' {if(!$threw -or $script:count -ne 1){throw 'Unresolved native input was replayed.'}}
        'wrong-mp' {if(!$threw -or $script:count -ne 1){throw 'Mismatched MP telemetry was accepted or replayed.'}}
    }
    $results+=@{case=$script:case;passed=$true;inputs=$script:count}
}
$results|ConvertTo-Json -Depth 5
