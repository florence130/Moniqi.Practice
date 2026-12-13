$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
Set-Location -LiteralPath $root
function Read-Json([string]$Path){Get-Content -LiteralPath $Path -Raw|ConvertFrom-Json}
function Save-Json([string]$Path,$Value){$Value|ConvertTo-Json -Depth 90|Set-Content -LiteralPath $Path -Encoding utf8}
function Require([bool]$Condition,[string]$Message){if(!$Condition){throw $Message}}
function Same($Left,$Right){($Left|ConvertTo-Json -Depth 30 -Compress) -ceq ($Right|ConvertTo-Json -Depth 30 -Compress)}
function Native-Observation([string]$Path){
    $row=Get-Content -LiteralPath $Path|ForEach-Object {$_|ConvertFrom-Json}|Where-Object Status -eq executed|Select-Object -Last 1
    Require ($null -ne $row) "No executed native observation: $Path"
    $row.Message|ConvertFrom-Json
}
$before=Native-Observation 'Evidence/native-online/healer-barrier-pre-20261026.jsonl'
$after=Native-Observation 'Evidence/native-online/healer-barrier-final-native-20261026.jsonl'
$status=(Get-Content Evidence/native-online/healer-barrier-final-status-20261026.jsonl|Select-Object -Last 1|ConvertFrom-Json).snapshot
Require ($status.state -eq 'offline' -and !$status.busy -and $after.Status -eq 'Offline' -and !$after.IsContained) 'Native runtime is not idle.'
Require ($status.playerRoleOverride -eq -1 -and $status.speed -eq 1 -and !$status.invincible) 'Original controls were not restored.'
Require (Same $before.Player $after.Player) 'Native player pose/HP changed.'
Require ($before.CombatStats.Gnum68 -eq $after.CombatStats.Gnum68 -and $before.CombatStats.Gnum72 -eq $after.CombatStats.Gnum72) 'Native job/level changed.'
$fields=@($before.CombatStats.Snapshot.PSObject.Properties.Name|Where-Object {$_ -ne 'CapturedAt'})
foreach($field in $fields){Require (Same $before.CombatStats.Snapshot.$field $after.CombatStats.Snapshot.$field) "Native attribute changed: $field"}
$process=Get-Process -Id 52172
$ticks=$process.StartTime.ToUniversalTime().Ticks.ToString()
Require ($ticks -ceq '639284583888827067') 'Game process identity changed.'
$assembly=(Get-FileHash Builds/NativePractice/Moniqi.Practice.dll -Algorithm SHA256).Hash
Require ($assembly -eq (Get-FileHash Builds/NativeHealerBarrierFinalCandidate/single-path-candidate/Moniqi.Practice.dll -Algorithm SHA256).Hash) 'Candidate is not deployed.'
$deployment=Read-Json 'Evidence/native-online/practice-deployment-v080.json'
foreach($file in $deployment.Files.PSObject.Properties){Require ((Get-FileHash ('Builds/NativePractice/'+$file.Name) -Algorithm SHA256).Hash -eq $file.Value) ('Frozen package changed: '+$file.Name)}
$tests=@()
foreach($name in @('native-barriers-final','legacy-shields','rules-ledger','fixed-controls')){
    $path='Builds/NativeHealerBarriers/tests/'+$name+'.trx'
    [xml]$trx=Get-Content -LiteralPath $path -Raw
    $counters=$trx.TestRun.ResultSummary.Counters
    Require ([int]$counters.failed -eq 0 -and [int]$counters.passed -gt 0 -and [int]$counters.executed -eq [int]$counters.passed) "Tests did not pass: $path"
    $tests+=@{path=$path;passed=[int]$counters.passed;failed=[int]$counters.failed}
}
Require ($tests[0].passed -eq 17 -and $tests[1].passed -eq 9 -and $tests[2].passed -eq 44 -and $tests[3].passed -eq 19) 'Unexpected test totals.'
Require ((Get-Content Builds/NativeHealerBarriers/loader-checks.log -Raw).Contains('14 checks passed')) 'Final loader checks missing.'
$barrierPath='Evidence/control-v2/native-full-flow-20261025T1526168308389Z'
$defensePath='Evidence/control-v2/native-full-flow-20261025T1527055844557Z'
$barrier=Read-Json ($barrierPath+'/summary.json');$defense=Read-Json ($defensePath+'/summary.json')
foreach($run in @($barrier,$defense)){
    Require ($run.offlineConfirmed -and $run.settingsRestored -and $run.errors.Count -eq 0 -and $run.runtimeId -eq $status.runtimeId) 'Live run restoration/runtime mismatch.'
}
Require ($barrier.outcome -eq 'healer-barrier-native-readback-verified' -and $defense.outcome -eq 'defense-combat-readback-verified') 'Live component/legacy checks incomplete.'
$fixture=Read-Json ($barrierPath+'/healer-barrier-fixture.json')
Require ($fixture.Healing.NominalAmount -eq 6401 -and $fixture.Healing.AppliedDelta -eq 0 -and $fixture.InitialShieldHp -eq 11521 -and
    $fixture.First.Targets[0].Result.ShieldAbsorbed -eq 4820 -and $fixture.First.Targets[0].Result.ShieldRemaining -eq 6701 -and
    $fixture.Second.Targets[0].Result.AppliedDelta -eq 41503 -and $fixture.Depleted.Count -eq 0) 'Live barrier fixture changed.'
$jobReceipt=Get-Content Evidence/native-online/healer-barrier-all-jobs-20261026.jsonl|ForEach-Object {$_|ConvertFrom-Json}|Where-Object {$_.receipt.status -eq 'completed'}|Select-Object -Last 1
$jobs=$jobReceipt.receipt.message|ConvertFrom-Json
Require ($jobs.AllPassed -and $jobs.JobCount -eq 21 -and $jobs.Post90SkillGatesChecked -eq 94 -and !$jobs.NativeActorWrites) 'Embedded model regression incomplete.'
$sourceStatus=@(& git -C Sources/Combat/External/xivintheshell status --porcelain)
Require ($LASTEXITCODE -eq 0 -and $sourceStatus.Count -eq 0) 'Pinned upstream source changed.'
$sourceCommit=(& git -C Sources/Combat/External/xivintheshell rev-parse HEAD).Trim()
Require ($sourceCommit -ceq 'a880ff8721bc1f159bbadb1b8276b428f72a6fd7') 'Pinned upstream commit changed.'
$sourcePaths=@('Native/Runtime/AnoMech/Core/Combat/CombatResolutionShieldTransport.cs','Native/Runtime/AnoMech/Core/Combat/CombatResolutionHealerBarriers.cs',
    'Native/Runtime/AnoMech/Core/Combat/CombatHealerBarrierEffects.cs','Native/Runtime/AnoMech/Control/ClientCombatRuntime.cs',
    'Native/Runtime/AnoMech/Control/ClientCombatHealerBarrierValidation.cs','Native/Runtime/AnoMech/Control/GameRuntimeControlAdapter.cs',
    'Native/Runtime/tests/AnoMech.Tests/Core/Combat/NativeHealerBarrierTests.cs','Native/Runtime/tests/AnoMech.Tests/Core/Native/Fakes/FakeBattleChara.cs',
    'Tools/ControlBridgeCli/Program.cs','Tools/ControlBridgeCli/Verify-DsrNativeFlow.ps1','Tools/ControlBridgeTests/Tests.cs',
    'Sources/Combat/Rules/cn-2026.10.06/healer-barriers.json')
$report=[ordered]@{
    utc=[DateTime]::UtcNow.ToString('o');localDate='2026-10-26';timezone='Asia/Tokyo'
    scope=@{standardJobs=21;excludedJobs=@('BLU');existingEncounterMechanicsPreserved=$true;existingJobHandlersPreserved=$true;legacy1457BehaviorRegressionPassed=$true;transportExtendedForMultipleLayers=$true}
    version=@{gameBuild=$after.GameVersion;sourceCommit=$sourceCommit;sourceCheckoutClean=$true;barrierProfile=$fixture.RuleProfile;ruleProfile=$jobs.RuleProfile;rulesChangedThisFollowup=$false}
    native=@{processId=52172;processStartUtcTicks=$ticks;runtimeId=$status.runtimeId;assemblySha256=$assembly;deployedCandidate='Builds/NativeHealerBarrierFinalCandidate/single-path-candidate';externalCombatWorker=$false}
    implementation=@{sharedLedger=$true;sourceOwnedStatusIds=@(297,1918,2607,2608,2609);separateCriticalLayers=$true;confirmedHealingAndFreshHpRequired=$true;unknownOverwriteRefused=$true;partialMultiShieldRequiresExplicitOrder=$true;uncertainOutcomeNotReplayed=$true}
    tests=@{componentChecks=70;controlChecks=19;results=$tests;loaderChecks=14;loaderLog='Builds/NativeHealerBarriers/loader-checks.log';inProcessJobModels=21;post90Gates=94;modelEvidence='Evidence/native-online/healer-barrier-all-jobs-20261026.jsonl'}
    live=@{barrierSummary=$barrierPath+'/summary.json';barrierFixture=$barrierPath+'/healer-barrier-fixture.json';legacyDefenseSummary=$defensePath+'/summary.json';liveBarrierScope='Fixed noncritical SCH Adloquium component on an owned NPC; source/target native status and HUD readback; synthetic incoming pulses';nominalHealing=6401;effectiveHealing=0;initialBarrier=11521;firstAbsorbed=4820;remainingBarrier=6701;secondAbsorbed=6701;secondHealthDamage=41503;statusAndHudRemovalVerified=$true;earlierRecoveryFailureResolved=$true;earlierRun='Evidence/control-v2/native-full-flow-20261025T1522412064719Z/summary.json'}
    restoration=@{offline=$true;contained=$false;controlsRestored=$true;playerPoseAndHealthEqual=$true;jobAndLevelEqual=$true;attributeFieldsCompared=$fields.Count;attributesEqual=$true;mpSeparatelySampled=$false;before='Evidence/native-online/healer-barrier-pre-20261026.jsonl';after='Evidence/native-online/healer-barrier-final-native-20261026.jsonl'}
    status=@{nativeBarrierComponentImplemented=$true;liveNoncriticalScholarComponentVerified=$true;allEightNormalSkillInputOwnershipComplete=$false;sageAndCriticalLayersLiveValidated=$false;retailNumericAndRoundingCalibrationAccepted=$false;retailOverwriteAndPriorityAccepted=$false;bellLiveIncomingEventBound=$false;allJobNativeOwnershipComplete=$false;fullDutyOrdinaryNumericAccepted=$false}
    remaining=@('Normal action input/resource/cast and group-target ownership for all eight spells','Live SGE/critical-layer verification and observed replacement/absorption order','Broken-shield resource reactions and Bell confirmed incoming-event binding','Divine Caress early-break regeneration, fairy targeting/range and HP-threshold healing','Current-CN numeric/timing calibration and full ordinary DSR verification')
    documentation='Sources/Combat/MECHANISM-ADDITIONS.md'
    sourceHashes=@($sourcePaths|ForEach-Object {@{path=$_;sha256=(Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash}})
}
$reportPath='Evidence/native-online/healer-barrier-native-followup-20261026.json'
Save-Json $reportPath $report
$checkpoint=Read-Json 'Evidence/native-online/checkpoint.json'
$checkpoint.status='native-healer-barrier-component-deployed-normal-job-action-ownership-incomplete'
$checkpoint.nowUtc=$report.utc
$checkpoint.nextWork='Connect the eight barrier components to normal skill input, resources/casts and group targeting; verify live Sage and critical layers and absorption/overwrite priorities; bind actual incoming/broken-shield job reactions. Preserve existing mechanics, exclude BLU, retain version profiles. The fixed SCH component fixture is not complete skill ownership.'
$checkpoint|Add-Member -Force -NotePropertyName nativeHealerBarriers -NotePropertyValue @{report=$reportPath;runtimeId=$status.runtimeId;assemblySha256=$assembly;standardJobs=21;excludedJobs=@('BLU')}
Save-Json 'Evidence/native-online/checkpoint.json' $checkpoint
$latest=Read-Json 'Evidence/native-online/dsr-native-validation-latest.json'
$latest.Utc=$report.utc;$latest.RuntimeId=$status.runtimeId;$latest.NativeAssemblySHA256=$assembly;$latest.ProcessStartUtcTicks=$ticks
$latest|Add-Member -Force -NotePropertyName NativeHealerBarrierFollowup -NotePropertyValue $report
Save-Json 'Evidence/native-online/dsr-native-validation-latest.json' $latest
$requirements=Read-Json 'Sources/Product/confirmed-requirements.json'
$requirements.allJobsCombatCore.currentScope.report=$reportPath
Save-Json 'Sources/Product/confirmed-requirements.json' $requirements
([pscustomobject]$report)|Select-Object utc,native,tests,restoration|ConvertTo-Json -Depth 8
