# Combat automation source review

## Current execution direction — 2026-11-13

The user has resumed combat/planning implementation and reaffirmed a normal-strategy DSR clear.
BossMod is the primary adaptation candidate; WrathCombo and RotationSolverReborn are comparison
sources. The first required integration slice is an actual pinned upstream BLM decision module
against an owned simulator90 actor, not another local priority-table approximation.

The retained BossMod commit also contains `BossMod.Autorotation/Standard/kage/BLM.cs` and
`BossMod.Autorotation/Standard/xan/Casters/BLM.cs`. The former exposes opener, Thunder, Ley Lines,
Manafont, movement and downtime strategies. Reading its `Execute` and shared manager shows
client gauge/countdown access; the shared module also reads level/quest-unlock services.
These must become per-actor read boundaries with original action admission and receipts.
Never fabricate account unlocks or treat the module's maximum level100 as a selected100 contract.
No adapter, plugin installation, CN binary compatibility or eight-actor control is accepted yet.

Current upstream READMEs were checked: BossMod documents rotation, cooldown plans and movement
AI; WrathCombo and RSR document automatic rotation. `ffxivcode/AutoDuty` is archived and redirects
to `erdelf/AutoDuty`, whose documented scope includes dungeon paths and Duty Support/Trusts/
Squadrons with rotation/navigation dependencies. This does not establish a DSR simulator clear.
The original source inventory and fixed identities below remain historical research evidence.

Reviewed on 2026-11-08 in response to the user's request to study mechanic avoidance and job rotations. This is research only. No runtime source, pinned job engine, selected job contract, installed binary or game state is changed by this review. It does not authorize resuming the earlier full-duty development goal. Previously queued processes and their dated results are outside this review's acceptance scope.

## Sources and scope

`source-index.json` records fixed commits, upstream Git blob IDs, source URLs and SHA256/byte counts for the locally retained text. The snapshots contain selected source files and available license texts, not repository clones or client assets. Text is normalized to LF for storage; local hashes are not a claim of byte-for-byte identity with the original Git blobs. The review follows the methods listed below, rather than claiming a complete audit of every retained file or job.

| Project | Fixed commit | Paths followed |
|---|---|---|
| awgil/ffxiv_bossmod | `6e410ef8bb912fc70e3c1f97eedfb77a7dc4dfc0` | AIHints, navigation, movement/casting, action queue, plan execution, VeynWAR, shared stack/spread/towers/knockback, Xan healer AI and the DSW2 meteor component |
| PunishXIV/WrathCombo | `1e64c866c937d9c1d7d246824d80e9361fb626ce` | WAR/WAR_Helper and AutoRotationController queue/weave decisions |
| FFXIV-CombatReborn/RotationSolverReborn | `a560469db6f67d26cedee4373b38a0af7f3b3944` | WAR_Reborn, base WAR settings, CanUse/BasicCheck, cooldown and target checks, CustomRotation.Invoke and ActionUpdater |
| ffxivcode/AutoDuty | `53f4e7400f9791f4534f803a2ec2d2ff709375ba` | README, actual route/navigation and rotation-plugin calls in AutoDuty.cs, IPC subscribers and MovementHelper |

These are the inspected revisions, not a promise that their rules match installed CN build `2026.10.06.0000.0000`. WAR is the concrete rotation case study; this review does not establish all21 job policies. Existing pinned XIV in the Shell sources and existing DSW reference commits retain their own authority and are not replaced.

## What the source actually does

### Mechanic constraints feed movement and casting

BossMod `AIHints` represents forbidden geometry with activation times, goal-position scoring, temporary obstacles, facing constraints, predicted damage, target priorities and casting limits. `NavigationDecision.Build` rasterizes the relevant hints and invokes ThetaStar; its result includes the next waypoints, time to goal and `LeewaySeconds`. This permits decisions based on when a region becomes dangerous, instead of checking only whether the destination is safe now.

`NormalMovement.Execute` consumes that navigation result and updates `Hints.MaxCastTime` and `ForceCancelCast`. The movement and action layers can therefore agree on whether another cast fits before departure. It also handles special movement restrictions and pending knockbacks. Its latency cushions and NPC snapshot assumptions are reference policies requiring independent simulator/native calibration.

`GenericStackSpread.AddAIHints` turns spread markers, allowed stack participants and stack size bounds into geometry constraints. `GenericTowers.AddAIHints` uses minimum/maximum soakers and forbidden participants, distinguishing towers to enter from towers to avoid. `Knockback.AddAIHints` evaluates projected landing safety. This is richer than a fixed waypoint sequence, but these generic heuristics do not solve every multi-player assignment.

### An action scheduler protects future deadlines

BossMod `ActionQueue.FindBest` sorts candidate actions by priority and expiration tie-break, considers their readiness and animation lock, and looks for lower-priority actions that fit before a higher-priority action becomes ready. It also rejects casts exceeding the movement layer's allowed cast time and checks unlock, range, visibility and action-specific execution conditions on the ordinary path. Its force/manual-emergency branches bypass some checks; those are not an appropriate simulator NPC admission contract.

The useful abstraction is a candidate containing an action, target, earliest start, urgency/deadline, cast/position lock and resource cost, followed by one arbiter. Exact remaining-GCD time and actual lock duration must decide whether an ability fits. A universal delay after every action is insufficient for this purpose.

### Rotation policy includes short-horizon resource planning

BossMod `VeynWAR.Execute` reads skill-speed-adjusted GCD length, gauge, buff durations, Inner Release stacks, Infuriate cooldown/reductions, Onslaught capacity and raid-buff/potion windows. `CanFitGCD(deadline, extraGCDs)` and the separate GCD/oGCD priority paths distinguish buff expiration, combo loss, resource/charge overflow and burst alignment. `NextGCD` informs the following ability decision. This is useful lookahead with heuristics, not evidence of a global optimum.

WrathCombo `WAR_Helper.TryOGCDAttacks` first checks combat, target and `CanWeave()`. Infuriate, Onslaught and Primal Rend decisions also consider current buffs, resources, charge reservations, range and movement. Combo selection uses its actual predecessor/timer. The controller separately observes the GCD queue window and animation lock. Its configurable thresholds express policy preferences, not universal encounter-optimal rules.

RotationSolverReborn separates job settings from common admission. `BaseAction.CanUse` combines `ActionBasicInfo.BasicCheck`, cooldown checks and target selection. The common checks include synced level, quest unlock, MP, status requirements/providers, combo and cast/movement conditions. `ActionCooldownInfo` models charges and future-GCD readiness. `CustomRotation.Invoke` selects the next GCD before choosing an ability against it; `ActionUpdater` separately gates execution on casting, animation lock and queued actions. Admission and execution should remain separate from the job's desired action ordering.

BossMod `PlanExecution` anchors strategy windows to state-machine states and branches, with virtual time derived from the active state rather than only wall time since pull. Its downtime/positioning/vulnerability estimates depend on authored state flags and plan durations. The branch-transition calculation itself retains a TODO, so this is not a source of exact retail timings.

### Healing benefits from forecasts, with explicit limits

BossMod Xan `Healer.Execute` consumes predicted-damage recipients, activation times and multi-hit metadata. Its WHM/SCH/AST/SGE branches combine incoming raidwides/tankbusters with coverage, existing/pending statuses, resources and cooldowns. `RaidwideBudget`, `CoveredByOthers` and multi-hit-tool checks reduce indiscriminate use of several cooldowns together.

The inspected code still uses heuristic HP adjustments and thresholds. In particular, `HealRatio` explicitly compensates for a flat per-predicted-hit adjustment in its health input; this review does not trace and validate that producer as a numerical damage model. A small `HealPrediction.cs` file in RSR is also insufficient evidence of a complete predictive-healing system. Neither is an authority for this simulator's incoming damage, barrier consumption, snapshot order or numerical HP.

### AutoDuty coordinates other systems

`AutoDuty.SetRotationPluginSettings` actually calls Wrath's automatic mode, RSR's rotation commands or BossMod presets. Its route handling and `MovementHelper` call vnavmesh pathfinding/movement IPC. `BossMod_IPCSubscriber.SetMovement` changes the normal-movement strategy through a preset. AutoDuty is therefore useful evidence for route/combat ownership and handoff; these call sites do not themselves supply a complete DSR avoidance or job-rotation solver. No external plugin is installed or enabled by this review.

## Comparison with the inspected simulator source

The local file hashes and selected symbols are retained in `source-index.json`. They describe the working files when read, not any older frozen candidate or installed build.

| Boundary | Existing behavior observed in source | Design implication |
|---|---|---|
| Job policy | `CombatJobActionPolicy.Select` uses a per-job priority list, readiness/combo/effect checks and a hold predicate; it favors abilities. Selected `CombatNinja90Rotation` adds explicit mudra/resource logic. | Retain legal source-model actions, and add per-job resource/buff/deadline policy under an explicit version/level contract. Do not generalize the selected NIN90 behavior to all jobs. |
| Cadence | The production `DragonsongPartyCombat.Begin` already bypasses its extra recast gate for `SourceOwnedCadence` plans, which `ClientCombatJobModels.BuildModelPlan` selects. The source model owns GCD/animation readiness. The 2026-11-08 cadence checkpoint already verifies real bridge/driver WAR and WHM weaves offline. `Scenarios/Dsr/DsrNpcCombat` is a separate legacy path and retains its own gate. | The original review and follow-up advice incorrectly used the legacy driver as the production DSR diagnosis. Do not repeat the completed weave-gate repair. Remaining work concerns candidate selection/deadlines, movement/cast cooperation and encounter planning, with fresh measurement on the actual path. See `Builds/DsrP3Patterns20261108/repair2-verification.json` and `Builds/DsrP3Patterns20261108/verification.json` for scoped historical evidence. |
| Mechanic movement | P2 meteor AI already observes visible Prey, active casts and comet events, retains life-scoped orders, assigns towers and estimates sprint need from remaining cast time. Navigator already has obstacle steering. | Preserve these behaviors. Extend them with activation-aware route validation and a shared movement/cast budget; do not replace observation with hidden encounter rolls or describe all existing AI as fixed routes. |
| Healing/mitigation | `TryPrepareModelSupport` uses injured-member ratios, job action choices and actual resource/metadata checks. Production `DragonsongPartyCombat.Update` calls `DragonsongFight.PressDue` for planned actions before ordinary support/offense selection. The separate legacy driver has its own required-action logic. | Review the existing production planner and shared-resource admission before adding arbitration. Improve forecasts and ownership without discarding source-owned resource/cooldown use, response identity or confirmed effect feedback. |
| Party coordination | Strategy files have explicit party roles, while generic upstream stack/tower logic often chooses locally. | Keep a stable encounter-specific assignment with reservations and replan on death/unavailability; eight independent nearest-target choices can conflict. |

## Proposed adaptation order, pending implementation scope

1. Define one observable snapshot per frame: visible casts/statuses/icons/tethers/actors, positions, life revisions and observed event times. Keep authoritative hidden random choices outside the NPC policy view. Attach uncertainty and expiry to predictions.
2. Convert each supported mechanic into time-bound geometry and role constraints. Produce a route and latest safe departure, accounting for speed, collision/obstacles, forced movement and knockback landing. Keep a deterministic failure outcome when no feasible route exists.
3. Feed that departure budget into action selection. Generate offense, healing, mitigation and required-action candidates, then arbitrate against GCD readiness, animation lock, cast completion, target validity and shared resources. Preserve the existing single-owner prepare/confirm/cancel lifecycle.
4. Introduce one explicit job/level/version policy at a time. Forecast a few GCDs for buff expiry, charge/gauge overflow and burst holds, using encounter-state estimates for downtime and target availability. Resolve installed-CN rules independently rather than importing upstream100 actions into90 or enabling an unowned100 path.
5. Coordinate party responsibilities before selecting individual routes/actions. Reserve tower/stack roles, interrupt/swap ownership and planned mitigation tools. Revalidate the assignment after player movement, death, resurrection or a failed action without pretending the failed action applied.

Required future checks include an unsafe intermediate route to a safe endpoint; enough time to finish one cast versus mandatory cancellation; no safe route; stack/tower oversubscription; changed player position; dead or raised assigned members; unavailable mitigation; resource/charge overflow; expiring buffs; downtime/phase drift; and cancellation or stale target/life rejection. Record actual action times, GCD idle/clipping, overcap, buffed actions and mechanic outcomes. Native/rendered runs and version-matched guide/log comparison remain necessary after offline checks. No new runtime tests were run for this research.

## Gaps and reuse boundaries

- The inspected BossMod DSW2 meteor file explicitly leaves movement hints for Prey as TODO and describes an approximate meteor snapshot. That comment is a hypothesis to calibrate, not acceptance of this simulator's snapshot clock.
- Generic stack/spread source notes oscillation and incomplete multi-stack handling. Stable role assignments and joint feasibility remain simulator work.
- Knockback source retains effect-timing TODOs; plan timing and navigation safety constants also have assumptions. Do not use them as retail-native timing truth.
- BossMod and Wrath license texts are retained. RSR's COPYING/COPYING.LESSER are retained; any later implementation reuse requires the applicable file/dependency obligations. No top-level AutoDuty license file was found in the inspected tree, so this pack does not authorize code transplantation from it.
- The useful outcome is the architecture and a bounded implementation plan. Reading these files does not establish an optimized21-job rotation, full-duty autonomous party, numerical fidelity or live simulator acceptance.
