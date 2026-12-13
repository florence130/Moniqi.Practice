$ErrorActionPreference='Stop'
$driver=Join-Path $PSScriptRoot 'Verify-PlayerJobInputs.ps1'
$tokens=$null;$parseErrors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile($driver,[ref]$tokens,[ref]$parseErrors)
if($parseErrors.Count){throw 'Driver parse failed.'}
$fn=$ast.Find({param($node)$node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Test-UnstartedInput'},$true)
Invoke-Expression $fn.Extent.Text
foreach($case in @('idle','queued','cast','used','handled','lock','missing','accepted')){
    $state=[pscustomobject]@{ActionQueued=$false;AnimationLock=0;CastActionId=0;AreaTargetingActionId=0;LastUsedActionSequence=4;LastHandledActionSequence=4;IsCasting=$false}
    $settlement=[pscustomobject]@{PlayerInputProbe=$state;PlayerInputSettlement=@()}
    switch($case){
        'queued' {$state.ActionQueued=$true}
        'cast' {$state.IsCasting=$true}
        'used' {$state.LastUsedActionSequence=5}
        'handled' {$state.LastHandledActionSequence=3}
        'lock' {$state.AnimationLock=.1}
        'missing' {$state.PSObject.Properties.Remove('AreaTargetingActionId')}
        'accepted' {$settlement.PlayerInputSettlement=@([pscustomobject]@{SourceSequence=5})}
    }
    $result=Test-UnstartedInput ([pscustomobject]@{CombatSettlement=$settlement}) ([pscustomobject]@{SequenceBefore=4})
    if($result -ne ($case -eq 'idle')){throw "Unexpected native refusal handling: $case"}
}
'Passed8 native refusal/readback policy cases; no process or client access.'
