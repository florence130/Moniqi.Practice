# Dragonsong job and mechanic audit

## 2026-12-13 JST • Change summary

Static review of P1 through P7. The selected full-duty strategy now repeats the P2 and P5 gaze turn and the P3 directional jump turn immediately before sampling facing. The existing P5 NPC correction now includes the debug-controlled local player. No build, test execution, installation or live run was performed. This record gives no acceptance credit.

### Evidence and boundaries

The December 13 PracticeClient log records ShieldHealer releasing Physick on PhysRangedDps at 13:02:04.311 after the initial P5 turn. The gaze resolved at 13:02:04.612. The next cast at 13:02:05.307 followed that snapshot. The death at 13:02:05.618 reports King Thordan and the gaze. This supports a release turning the healer before the gaze. No matching P2 or P3 death was established.

`EnemyActionHandler` can face the caster toward its target on release. `GazeEffect` reads the current placement during resolution and death follows later. Starting combat or reserving a new cast does not cancel an earlier release. The P2 and P5 pre-turns leave 0.6 and 0.4 seconds respectively. P3 checks new casts and support selection, but a pending release or movement between the last AI update and the jump can still change rotation. The new turns share the snapshot callback. No action is cancelled and no hit list, damage, position or tower calculation is overridden.

Each additional turn requires a selected strategy, matching phase, `SourceOwnsActions` and `SourceOwnsP1Support`. The latter flag is assigned by `ClientCombatRuntime` across phases. Only live AI-enabled party NPCs and local `SimPlayer` with `DebugBotControl.Enabled` qualify. `SimulatedMotion` changes simulation rotation. `PlayerMotion` writes the current position with a new rotation and reads the native proxy back. Native same-frame readback remains unverified. `RemoteMotion.TurnTo` ignores orders and even a bot-driven `SimNetworkPuppet` fails the explicit local gate. Initial turns and standalone strategy logic remain in place.

### Phase review

| Phase | Paths reviewed and outcome |
| --- | --- |
| P1 and P1.5 | Knights returns, interrupt reach, DRG movement window and landing checks, Pure of Heart support deadlines. No further facing-dependent hit found. |
| P2 | Strength positioning, Sanctity swords and meteors, Ultimate End caster movement deadlines. At 17.7 s recompute the existing two-source heading before both casts, keeping the 17.1 s turn. |
| P3 | Dive movement, cast reservations, observed statuses, wheel and tower positioning. At 30.30, 40.29 and 51.31 s refresh only current forward and backward assignments before sampling the wave. Preserve life, context and order checks, high jumps and the signed 14-yard offsets. Resolution notifications dispatch at world tick end. |
| P4 and P4.5 | Eye selection, inner position, recovery range, soul targeting and intermission support. Mirage Dive copies rotation to the drake, with no player gaze predicate in its effects. |
| P5 | Wrath baits and twisters, Death gaze at 39.3 s, meteor target ownership, ranged LB line and impact, healer positioning. Keep the 38.9 s turn. The recorded death predates meteor damage checks. |
| P6 | Dragon reach and target choice, Wings, Vow returns, early healer positioning and Plume windows. Five WHM steps now follow the assigned tank seats. |
| P7 | Exaflare, Trinity, Akh Morn and Gigaflare departure timing, melee reach, caster arrival and final movement forecast. No additional player-facing snapshot identified. |

### P6 Plume recipient correction

The default DRK or GNB player takes the WAR main tank seat. The previous WHM plan filtered by job before ranking seats, so a missing WAR left three main tank steps without a recipient. A missing PLD similarly lost two off tank steps. Swapped jobs could receive the opposite seat's support. This is a code-path finding. No field death was attributed to it.

Both Wings assignments use tank seats. The plan now captures the tank occupying each assigned seat and rechecks identity, seat and job through reservation. An invalid seat cannot borrow the other tank. The WAR main tank and PLD off tank reference retains its keys, actions and preferred times. Divine Benison goes to the off tank at 40.5 and 109 seconds and the main tank at 112 seconds. Aquaveil goes to the main tank at 46 and 114 seconds. Range and life checks, distance-based Wings targeting and the separate WAR/PLD defense sequence remain unchanged.

Filter `FullyQualifiedName~AnoMech.Tests.DragonsongP6PlumeTankSeatTests` selects 19 intended cases. `BothPlumesFollowTankSeats` checks five actual target resolutions for each of 16 ordered NPC pairs including duplicates. `DefaultPlayerTankKeepsFrozenRecipientUntilJobChanges` checks reservation invalidation for DRK and GNB. `InvalidMainSeatCannotBorrowWarriorFromOffTank` checks refusal of a non-tank. Retain `FullyQualifiedName~AnoMech.Tests.DragonsongP6PlumeSupportPlanTests` for reference regression. Neither suite was run. Actual action delivery, cooldown availability and survival across compositions remain unverified.

### Job coverage

The catalog and i605 preset review covers 21 jobs. The common cast and movement paths were reviewed by family. The recorded eight seats use WAR, PLD, WHM, SCH, two DRG, BRD and BLM. They do not provide 21 individual timelines.

| Jobs | Review scope |
| --- | --- |
| PLD WAR DRK GNB | Actual-job melee reach, tank seats, swaps and targeted mitigation recipients |
| WHM SCH AST SGE | Targeted release facing, support ownership, range and moving casts. WHM and SCH have reference windows. |
| MNK DRG NIN SAM RPR VPR | Actual-job melee classification, approach and attack reach. DRG has a separate movement policy. |
| BRD MCH DNC | Physical ranged job seat, meteor LB line, targeting and release timing |
| BLM SMN RDM PCT | Cast movement budget, target range and pending release. BLM has additional recorded timing. |

### Offline handoff

Filter `FullyQualifiedName~AnoMech.Tests.DragonsongJobMechanicFacingTests`. The new fixture contains 13 intended cases. `P2SanctityGazeAfterLateTurn` and `P5DeathGazeAfterLateTurn` inspect both actual action snapshots and lethal outcomes. `P3DiveSnapshotsBothArrowsAfterLateTurn` inspects all three first-wave drake headings. Each runs four combinations covering managed seats, manual takeover, disabled NPC AI and unowned simulation. The fixture injects a late rotation at equal scheduler time and temporarily sets ownership for the callback. It does not replay the original heal. `AllJobsUseActualJobForReachAndExcludeRemoteFacing` checks preset lookup, melee classification with mismatched seats and remote order rejection across the catalog.

Remaining gaps include native proxy timing, actual low-frame scheduling, a real queued heal, P3 waves two and three under interference, swapped rosters and job-specific displacement, mitigation and healing reach, meteor throughput, and continuous completion. No shared combat or controller file was edited.

### Files in this change

Under `Native/Runtime/AnoMech/Scenarios/Dragonsong/` the edits are limited to the following files.

- `DragonsongFight.P6SupportPlan.cs`
- `DragonsongHelpers.cs`
- `P2SanctityOfTheWard/DragonsongP2SanctityOfTheWardMoguAi.cs`
- `P2SanctityOfTheWard/DragonsongP2SanctityOfTheWardScenario.cs`
- `P3DiveFromGrace/DragonsongP3DiveFromGraceMoguAi.cs`
- `P3DiveFromGrace/DragonsongP3DiveFromGraceScenario.cs`
- `P5DeathOfTheHeavens/DragonsongP5DeathOfTheHeavensAi.cs`
- `P5DeathOfTheHeavens/DragonsongP5DeathOfTheHeavensScenario.cs`

New files are `Native/Runtime/tests/AnoMech.Tests/Scenarios/Dragonsong/DragonsongJobMechanicFacingTests.cs`, `Native/Runtime/tests/AnoMech.Tests/Scenarios/Dragonsong/DragonsongP6PlumeTankSeatTests.cs` and `Sources/DSR-JOB-MECHANICS-AUDIT.md`.
