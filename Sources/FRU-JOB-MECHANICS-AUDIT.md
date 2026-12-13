# FRU job mechanics audit

## 1. Scope and status — 2026-12-13 JST

Static source review of the Lv.100 i735 encounter. The existing working copy already contained FRU edits. This record covers only the changes described below. No build, test execution, installation, client run, freeze or acceptance was performed. No claims of completion, zero deaths or unchanged throughput follow from this review.

## 2. Changes and evidence

- `Encounter/FruUsurperSequence.cs` and `Encounter/FruPositioning.cs` add a player-only hold in the encounter-owned Diamond Dust event scope. `FruP2DiamondDustAi.FaceAwayFromGaze` stops and faces once at +39.90. `FruP2DiamondDustScenario` puts the original at GazePosition at +32.75 and places the helper at that same point at +39.93. Shining Armor starts at +40.05. `GazeEffect.Apply` checks actual placement at resolution. The 0.4 s damage delay defers the consequence. The encounter now uses the original's position after the stop, corrects again at +40.01 and sets the remaining hold to IceStart (+40.17) minus elapsed time. No new walk order, forced reposition, gaze exemption or standalone AI change. The existing player tick maintains stationary facing. Both callbacks require a driven player free to turn. The scheduler owns the start. Elapsed subtraction only determines expiry and remaining duration, so a rounded value just below 39.90 cannot discard the first turn.
- `Encounter/FruPartyCombat.cs` checks movement ownership before directional dash selection and submission. The native party ability guard rejects non-self targets during a facing hold. A self dash could previously turn before that check. `RouteDashFacing` now rejects the hold, tether interception and pending LB in addition to forced motion, movement lock and Thin Ice. Existing destination, heading, collision and arena checks remain. Rejected recorded dashes are discarded by the existing due loop. `RecoverMelee` uses the same movement ownership check plus its existing live route, LB, departure, range and cast guards.
- `Encounter/FruPlayerCombat.cs` holds Crimson Cyclone during travel or mechanic ownership even when caster mobility is enabled. Other spells retain their own policy. Stationary automatic pet recovery and player countdown spells now check interception, forced motion, departure and travel budget before requesting the action. Countdown spells require hostile metadata and actual reach to the exact countdown actor. The original precast window remains mandatory.
- AST and SGE retain the existing injury threshold and action priority. Where a known self-centred area would miss every identified injury, try the next eligible group action and then a single heal on the lowest HP fraction if needed. This uses the shared hitbox range approximation. Unknown radii retain existing behavior. No potency or settlement changes.

## 3. Phase boundaries reviewed

| Phase | Source evidence and remaining risk |
| --- | --- |
| P1 | `FruFatebreakerSequence.CanRecoverMelee` gates recovery by time and resolved stacks. `Preparation` uses seat targets for shields, partner and mudras, and Fatebreaker for RDM, SCH and WHM precasts. `CanPrecast` checks actor identity and cast end. Confirm native target binding during the pull frame. |
| P2 | `FruUsurperSequence.Tick` admits chase before +19.77, after Ray until +85.87 and from +175.08. The Dust changes above use block-relative time. Verify timing under frame stalls and confirm the first slide. |
| P2.5 | `FruIceSequence.LightForSeat`, recorded Light/Veil selection and alternate targeting remain distinct. No generic melee recovery call. Check reachable adds and bait routes per seat. |
| P3 | `FruOracleSequence` limits opener recovery to [4, 7.24). Relativity starts at +7.36. `FruP3UltimateRelativityAi` already prepares a player-facing hold. Confirm the final Shadoweye angle at stun. |
| P4 | `FruJointSequence` enables recovery after final Afah release and excludes pending Afah. Direct attacks can rebalance originals. Recorded DoTs retain assignments. Addle can redirect to casting Joint Usurper for 40249. Verify both debuff snapshots and HP balance. |
| P5 | `FruPandoraSequence.Tick` admits recovery at [0.22, 3.78) or while the enrage caster exists. Check remaining routes, mitigation, real death and ending in an ordinary pull. |

## 4. Job coverage — 21 static paths

`FruRecordedParty.Jobs`, `UsesAlternateRotation`, `AcceptsAlternateRecording`, `TryInput` and the separate Dragoon kit define the following paths. Grouping indicates shared checks, not equivalent mitigation.

| Jobs | Checks and gaps |
| --- | --- |
| DRK, PLD | Recorded tanks. Provoke source and target, Benison and Adloquium donor seat, Passage rear coverage and channel cancellation. NPC Passage can turn its caster. Check overlap with gaze events. |
| WAR, GNB | Alternate tank inputs retain 7533, 7535, 7531 and MT LB. Job-specific substitutions require per-hit evidence. |
| WHM, SCH | Recorded healing, funded attack and upcoming assignment checks, confirmed 297 donor before Deployment, P4 vulnerable target selection. Verify actual shields at impact. |
| AST, SGE | Reactive healing and reach change above. The alternate recording filter does not transfer WHM or SCH support spells. Preventive coverage remains unproven. |
| NIN | Recorded seat A. 2259/18806/18807 preparation, mudra remapping, Ten Chi Jin checks, 25778 fallback and phase-specific burst retries. See section 4.2 for both Raiju variants. |
| RPR | Recorded seat B. Death's Design before Gluttony, Perfectio retry and 24401/24402 route bearings. Verify delayed input ordering. |
| MNK, SAM, VPR | Alternate melee. Check Feint, melee recovery, SAM departure and VPR remaining target window. Verify native movement for target-bound attacks. |
| DRG | NPC jump departure guard and equipped player kit are separate. Player Feint confirmation and kit attack reach reviewed. NPC guards do not prove native kit jump safety. |
| DNC | Recorded partner -5, steps on self, 16010 route and heading. Confirm partner after a melee swap. |
| BRD, MCH | Alternate ranged. Recorded 16012 maps to 7405 or 16889 on self. Verify party coverage when spread. |
| RDM | Recorded countdown 25856, melee departure and range checks. See section 4.2 for Corps-a-corps. |
| SMN | Countdown 3579, pet recovery, mobile casting versus Cyclone and Addle weave during Demi. Verify pet presence and delayed mitigation. |
| BLM, PCT | Countdown 152 and 34688, Ley Lines placement and landscape destination, alternate Addle. Check field departure and return windows. |

### 4.1. Existing roster boundaries and raid timing

`FruRecordedParty.Roster` supplies DRK, PLD, WHM, SCH, NIN, RPR, DNC and RDM as recorded seats. `NpcControlService.Formation.Choices` additionally permits DRG, SAM and VPR in the melee seats, BRD and MCH in physical ranged, and BLM, SMN and PCT in caster. Player DRG uses the kit path. WAR and GNB (MT), AST (H1), SGE (H2) and MNK (melee A) are player-only through the normal FRU setup. These five alternate rotations require `SimPlayer`. No roster choices changed.

`Encounter/FruPartyProfile.cs` removes the unreachable H2 AST fallback. `PartyPresets.SkipRoleForJob` assigns AST to H1 in place of WHM. `FruPartyCombat` resolves the equipped job independently for each input seat. `CombatRaidBurstPlanner.IsTeamBuff` recognizes SCH 7436 directly on H2 and has no WHM anchor. H1 AST can use that shared window via `WindowState`, but `GroupWindows` takes the first anchor of a cluster with gaps of at most 20 seconds. There is no special H2 preference. H2 SGE cannot borrow 7436. The change preserves legal roster timings and adds no Divination anchor.

### 4.2. Targeted attacks and route ownership — 2026-12-13

Static disposition for NIN, RDM and player DRG. No explicit attacker relocation or navigator replacement was found on these attack paths. No additional movement veto, damage change or test for a new veto was introduced.

| Action | P1 | P2 | P2.5 | P3 | P4 | P5 | Total recorded inputs |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| NIN 25777 Forked Raiju | 1 | 0 | 1 | 1 | 0 | 0 | 3 |
| NIN 25778 Fleeting Raiju | 7 | 7 | 2 | 6 | 5 | 12 | 39 |
| RDM 7506 Corps-a-corps | 5 | 6 | 2 | 5 | 5 | 9 | 32 |

Counts come from phase and action columns in `Sources/Encounters/Fru/party-inputs-100-v1.json.gz`. They describe the reference inputs before retries, replacements and admission. Player DRG uses a separate live kit.

- `FruPartyCombat.TryInput` submits targeted player requests via `RequestPlayerInput` and NPC actions via `SubmitNpc`. `CombatNavigationActions.IsDirectionalDash` selects only 16010, 24401 and 24402 for route bearings. Neither Raiju nor 7506 takes that branch. The model path in `CombatJobModelBridge` builds damage and action markers and emits the non-ground hit at `emissionActor.Position` with a separate animation target. The target ID does not supply a new player position. No new check suppresses ordinary moving attacks.
- `ClientCombatEdenDragoon.CanJump` already checks melee reach, available weave time, `PlayerMustTravel` and planned departure for 16478, 96 and 16480. `PlayerMustTravel` reads `HasTravelToDestination`, allowing an already reached navigation goal. The checks are local to jumps. `DragoonKit` supplies locks of 0.8, 0.8 and 1.5 seconds respectively and grants follow-up statuses. `PlayerActionServer` sends `proxy.Position` and the animation target separately, then applies damage and grants. These definitions contain no relocation callback or extra movement effect.
- `ClientCombatPlayerAi.SubmitPlayerPartyAbility` guards hostile requests during facing holds and calls native `ActionManager.UseAction`. `BattleCharaProxy.ReceiveActionEffect` passes the effect to native `ActionEffectHandler.Receive`. Managed source cannot establish whether the client itself translates the actor during an animation. Native trajectory and input lock behavior remain unverified. If field evidence becomes available, compare actual player coordinates and the retained navigation goal before and after each accepted sequence against expected walking motion. A visual jump alone is insufficient evidence of lost positioning.

## 5. Offline selection and limits

New file `Native/Runtime/tests/AnoMech.Tests/Scenarios/Fru/FruJobMechanicsAuditTests.cs`. Select `FullyQualifiedName~AnoMech.Tests.FruJobMechanicsAuditTests` or append a dot and a method name below. The 30 declared cases are unexecuted.

| Method | Cases | Boundary |
| --- | ---: | --- |
| `FirstCyclonicWithDrivenSummonerSurvivesConfirmedHits` | 2 | P1 seeds 1079 (40149 spread) and 1077 (40147 pairs). GodMode off. Assert live DRK/PLD/WHM/SCH/NIN/RPR/DNC/SMN seat order, NPC AI and driven SMN with profile HP. Frame 816 checks eight 40145 hits, eight empty 40146 cones, circle membership and pending circle damage. Frame 846 requires unprotected per-seat impact receipts, actual HP loss per damaging action and eight surviving original actors. This exercises automated movement in the offline scenario, without native client rotation evidence. |
| `DiamondDustRetriesLateTurnAndReleasesForIce` | 4 | NIN, RPR, DNC, SMN. Start one float below 39.90, inject a late turn, check recovery and tick expiry, reject manual control. Calls the encounter helper in a fixture, not the full P2 schedule. |
| `FacingHoldBlocksAlignedDashWithoutReplacingRoute` | 3 | DNC and both RPR bearings with an otherwise valid route before and after the hold. |
| `FacingHoldSurvivesLostWalkOrder` | 7 | Six melee and a ranged control. Drop a walk order, hold facing, release, then preserve a new assignment. |
| `SummonerMobileCastDoesNotAuthorizeCycloneOnRoute` | 1 | Selection predicate for travel, hold and follow-up action. |
| `ChainAnchorRequiresScholarInShieldSeat` | 2 | Synthetic Pandora inputs with AST + SCH or WHM + SGE and a separate RDM window. |
| `AlternateSeatRetainsAssignedMitigation` | 11 | Recording eligibility only. Does not demonstrate application or uptime. |

No direct new cases cover healer action selection, pet requests, target binding or full timeline dispatch. No shared, manual, standalone, upstream, damage, HP gate or victory logic edits. A full job-by-phase field matrix, CN comparison, frame timing and final continuous acceptance remain open.
