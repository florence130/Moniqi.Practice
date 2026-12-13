$ErrorActionPreference='Stop'
Set-Location -LiteralPath ([IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..')))
function Read-Json([string]$Path){Get-Content -LiteralPath $Path -Raw|ConvertFrom-Json}
function Save-Json([string]$Path,$Value){$Value|ConvertTo-Json -Depth 90|Set-Content -LiteralPath $Path -Encoding utf8}
function Require([bool]$Condition,[string]$Message){if(!$Condition){throw $Message}}
function Same($Left,$Right){($Left|ConvertTo-Json -Depth 30 -Compress) -ceq ($Right|ConvertTo-Json -Depth 30 -Compress)}
function Observation([string]$Path){
    $row=Get-Content -LiteralPath $Path|ForEach-Object {$_|ConvertFrom-Json}|Where-Object Status -eq executed|Select-Object -Last 1
    Require ($null -ne $row) "No completed native observation: $Path"
    $row.Message|ConvertFrom-Json
}
$before=Observation 'Evidence/native-online/player-adlo-pre-20261026.jsonl'
$after=Observation 'Evidence/native-online/player-adlo-final-native-20261026.jsonl'
$status=(Get-Content Evidence/native-online/player-adlo-final-status-20261026.jsonl|Select-Object -Last 1|ConvertFrom-Json).snapshot
Require ($status.state -eq 'offline' -and !$status.busy -and $after.Status -eq 'Offline' -and !$after.IsContained) 'Runtime is not idle.'
Require ($status.playerRoleOverride -eq -1 -and $status.speed -eq 1 -and !$status.invincible -and !$status.practiceJob.restorationPending) 'Original controls/job were not restored.'
Require (Same $before.Player $after.Player) 'Player pose or HP changed.'
Require ($before.CombatStats.Gnum68 -eq $after.CombatStats.Gnum68 -and $before.CombatStats.Gnum72 -eq $after.CombatStats.Gnum72) 'Original job/level changed.'
$fields=@($before.CombatStats.Snapshot.PSObject.Properties.Name|Where-Object {$_ -ne 'CapturedAt'})
foreach($field in $fields){Require (Same $before.CombatStats.Snapshot.$field $after.CombatStats.Snapshot.$field) "Original attribute changed: $field"}
$ticks=(Get-Process -Id 52172).StartTime.ToUniversalTime().Ticks.ToString()
Require ($ticks -ceq '639284583888827067') 'Game process identity changed.'
$assembly=(Get-FileHash Builds/NativePractice/Moniqi.Practice.dll -Algorithm SHA256).Hash
Require ($assembly -eq (Get-FileHash Builds/PlayerAdloquiumFinalCandidate/single-path-candidate/Moniqi.Practice.dll -Algorithm SHA256).Hash) 'Final candidate is not deployed.'
$deployment=Read-Json 'Evidence/native-online/practice-deployment-v080.json'
foreach($file in $deployment.Files.PSObject.Properties){Require ((Get-FileHash ('Builds/NativePractice/'+$file.Name) -Algorithm SHA256).Hash -eq $file.Value) ('Frozen package differs: '+$file.Name)}
$tests=@()
foreach($name in @('player-adlo-final','native-barrier-final','fixed-controls')){
    $path='Builds/PlayerAdloquium/tests/'+$name+'.trx';[xml]$trx=Get-Content -LiteralPath $path -Raw
    $counter=$trx.TestRun.ResultSummary.Counters
    Require ([int]$counter.failed -eq 0 -and [int]$counter.passed -gt 0 -and [int]$counter.executed -eq [int]$counter.passed) "Test failure: $path"
    $tests+=@{path=$path;passed=[int]$counter.passed;failed=[int]$counter.failed}
}
Require ($tests[0].passed -eq 61 -and $tests[1].passed -eq 26 -and $tests[2].passed -eq 23) 'Unexpected test totals.'
Require ((Get-Content Builds/PlayerAdloquium/loader-checks.log -Raw).Contains('14 checks passed')) 'Final loader checks missing.'
$adloPath='Evidence/control-v2/native-full-flow-20261025T1550580244280Z'
$whmPath='Evidence/control-v2/native-full-flow-20261025T1552393561539Z'
$schPath='Evidence/control-v2/native-full-flow-20261025T1553246281586Z'
foreach($path in @($adloPath,$whmPath,$schPath)){
    $summary=Read-Json ($path+'/summary.json')
    Require ($summary.offlineConfirmed -and $summary.settingsRestored -and $summary.errors.Count -eq 0 -and $summary.runtimeId -eq $status.runtimeId) "Live verification or restoration failed: $path"
}
Require ((Read-Json ($adloPath+'/summary.json')).outcome -eq 'practice-adlo-input-cast-mana-barrier-verified') 'Native Adlo input check incomplete.'
$first=Read-Json ($adloPath+'/adlo-first-resolved.json');$second=Read-Json ($adloPath+'/adlo-second-refused.json')
$continuity=Read-Json ($adloPath+'/adlo-shielded-npc-continuity.json')
Require ($first.input.CastStarted -and $first.input.CastSeconds -eq 1.918 -and $first.paired[0].Result.Applied -and
    $first.mana[0].Result.Before -eq 10000 -and $first.mana[0].Result.After -eq 9100 -and $first.mana[0].Result.Cost -eq 900 -and
    $first.paired[0].Result.Healing.NominalAmount -eq 6401 -and $first.paired[0].Result.Healing.AppliedDelta -eq 0 -and
    $first.shield[0].RemainingHp -eq 11521 -and $first.status[0].ShieldPercent -eq 13) 'Actual normal Adlo delivery values differ.'
Require ($second.mana.Count -eq 0 -and $second.pairedCount -eq 1 -and $second.refused.Count -eq 1 -and
    $second.remaining[0].RemainingHp -eq 11521 -and $second.remaining[0].Expiry -eq $first.shield[0].Expiry -and $continuity.Count -gt 0) 'Refusal or shielded NPC continuity incomplete.'
$jobReceipt=Get-Content Evidence/native-online/player-adlo-all-jobs-20261026.jsonl|ForEach-Object {$_|ConvertFrom-Json}|Where-Object {$_.receipt.status -eq 'completed'}|Select-Object -Last 1
$jobs=$jobReceipt.receipt.message|ConvertFrom-Json
Require ($jobs.AllPassed -and $jobs.JobCount -eq 21 -and $jobs.Post90SkillGatesChecked -eq 94 -and !$jobs.NativeActorWrites) 'Embedded job model regression incomplete.'
$sourceStatus=@(& git -C Sources/Combat/External/xivintheshell status --porcelain)
Require ($LASTEXITCODE -eq 0 -and $sourceStatus.Count -eq 0) 'Pinned source checkout changed.'
$mana=Read-Json 'Sources/Combat/shell-healer-mana.json'
$cost=@($mana.Rules|Where-Object {$_.JobId -eq 28 -and $_.ActionId -eq 185})
Require ($mana.Rules.Count -eq 50 -and $cost.Count -eq 1 -and $cost[0].BaselineCost -eq 900 -and $cost[0].SourceLine -eq 644) 'Adlo baseline provenance missing.'
$sourcePaths=@('Native/Runtime/AnoMech/Core/Combat/CombatResolutionAdloquium.cs','Native/Runtime/AnoMech/Core/Combat/CombatResolutionService.cs',
    'Native/Runtime/AnoMech/Core/Combat/CombatResolutionHealerBarriers.cs','Native/Runtime/AnoMech/Control/ClientCombatRuntime.cs',
    'Native/Runtime/AnoMech/Control/ClientCombatPlayerAdloquium.cs','Native/Runtime/AnoMech/Control/GameRuntimeControlAdapter.cs',
    'Native/Runtime/AnoMech/Control/GameRuntimePlayerAdloquiumValidation.cs','Native/Runtime/AnoMech/Scenarios/Dsr/DsrCombatModifiers.cs',
    'Sources/Combat/shell-healer-mana.json','Native/Runtime/tests/AnoMech.Tests/Core/Combat/PlayerAdloquiumTests.cs',
    'Native/Runtime/tests/AnoMech.Tests/Core/Combat/HealerManaRulesTests.cs','Native/Runtime/tests/AnoMech.Tests/Scenarios/Dsr/DsrCombatModifiersTests.cs',
    'Tools/ControlBridgeCli/Program.cs','Tools/ControlBridgeCli/Verify-DsrNativeFlow.ps1','Tools/ControlBridgeTests/Tests.cs')
$report=[ordered]@{
    utc=[DateTime]::UtcNow.ToString('o');localDate='2026-10-26';timezone='Asia/Tokyo'
    scope=@{standardJobs=21;excludedJobs=@('BLU');normalPlayerAction=185;sourceJob=28;level=90;recipient='Owned party NPC';ordinaryNoncriticalOnly=$true;existingEncounterAndNpcSelectionPoliciesPreserved=$true}
    profiles=@{input='cn-2026.10.06-sch-adlo-input-v1';barrier='cn-2026.10.06-healer-barriers-v1';model=$jobs.RuleProfile;sourceCommit=$mana.Commit;sourceCheckoutClean=$true;gameVersion=$after.GameVersion}
    native=@{processId=52172;processStartUtcTicks=$ticks;runtimeId=$status.runtimeId;assemblySha256=$assembly;candidate='Builds/PlayerAdloquiumFinalCandidate/single-path-candidate';externalCombatWorker=$false}
    implementation=@{nativeActionManagerInputAndCast=$true;resolvedSourceSequenceDeduplicated=$true;pairedPrimaryAndBarrierPreparation=$true;freshHpAndShieldCensusBeforeMp=$true;existingPlayerManaLedgerReused=$true;baselineMp=900;interruptionUsesExistingQuoteDiscardPath=$true;liveCancellationVerified=$false;ordinaryPrimaryOnlyGuardPreserved=$true;sourceDescriptionsHashPinned=$true;existingShieldRefusedWithoutHealDebitOrRefresh=$true;healerBarriersRecognizedAsOutgoingAndFriendlyHealingNeutral=$true}
    tests=@{nativeAndComponentChecks=87;controlChecks=23;total=110;results=$tests;loaderChecks=14;loaderLog='Builds/PlayerAdloquium/loader-checks.log';inProcessModels=21;post90Gates=94;modelEvidence='Evidence/native-online/player-adlo-all-jobs-20261026.jsonl'}
    live=@{adloSummary=$adloPath+'/summary.json';normalInput=$adloPath+'/adlo-first-resolved.json';existingBarrierRefusal=$adloPath+'/adlo-second-refused.json';shieldedNpcAttacks=$adloPath+'/adlo-shielded-npc-continuity.json';whmBasicHealRegression=$whmPath+'/summary.json';schBasicHealRegression=$schPath+'/summary.json';castSeconds=1.918;mpBefore=10000;mpAfter=9100;nominalHealing=6401;effectiveHealing=0;barrierHp=11521;nativeStatusId=297;nativeHudPercent=13;nativeStatusSourceIsActualPlayer=$true;shieldedNpcContinuesAttacking=$true;retailNumericalCalibrationAccepted=$false}
    restoration=@{finalOffline=$true;finalContained=$false;controlsAndPracticeJobRestored=$true;playerPoseAndHealthEqual=$true;originalJobAndLevelEqual=$true;attributeFieldsCompared=$fields.Count;attributesEqual=$true;worldExitMpSeparatelyCompared=$false;before='Evidence/native-online/player-adlo-pre-20261026.jsonl';after='Evidence/native-online/player-adlo-final-native-20261026.jsonl'}
    status=@{normalAdloNpcTargetOrdinaryPathImplementedAndLiveVerified=$true;retailShieldReapplicationComplete=$false;selfTargetsComplete=$false;criticalRecitationEtVariantsComplete=$false;otherSevenBarrierNormalInputsComplete=$false;allJobNativeOwnershipComplete=$false;fullDutyOrdinaryNumericAccepted=$false}
    remaining=@('Self/other friendly targets and retail shield reapplication/overwrite rules','Recitation, critical, Emergency Tactics and other seven barrier skill inputs/group targets','Live broken-shield/Bell job reactions, fairy targeting/range and HP-threshold healing','Current-CN formula/timing/rounding calibration and full ordinary DSR verification')
    documentation='Sources/Combat/PLAYER-ADLOQUIUM-INPUT.md'
    sourceHashes=@($sourcePaths|ForEach-Object {@{path=$_;sha256=(Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash}})
}
$reportPath='Evidence/native-online/player-adloquium-followup-20261026.json'
Save-Json $reportPath $report
$checkpoint=Read-Json 'Evidence/native-online/checkpoint.json'
$checkpoint.status='normal-sch-adlo-npc-input-cast-mana-barrier-deployed-full-job-ownership-incomplete';$checkpoint.nowUtc=$report.utc
$checkpoint.nextWork='Extend normal healer barrier action ownership beyond ordinary SCH90 Adloquium on NPCs: self/other targets, reviewed reapplication/overwrite behavior, Recitation/critical/ET and the other seven skills/group targets; then live incoming/broken-shield reactions. Preserve existing mechanisms, exclude BLU and retain version profiles. Existing-barrier refusal is not retail reapplication support.'
$checkpoint|Add-Member -Force -NotePropertyName playerAdloquium -NotePropertyValue @{report=$reportPath;runtimeId=$status.runtimeId;assemblySha256=$assembly}
Save-Json 'Evidence/native-online/checkpoint.json' $checkpoint
$latest=Read-Json 'Evidence/native-online/dsr-native-validation-latest.json'
$latest.Utc=$report.utc;$latest.RuntimeId=$status.runtimeId;$latest.NativeAssemblySHA256=$assembly;$latest.ProcessStartUtcTicks=$ticks
$latest|Add-Member -Force -NotePropertyName PlayerAdloquiumFollowup -NotePropertyValue $report
Save-Json 'Evidence/native-online/dsr-native-validation-latest.json' $latest
$requirements=Read-Json 'Sources/Product/confirmed-requirements.json';$requirements.allJobsCombatCore.currentScope.report=$reportPath
Save-Json 'Sources/Product/confirmed-requirements.json' $requirements
([pscustomobject]$report)|Select-Object utc,native,tests,restoration|ConvertTo-Json -Depth 7
