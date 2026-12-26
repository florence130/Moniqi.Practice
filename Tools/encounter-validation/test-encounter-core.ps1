[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$TestAssembly,
    [Parameter(Mandatory)][string]$ResultsDirectory
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../Use-ProjectCache.ps1')
$assembly = Get-Item -LiteralPath $TestAssembly
$plugin = Get-Item -LiteralPath (Join-Path $assembly.DirectoryName 'tataruhelper.dll')
if ([Reflection.AssemblyName]::GetAssemblyName($plugin.FullName).Name -cne 'tataruhelper') { throw 'Unexpected assembly identity.' }
$out = (New-Item -ItemType Directory -Path $ResultsDirectory -Force).FullName
$trx = Join-Path $out 'encounter-core.trx'
if (Test-Path -LiteralPath $trx) { throw "A result already exists in $out. Choose a fresh results directory." }

# Selections are checked against actual TRX results. A renamed fixture cannot silently drop coverage.
$selection = @(
    'TrainingUnificationSmokeTests', 'EncounterPresentationTests', 'PracticeMarkerTests', 'PracticeMarkerRoomTests',
    'RoomClockTests', 'LanSceneTests', 'DragonsongRoomPlaysEveryPhaseOnOneHostRun', 'OnlyHostCanPullAndWipeRearmsBothSeats',
    'LanRepairThenEdenTransitionAndRetryKeepOneHostTimeline', 'ResentCastKeepsItsHostDeadlineThroughModelLoading',
    'LanNativeSignsRemapSeatsAndBossWithoutEchoingOrTouchingWaymarks',
    'EdenControlTransferPreservesTheSeatAndMedicineCooldown', 'DragonsongHandoverFinishesAnAcceptedCastOnItsOriginalOwner',
    'CombatAllJobsManualInputTests', 'CombatManualFollowupTests', 'ManualRecastTests',
    'IndependentArenaRunsTheSelectedBardThroughItsSongCycle', 'SharedAttackTargetRechecksTheCurrentRosterAndWeaponReach',
    'NpcBlackMagePlacesLeyLinesAtItsDisplayedPosition', 'PartyCastObservesDisplacementWithoutNavigation',
    'ManualHealerRestoresHealthToTheChosenPartyMember', 'ManualJobDamagesTheOriginalBoss', 'ManualSummonerDealsDamageThroughItsOwnSolarBahamut',
    'SolarBahamutInheritsTheOwnersSnapshottedMedicineBeforePetScaling',
    'EquippedBlackMageCompletesItsFireCycleAndUsesItsOwnLeyLines', 'CombatDsrLeyLinesTests',
    'BlackMageBanksEarnedPolyglotForAReachableWindowWithoutLosingAGcd', 'BlackMageUsesTheIceParadoxWeaveBeforeSpendingFirestarter',
    'BlackMageUsesTheLastAmplifierWeaveAndSpendsItsEarnedAttackBeforeRelease', 'BlackMageCarriesOneLeyLinesChargeIntoReachableRaidBuffs',
    'BlackMagePrefersFireOverAtMostTwoThunderTicksWhenItCanLand', 'TwoMinutePartyBuffRespectsTheNextWindowAndTheCurrentTargetDeadline', 'ReaperUsesReadyGluttonyInTheSameSoulWeaveAcrossTargets',
    'SamuraiUsesCurrentFukaRecastAndKeepsFullSenDuringForcedMovement', 'SamuraiRestoresFugetsuWhenGetsuOutlastsItsBuff', 'BlackMageCanWeaveAnInstantIceEntryAfterSpendingItsFireAndManafont',
    'ModelRecoveryWakesTheNextNpcDecisionWithoutClaimingAPlayerWeave',
    'BlackMagePreparesAnInstantWhenScheduledTravelCutsTheNextFireCast', 'SamuraiBladeRouteReservesOnlyTheTimeLeftAfterPlayerTravel',
    'BlackMageUsesFirestarterForAMovingGcdThatWouldOtherwiseBeEmpty', 'SamuraiSpendsExistingTendoBeforeUsingAnotherMeikyoCharge', 'SamuraiUsesTwoSenToEarnShohaWhenMidareCannotLand', 'BlackMageUsesAmplifierDuringDowntimeOnlyWithRoomForNaturalStacks',
    'DancerCanSpendOnlyOneDawnPerTechnicalFinish',
    'DancerTwoTargetFillerRespectsTheActiveCombo', 'DancerSpendsEitherEarnedProcBeforeAnOrdinaryComboButton', 'OrdinaryMeleeAndDanceCombosFollowTheJobAcrossTargets',
    'MeteorCheckpointStartsWithCarriedGaugeOnlyOnDirectEntry', 'ContinuousP5KeepsTheGaugeEarnedInRescue',
    'LeyLinesFactorySelectsActualNumericalP1AndContinuousOriginalGroundPlan', 'EquippedMachinistCanLandBlazingShotsAfterHyperchargeAtOracleCheckpoint',
    'EquippedFollowUpConsumesItsVisibleGrantOnOriginal', 'EquippedDefenseReachesItsRecipientAndExpires',
    'EquippedAlternateUsesItsOwnRepeatedAttacks', 'ReplacementCasterEarnsItsOwnStatusAndHitsTheOriginal', 'ReplacingEitherMeleeRetainsTheAssignedMedicineAndD1LimitBreak',
    'PlayerMeleeLimitBreakRequiresACompletedCastOnTheOriginalPandora', 'ARefusedProcYieldsToALegalWeaponskillOnlyWhenTheGcdIsReady',
    'CombatPositionalTests', 'PositionalPotencyRequiresTheRealComboForItsComboTier', 'FangAndClawGetsItsFlankPotencyWithoutAPose',
    'Ninja90UsesTrickFromEitherSideWithoutSpendingTrueNorth', 'P1DragoonKeepsTrueNorthAndLandsTheRearComboFromTheFront',
    'SnapPunchGetsItsFlankPotencyAfterTheRealFormSequence', 'CnConditionalPotenciesReachNativeHpWithoutChangingPriorContracts',
    'CnConditionalReaperKeepsEnhancementSeparateFromBase',
    'WhiteMageSpendsRipeLilyOnlyInOwnedAttackSlots', 'WhiteMageUsesEarnedGlareChargesInAnyAttackWindow',
    'CombatAttributeTimelineTests', 'CombatRaidBurstPlannerTests', 'DirectHealAmountCriticalFlagAndConfirmedHealthAgree',
    'ConfirmedEnemyDamageTests', 'NpcHealingClosedLoopTests', 'OwnedShieldIncomingIntegrationTests',
    'NativeHealerBarrierTests', 'NativePercentBarrierTests', 'DragonsongAudioMotionTests',
    'DragonsongPhaseEndingTests', 'FruPresentationTests', 'MechanicTeachingTests', 'BgmPlaybackReadbackTests',
    'OrdinaryRaidwideRemovesActualHpFromPlayerAndAllSevenBots', 'AutoAttackTakesTankHpInsteadOfOnlyShowingFlytext',
    'JointAkhMornUsesOnlyItsOwnBossAtTheFourPlayerSnapshot',
    'FourSharesSnapshotTheOriginalFeintAndEachRecipientsDefenses', 'RecordedEdenDosesUseFedBaselineAndOnlyBoostSnapshottedHits',
    'PlayerPressRequiresItsAcceptedSequenceAndOriginalBossWindow',
    # The retired kit handler no longer owns a second weapon clock. Require both ownership and live swings.
    'EquippedDragoonUsesOneClockAndDropsRetiredTargets', 'DueSwingStillHitsOnceThenUsesTheFullWeaponDelay',
    'ManualSwingsStartStopAndResumeWithOrWithoutAnOpeningButton', 'EquippedPhysicalRangedRequestsOwnShotsOnTheOriginalBoss',
    'SummonerPhysickIsScopedToOwnedNumericSessions', 'SummonerPhysickHealsOnlyTheSelectedAlly', 'GuestPhysickReleasesOnceOnTheSelectedHost',
    'CarriedBurstRespectsActualCooldownsAndKeepsAssignmentsAtTheirOwnTime', 'EquippedPictomancerSpendsItsOwnStarryMuseOnTheOriginalBoss', 'AlternateMeleeUsesItsOwnLevel100ActionsAndD2Assignments', 'SamuraiContinuesPastTheOpenerWithOnlyPresentedSenAndEarnedFollowUps', 'EquippedNinjaPresentsEachConfirmedSignAndLandsTheOpeningSuiton', 'EquippedDancerCompletesPresentedStepsAndHitsBothOriginals', 'SourceJobGaugeMirrorTests', 'FreshNinjaUsurperPartyUsesItsSecondBurstAndReachesOracle', 'SamuraiJointCheckpointShieldsThePartyBeforeFirstMornAfah', 'BothCrystallizeWingsConsumeBarriersAndHealthAtImpact',
    'HallowedWingsHitsOnlyItsHalfAfterTheTankDrag', 'SteeredDragoonClearsBothPolarizingEchoSequencesAndJoinsEachAkhMorn',
    'BothRedMirrorsResolveBeforeBanishAndTheMeleeReturn', 'CombatNavigationActionTests',
    'ManualDragoonSurvivesCrystalRays', 'EdenBoundaryChecksDancersClientContact', 'AssignedAdloquiumGetsSwiftcastAndDeploysToTheDps',
    'BlastburnEndsTheApproachWhenItDisplacesThePlayer', 'AbsoluteZeroAllowsOnlyFullPartyHealingSlotsBeforeTheHpCheckIsMet'
)
$filter = ($selection | ForEach-Object { "FullyQualifiedName~$_" }) -join '|'
$filter | Set-Content -LiteralPath (Join-Path $out 'filter.txt')
$lock = [Threading.Mutex]::new($false, 'Local\MoniqiEncounterCoreTestHost')
try {
    try { $locked = $lock.WaitOne(0) } catch [Threading.AbandonedMutexException] { $locked = $true }
    if (!$locked -or (Get-Process testhost* -ErrorAction SilentlyContinue)) { throw 'Another test host is active.' }
    $pluginHash = (Get-FileHash -LiteralPath $plugin.FullName).Hash
    $assemblyHash = (Get-FileHash -LiteralPath $assembly.FullName).Hash
    & dotnet vstest $assembly.FullName "--TestCaseFilter:$filter" '--Logger:trx;LogFileName=encounter-core.trx' "--ResultsDirectory:$out" -- NUnit.NumberOfTestWorkers=0 *> (Join-Path $out 'test.log')
    $exit = $LASTEXITCODE
    if (!(Test-Path -LiteralPath $trx)) { throw 'The test host did not write a TRX result.' }
    [xml]$report = Get-Content -LiteralPath $trx -Raw
    $methods = @{}
    foreach ($definition in $report.TestRun.TestDefinitions.UnitTest) {
        $methods[$definition.id] = $definition.TestMethod.className + '.' + ($definition.TestMethod.name -replace '\(.*$', '')
    }
    $results = @($report.TestRun.Results.UnitTestResult)
    $groups = [ordered]@{}
    foreach ($key in $selection) {
        $cases = @($results | Where-Object { ($methods[$_.testId] -split '\.') -ccontains $key })
        $groups[$key] = @{total = $cases.Count; passed = @($cases | Where-Object outcome -eq 'Passed').Count}
    }
    $gaps = @($groups.Values | Where-Object { !$_.total -or $_.total -ne $_.passed })
    # Check the actual names so duplicate results cannot hide a missing job, level or scene.
    $manualNames = @{}
    foreach ($result in $results) {
        $fixture = ($methods[$result.testId] -split '\.')[-2]
        $manualNames["$fixture/$($result.testName)"] = $true
    }
    $missingManual = @(foreach ($job in 'PLD','WAR','DRK','GNB','WHM','SCH','AST','SGE','MNK','DRG','NIN','SAM','RPR','VPR','BRD','MCH','DNC','BLM','SMN','RDM','PCT') {
        foreach ($level in 90,100) {
            foreach ($family in 'Input','Area','Group','Role') {
                $name = "Manual${family}_${level}_${job}"
                if (!$manualNames["CombatAllJobsManualInputTests/$name"]) { $name }
            }
            if ($job -in 'WAR','DRK','WHM','SCH','AST','MCH') {
                $name = "ManualFollowup_${level}_${job}"
                if (!$manualNames["CombatManualFollowupTests/$name"]) { $name }
            }
        }
        foreach ($scene in 'Training90','Training','Eden') {
            $name = "ManualRecast_${scene}_${job}"
            if (!$manualNames["ManualRecastTests/$name"]) { $name }
        }
    }
    foreach ($reason in 'too-early','no-commit','new-window','wrong-target','interrupt','insufficient-mp','duplicate','abandoned-replaced') {
        $name = 'InvalidOrRepeatedRequestCannotSpendTwice("' + $reason + '")'
        if (!$manualNames["ManualRecastTests/$name"]) { $name }
    })
    $passed = ($exit -eq 0 -and !$gaps.Count -and !$missingManual.Count -and
        $results.Count -gt 0 -and
        @($results | Where-Object outcome -ne 'Passed').Count -eq 0 -and
        $pluginHash -eq (Get-FileHash -LiteralPath $plugin.FullName).Hash -and
        $assemblyHash -eq (Get-FileHash -LiteralPath $assembly.FullName).Hash)
    [ordered]@{passed=$passed; cases=$results.Count; pluginSha256=$pluginHash; testAssemblySha256=$assemblyHash; groups=$groups; missingManual=$missingManual} |
        ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $out 'regression.json')
    if (!$passed) { throw "Incomplete or failed encounter core regression. See $out." }
    Write-Output "$($results.Count) encounter core checks passed."
} finally {
    if ($locked) { $lock.ReleaseMutex() }
    $lock.Dispose()
}
