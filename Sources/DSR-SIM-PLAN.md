# DSR simulation plan: real numbers and a fighting party (Claude, 2026-11-04)

## Active rotation and encounter-planning criteria — 2026-11-13

The user explicitly requested learning from public combat automation, XIVAnalysis and FFLogs.
The current AI is not accepted as a correct player rotation. Installed23835A1A passes201 frozen selected regressions; older85/49/25/178/45/942 checkpoints cover
their own payloads only. Current repairs follow native evidence after repairing the absent actual P1 clock, six-job weaving/DRG
branches and navigation. These contracts do not prove sustained native GCD uptime, optimal party
damage, positional coverage or full-duty survival. Root owns production/build/native work; agents
research and stage isolated fixes. Native/game work resumed after the user's new instruction.
The explicit active completion goal is a continuous P1–P7 clear with local-player and party AI,
no invincibility, real damage/healing and natural HP/phase gates, without progression deadlocks.
Latest installed formation/preparation passes actual local SCH native Eos/Succor and the
bounded first Holy; local DRG starts with True Thrust in melee and survives both Slashes.
The preceding0F36 run loses SCH/player/BLM at second Holy~61.6. Both prior probes restore.
Coherent fixed healer/party axis, confirmed immunity route and DRG intents are now installed
after201/201 with zero1850/360 drift. Strict scheduler coverage and original34-intent/five-heavy-
consumer DRG execution pass offline. Unprotected `p1-fixed-axis-native1`, runtime
f00a036b-a524-4e11-9064-8102fabbcf5f, fails earlier at the correct seven-person25309 stack.
Missing planned recovery leaves healers near36k instead of56k full HP. Asylum/Soil/Plenary
and several opener weaves miss. Original local Stardiver now deals damage, but no P1 clear.
Normal Leave restores idle. Representative full-scenario tests now reproduce native-held bars
and actual opening formation: fixing the completed-cast gate restores the planned WHM weaves,
but missing first Soil and incomplete original Shake settlement still fail real HP survival.
Selected DRG recovery/weave and widened first Nastrond deadline pass34/34 on uninstalledB90F1D3A.
The subsequent SCH geometry candidate fails preparation ordering and is not deployable yet.

The user reiterated that the ordinary rotation, mitigation and healing axes must be authored
before the pull. Runtime execution is for target assignment, legal input windows and genuine
deviations. Current coverage is incomplete: DRG34 personal intents, P1 WHM42/SCH40 reference
GCD rows and partial party support do not constitute a complete roster/fight axis. WAR/PLD/
BRD/BLM lack fixed personal output sequences; general ready-first P1.5 behavior does not accept
coordinated120s burst. Complete these data/sequence gaps against compatible source evidence,
then judge actual inputs, GCD losses, buff coverage, HP and phase DPS checks.

Primary-source research is pinned in the existing regression staging manifests: BossMod
`8c971eead6c4e7e716c62bc2290ec5361c7d6f5f`, RotationSolverReborn
`60f09a12c485d6c6e52ac4a9fa97a07d5c8749ec`, XIVAnalysis
`deb22536fe2b8e713ebfcd754b9ec4de4e49713e`. See
`staged-p1-output-audit/research/PLANNED-COMBAT-RESEARCH.md` and
`staged-p1-performance-audit/BOSSMOD-MOVEMENT-AUDIT.md` under
`Builds/DsrUserRegression20261112/`. These snapshots do not replace pinned upstream job rules.
Modern level100 actions must not enter the selected CN DSR90 path without their own contract.

Use a shared encounter plan, per-job rotation execution, one legal action scheduler and a bounded
recovery policy. Fixed damage and target-availability windows drive ordinary preparation; actual
cast/effect receipts validate timing and coverage. Recovery handles unexpected death, missed
coverage or unavailable resources. It must not become the normal healing strategy.

| Boundary | Required behavior and evidence |
|---|---|
| Sustained rotation | Original combo state, buffs, per-target DoTs and gauge decide the next GCD. Complete single-target and multi-target sequences; do not treat absence of Heavens Thrust in two-target DRG as sufficient proof of an error. The proven defect is the Disembowel-to-TrueThrust reset. |
| GCD and weaving | Record earliest legal GCD time, accepted input, cast/animation locks and actual release. Normal abilities, including True North and Lucid, fit before that deadline. Record any deliberate recovery clip separately. A passing action-availability test cannot accept cadence. |
| Party burst | Author phase/state-anchored windows for the actual roster and target uptime. Budget duplicate non-stacking buffs, damaging cooldowns and gauge together. Current BurstWindows has no P1 entry; individual first-ready actions are not coordinated party burst. |
| Healing and mitigation | Reserve original resources and charges for each hit, account for pet/ground/status delays, and verify actual living recipients at snapshot/HP application. CommandConfirmed alone is not coverage. Prefer planned abilities when adequate; report justified GCD healing and offensive resource tradeoffs. |
| Movement and positionals | Share arrival deadlines, travel duration and active hazards with attack selection. Keep useful target range, use legal instant/ranged actions while moving, and schedule positionals/True North/gap closers against the same constraints. Do not label avoidable movement or wrong targeting as forced downtime. |
| Evaluation | Measure GCD gaps, clipping, broken combos, lost/early DoT refreshes, capped resources/charges, missed feasible cooldown uses, buff overlap/recipient coverage and required-hit survival. Match patch, sync, party, gear and phase when comparing FFLogs events; rawDPS/aDPS/rDPS are separate cross-checks. |
| Native acceptance | Verify actual local-player input as well as NPC execution, unprotected and continuous, with source/binary identity and restoration evidence. A local DRG run cannot accept PLD/WHM self-AoE or all21 jobs. |

Reference mechanisms: [BossMod action queue](https://github.com/awgil/ffxiv_bossmod/blob/8c971eead6c4e7e716c62bc2290ec5361c7d6f5f/BossMod/ActionQueue/ActionQueue.cs),
[state-anchored plans](https://github.com/awgil/ffxiv_bossmod/blob/8c971eead6c4e7e716c62bc2290ec5361c7d6f5f/BossMod/Autorotation/PlanExecution.cs),
[RSR planned-action adapter](https://github.com/FFXIV-CombatReborn/RotationSolverReborn/blob/60f09a12c485d6c6e52ac4a9fa97a07d5c8749ec/RotationSolver/Updaters/BMRPlanUpdater.cs),
[XIVAnalysis event-based GCD evaluator](https://github.com/xivanalysis/xivanalysis/blob/deb22536fe2b8e713ebfcd754b9ec4de4e49713e/src/parser/core/modules/AlwaysBeCasting/AlwaysBeCasting.tsx).
The public implementations are references with their own configuration/version assumptions;
neither their README claims nor copied thresholds prove this simulator correct.

## Current user regression ledger — 2026-11-12

**Ownership changed 2026-11-13 (user: "全部由我接手"): Claude now owns every item in this
ledger, including P1, the player and party AI, the HP gates and the stutter. Codex: please stop
editing these files and leave your uninstalled working changes as they are; Claude builds on
them.** Before that, Codex owned investigation, comparison and repairs after the user confirmed
Claude had stopped, with three scoped repair agents staging changes for root integration. Existing behavior must be inspected at the production boundary before any
replacement. The following are user-visible acceptance items, not a list of completed tasks.
Current installation and test identities are authoritative only in `DEVELOPMENT-HANDOFF.md`.

| Item | Current state | Required acceptance |
|---|---|---|
| NPC skill stutter with VFX hidden | A770 has bounded decisions/query/control repairs; inspected ordinary decisions mostly11–33ms, model/player costs remain. Offline EB1E7257 stops selected90 native eligibility checks after the first viable priority; DRG fixture6→1/2 checks with identical selection. Frozen755-case regression at50 SunnySeeds passes with zero source/binary drift. | Measured native frame cost during actual NPC combat and hidden effects; no source faults. |
| Local-player mechanic and output AI | Explicit Unity toggle, native DRG damage/movement observed. Offline EB1E7257 shares selected NIN90/BRD90 policies between player and party;10 local-player source/request checks pass. Full rotation/mitigation/healing and unprotected clear remain open. | Explicit control; legal native actions, actual movement, output and resource/target ownership. |
| Bosses die at fixed times | Included9F39C887 behavior adds continuous P6 per-original enrage-start floors, both-kill gate, actual enrage failure and relative interlude.290 frozen targeted passes. Native joins and selected standalone timed endings remain open. | Correct HP/threshold/end/enrage conditions; continuous state; no synthetic success. |
| P6 wing/Nidhogg animation | Unchanged568 seed1 plays27947 with visible wing/fire release; native/reference wing tips are cropped, so the reported clip error remains unproven and full equivalence open. Separate Hallowed Plume kills both tanks at13.2s. | Correct actor, model state, action/animation and native visible timing. |
| P6–P7 Estinien, eyes and missing AoE effects | Included9F39C887 behavior has headless-tested original-kill-driven early eyes and later-kill cinematic join.Uninstalled113-case working checkpoint uses independent model3140/m0105 helpers for29365/25588 and native Estinien battalion4; rendered acceptance remains open. | Original actors/poses/tethers, visible AoEs and effect cleanup in the client. |
| P6-ending Thordan absorption line | Open. | Correct row, speaker, timing, text/voice and lifecycle against original evidence. |
| P5 Death takeoff | Installed A770 recording visibly shows ascent. The90002-interrupted recording does not establish full timing/edge-return acceptance. | Visible ascent, offstage period and return; no standing-then-disappearing substitute. |
| P5 attacking empty space | First repair selects the actual autoattack tank and turns Thordan toward it. Native facing acceptance open. | Actual native selected target and visible attacks at the intended tank. |
| P1.5/P4.5 prison attraction | First repair uses native attract entries, explicit donut wall and no duplicate P4.5 cast. P1.5 native pull/safe-interior observation positive. Retail parameters remain open. | Attract effect, correct travel/stop and safe interior in both phases; original invincibility policy retained. |
| P4.5 spear vanishes unearned | Installed5E23E3B0 retains actual death/Pierce gates. Native ally survives Pure; spear49088HP short at actual55.220703s Pierce. Late death cannot clear. | Timely attributable original spear kill and native rescue clear. |
| P2 marked meteors do not fall | A770 protected native check on new PID38552 visibly shows a landed comet model near27.21s. Falling travel was not captured/accepted; title-based video capture failed. The run also reported storm/tower/comet-spacing errors with all NPC AI flags on. Normal Leave/restoration verified. See `p2-meteor-a770-observations.json`. | Visible falling meteors/impact at actual marked-player snapshots and correct cleanup. |
| P4.5 clock rewind | Original camera-bound VFX1285/1286 identified and integrated into existing accepted transition windows;2867 is the final-clear cutscene. New focused tests pending; native playback, expiry and already-playing abort cleanup remain open. | Original clock/rewind, action lock, arena/music/voice lifecycle and cleanup. |
| Continuous LB and Haurchefant survival | Installed5E23E3B0 spends LB, preserves8 and the original ally until Pierce.266 exact frozen passes; deadline output91.05%, rescue fails. | Adequate output, repeated survival and full continuous clear. |

Retained evidence: `Builds/DsrUserRegression20261112/user-regressions.json`, frozen selectors/TRX,
identities and native receipts. A source implementation, an ActionEffect request or headless
pass is not rendered/full-duty acceptance. Every item remains open until its native criteria pass.

The installed `cn-2026.10.06-dsr90-sch-party-defense-v1` contract opts only the production Dragonsong
SCH90 factory into Expedience2712 and Desperate Measures2711 party projection. The pinned
`SCH.ts` owns the immediate confirmation,10/20s resources and120s cooldown. Installed CN action
25868 and status rows are retained in `cn-player-actions.raw.json` and `cn-job-bridge-data-v4.json`;
the action description specifies self plus party within30m and10% reduction for20s. The bridge
freezes actual alive recipients at accepted native confirmation, filters range and preserves the
original resource lifetime. Cancellation cannot later confirm the predicted grant. The explicit
contract rejects70/80/100, and unselected90/100 retain their prior mappings.64 focused checks pass;
production-factory/frozen checks pass in the installed A770 selection, and native use of both
Expedient and Soil is observed. Full unprotected rescue still fails. WHM Temperance has separate
source/party statuses and an aura; it is still open and is not represented by a guessed party snapshot.

## Current DPS benchmark — 2026-11-12

Additional old-candidate native evidence: an externally started P7 run on568732DA resolves all
three Gigaflares, then kills five recipients on the third HP application at20:43:20JST. Their
last retained heal readbacks are31399–37635HP; the death packets deal38712–45046. The generic
"too close" DeathExplanation does not prove the10y lethal branch. Retained action-source poses
near the third snapshot are across from its origin(12.1,7), but exact recipient snapshot poses
and mitigation statuses are missing. Treat this as a continuous P7 healing/mitigation deficit
requiring fixed-axis coverage and a native repeat, not as accepted movement diagnosis. Current
frozen1D9C3095 primarily repairs P6 support and does not close P7. Exact bounded evidence and
source-log SHA at read: `p7-gigaflare-healing-triage.json` and `.log` under the regression Builds
directory. No new probe or production edit was performed for this triage.

Installed568732DA narrows selected required-action queries and retains per-actor catalog caching
and travel jump holds.33 focused/344 frozen targeted cases pass with zero1768-source/360-binary
drift. Native foreground Wroth catches8 on all four stacks but player/WHM/SCH die on the fourth
hit19.602848. Failure text no longer falsely asserts a short stack. Healing, routing, control
CPU and clear remain open. Normal Leave restores idle; Unity disconnected. Exact evidence:
`required-query-final-*`, `required-query-native-observations.json`. Agent stages are not covered.

Live FFLogs Statistics all21 jobs: zone59/boss1076,50th-percentile **aDPS**, current standings,
12 weeks, standard comps7.5. These are medians, not arithmetic means. Whole-fight/rescue-phase
tables, counts and URLs are in `fflogs-dps-statistics.json`. Three retained clears supply the
same first10s after spear targetability; these are small raw-damage diagnostic cohorts.
Gear, food, stats, party buffs, crit and patch are not normalized. FFLogs `amount` already excludes
overkill; each retained clear totals548756. Native wall-time mapping and the reference55.70s
phase anchor are approximate. Whole-phase aDPS cannot directly accept spear-only output.

Earlier5E23E3B0 benchmark delivers499668/548756 damage before actual Pierce55.220703s:91.05%,49088HP
short. It requires40377.31 party DPS; actual36765.43 over13.590703s. Late death cannot clear.
Prior12175DE1:88.35%; C071F689:85.24%;84218483:77.55%. Cadence/crit/other actors also vary.
All8 survive and original Haurchefant remains alive until Pierce. Current Pitch first10s has one
9416-damage effect instead of repeated small spends; BLM no longer uses Lucid. Actual timely
rescue death/output and all-job percentile acceptance remain open.

| Seat | Native first10s DPS | Reference median first10s DPS | Reference clears with job |
|---|---:|---:|---:|
| Paladin | 1985.7 | Unavailable | 0 |
| Player | 4476.6 | 7029.6 | 2 |
| Warrior | 5296.2 | 8996.1 | 1 |
| Bard | 3899.8 | 7549.8 | 1 |
| Dragoon | 3764.5 | 7029.6 | 2 |
| Black Mage | 7143.1 | 10750.4 | 2 |
| White Mage | 4794.5 | 8100.2 | 1 |
| Scholar | 1547.8 | 3264.3 | 3 |

Exact current comparison/receipts/cadence/action mix: `pitch-mana-dps-comparison.json`,
`pitch-mana-native-observations.json`, `pitch-mana-native-cadence.json`, `pitch-mana-action-mix.json`.
The video is partially occluded, so it is not a clean presentation capture. Installed266 frozen
passes do not override the failed rescue. Installed6BD8F8CC adds early P6 gathering, with278/278 exact targeted passes and
zero1762-source/360-binary drift. Its unprotected native first stack catches8, then the player
dies in a pool at16.308317; route remains failed. `p6-gather-native-observations.json` retains
exact receipts/video/log hashes. Relogin resolved; normal Leave restores idle and Unity connected.
Included9F39C887 behavior adds continuous P6 actual-kill/enrage/relative-interlude logic;24 focused and
290 frozen targeted cases pass, zero1763-source/360-binary drift. Unprotected Bard90 same-slot
probe still dies in a pool at16.233438, rejecting DRG jumps as the sole cause. Native continuous
gates and shared movement/facing remain unaccepted; final restoration and Unity connection are
confirmed. Exact evidence: `p6-progress-final-*` and `p6-bard-native-observations.json`.

Protected P6 diagnostic records first-stack1/5 on the lagging player and shifted burning pools
catching all8. Seed2026 uses Tail27949; camera samples32/36/39s do not show Nidhogg, so wing
animation remains unaccepted. Corrected12 P6 cases cover all3 layouts and both wing/tail variants,
including an earlier gathering requirement; original native behavior must still be retested.
The later restored-login unprotected6BD8F8CC probe improves first gathering but still fails
the burning-pool route. Its Tail27949 recording does not observe the completed animation.
Exact evidence: `p6-wings-5e23-observations.json`. No full-duty/native FPS/visual acceptance.

## Historical corrective delivery proposal — 2026-11-08

The user restated four product requirements: complete job/party combat and encounter planning;
complete original audiovisual presentation; complete mechanics and consequences; and adaptive
mechanic reasoning instead of playback of one successful log. This section records the proposed
delivery method. It does not restart the stopped implementation goal, authorize game operations,
enable jury/parallel agents or turn historical offline passes into current acceptance.

User correction: much of the real damage settlement, mechanic effects and encounter timeline
already exists. These are the reusable baseline, not new subsystems to build again. Requirements
below describe the desired integrated behavior, not a claim that every component is absent.
For each reported defect, first distinguish working existing behavior, a source/installed-version
mismatch, an existing implementation dropped at a runtime boundary, and a genuinely missing or
incorrect rule. Change only the demonstrated gap. Do not turn this correction into another broad
reimplementation or an open-ended whole-project audit.

Preserve the existing job engine, pinned upstream and verified mechanisms. Follow the production
`ClientCombatRuntime -> DragonsongPartyCombat -> ClientCombatJobModels` path before proposing
changes; planned actions already enter through `DragonsongFight.PressDue`, and source-owned cadence
already admits verified GCD/ability weaving. Extend or correct the existing decision boundaries
where measured behavior fails. Do not rebuild these working pieces from a legacy-path diagnosis.
DSR planning uses the installed CN version's level90 rules. Existing70/80/90 and unowned100
behavior, account unlocks and learned-action state remain protected; a separate100 policy requires
its independent versioned contract.

### Working baseline and artifact discipline

- Read current entry scripts, timestamps, applied receipts, live processes and newest terminal logs
  before work. Distinguish installed binary, working source and tested candidate identities. A
  missing terminal result is pending, and a successful compile is not runtime acceptance.
- Keep one writer/build owner/testhost. Use one candidate output area with immutable baseline plus
  explicit changes, avoiding a new whole-project copy for every small repair. Separate focused
  correctness checks from final broader regression; run the latter after freezing a useful batch.
- Define retained runnable/accepted/rollback/candidate artifacts before deleting obsolete generated
  output. Keep source/reference inputs and result receipts. Report actual deletion and net free-space
  measurements separately from logical sizes, compression, relocation and preview. The current
 552-target cleanup is blocked before execution; its20.42 GiB selection is not reclaimed space.

### The encounter model and the party's information

Reuse existing mechanic cues, source/target selection, snapshot time, geometry, damage,
statuses, forced movement, participant requirements, failure outcome and exit conditions. Correct
or complete individual rules only where a reported or observed defect demonstrates a gap. Keep the
boss's original fixed timeline and conditional branches where appropriate. NPCs may use known fight
structure, but must not read unrevealed random selections or the boss's private future assignments.
Use FFLogs to check observed actions/outcomes, guides to establish strategy and original-speed
footage/native observations to establish presentation. A successful log's coordinates and action
timestamps are comparison samples, not the mechanic rules or a proof of an optimal rotation.

Reuse existing party assignments, hazard/landing checks and navigation. Add missing time bounds,
latest safe departure or shared movement/casting decisions at their existing integration points.
Coordinate tower/stack/tank/heal responsibilities and
replan when players move, actors die, a raise occurs or an intended action fails. Route safety must
include the intermediate path and future hazards. Impossible recovery must retain its real failure
outcome. NPC and player actions share legal execution, damage, displacement and resource rules;
AI receives no implicit immunity or fabricated action success.

### Job policies, party plans and optimization

Retain the source engine's legal action/resource/cooldown execution. Add the missing versioned
job policies and encounter-aware choices: opener, combo, buffs/DoTs, gauge and charge management,
GCD/ability timing, movement/cast budget and target availability. Complete21 job policies rather
than treating the selected NIN90 checkpoint or an untested WAR draft as all-job delivery.

Plan offense, heals, barriers, mitigation, invulnerabilities, tank ownership and recovery against
encounter states, expected incoming damage and downtime. Reserve shared resources and coordinate
party coverage before committing individual actions. Confirm actual effects before relying on
them; uncast, rejected or out-of-range tools must not silently cover damage. Adjust plans to actual
phase/kill-time drift without destroying remaining-phase resource feasibility.

Optimize party expected damage subject to mechanic, survival and legal-action constraints under
fixed version, gear, party and encounter conditions. Compare candidate plans using skill counts,
avoidable GCD idle/clipping, resource loss, buff-window coverage, healing/mitigation coverage,
survival and phase outcomes. Retain the best measured legal plan and its search bounds; heuristic
lookahead and matching one high-ranked log do not establish a global optimum. Begin integration
with one explicit eight-person party, then cover every job and required composition interactions;
the first party is an integration milestone, not completion of the21-job requirement.

### Rendered presentation and missing-mechanic inventory

Start from the user's concrete P2/P3/P5/P6 defects and the existing phase event inventory, without
requiring the user to enumerate every defect or rebuilding that inventory from scratch. For each
affected event, check the actor/model, animation, VFX/SFX, source transform, arena/environment, snapshot/impact,
duration, cleanup and failure branch. Trace missing presentation through resource readiness,
original source/life/action identity, dispatch and retirement; a software emit receipt is not
proof that the effect rendered. Check the installed candidate before adding another implementation
of something already present in source.

The first acceptance target is the repaired existing P2, including Prey meteor entities and placement, actual knockback
and resistance behavior, all sword/LB sequences, boss ultimate release positions, Knights of the
Round arena changes and each knight's own animation/VFX during Ultimate End. P3 must include
copy entrance, straight-attack snapshot/impact, recovery, departure and reuse. P5/P6 require the
same full inventory, including conditional/failure branches and transitions. P1/P4/P7 and shared
damage/status/periodic/resource gaps remain in the full-duty scope rather than being silently
dropped. Original-speed aligned video and native state observations are required alongside
offline checks; retained source or asset existence alone does not close a visual defect.

### Delivery order and observable acceptance

1. Identify the runnable candidate for the affected path and reuse the current defect inventory.
   Resolve the exact source/binary mismatch or runtime boundary before deciding what must change.
2. Repair and accept the existing P2 and eight-person party: improve demonstrated gaps in job
   execution, state-relative plans and presentation while preserving working damage, timeline,
   mechanic consequences and damage-driven progression. Change those rules only for verified defects.
   Review a normal-speed recording against original references and retain the candidate identity.
3. Apply the same standard to P3, then P5/P6. Add all21 job policies/composition coverage through
   the same integration path. Complete P1/P4/P7 and cross-phase resources/branches for full duty.
4. Perturb assignments, start positions, player movement, incoming damage, deaths, missing tools
   and phase duration. Decisions should follow the changed rules/state; irrecoverable cases should
   fail correctly. Record why actors move, hold an action or spend a resource, with observation,
   deadline, chosen action and confirmed result.
5. Freeze the candidate, run appropriate full regression once the batch is ready, then perform the
   separately authorized native/full-duty acceptance. Keep test, video and deployment identities
   distinct. A mechanic/animation omission fails the phase even if the party clears or tests pass.

## Automation source research — 2026-11-08

The latest request is to study mechanic avoidance and job rotations in combat plugins. The
[fixed-commit source review](Combat/Research/automation-references/README.md) records the
inspected BossMod, WrathCombo, RotationSolverReborn and AutoDuty paths, source identities,
current simulator boundaries and an adaptation order. This is research only and does not
resume the earlier full-duty implementation goal. It changes no runtime, installed files or
game state and claims no new runtime acceptance. Older continuation statements below do
not expand this request; previously queued process results must still be verified separately.

## Current full-duty fidelity requirement — resumed 2026-11-08

Latest verified continuation (14:43 JST): working source remains the applied eye-resource
checkpoint with2,122 aggregate actual passes; soul passes222/222 and original-caster aggregate
acceptance covers415 distinct passes. The original bleeding run is terminal:463 passed, one
failed, zero skipped out of464 in19m33s. Exact full-result inspection confirms only the retained
bounded-MP resurrection-fixture failure, all415 predecessors,20 bleeding cases and every selected
class. Original shell73905 exits1 and remains failed. Repaired focused testing then passes20/20
in1s with zero1,648-input/63-DLL drift; all62 runtime/dependency DLLs remain byte-identical.
The repaired full464-case selection is live in original shell65579/wrapper49156/host26732,
exact start14:40:23.5160722 JST, confirmed live at14:43 JST with CPU190.47s. No repaired full
terminal acceptance is claimed. All successors remain unapplied; installed files remain zf.

Fresh integration controls plan19 files/274,795 bytes including the corrected fixture, using
existing immutable rollback references. Controls freeze SHA256 is
`550d03a857678c37c5cbeb4c2d9b6dc34e5ddf204aeff9b5dec4339790773909` under
`Builds/DsrBleedingStatusFixture20261108/integration/`. Python/PowerShell syntax checks pass.
Original shell21971/runner10788, start14:35:35.009025 JST, waits for exact fixture49156 and
actual repaired full acceptance. Fresh predecessor/staged hashes and no live host are required
before application, then actual working build/freeze, exact affected checks, a separately selected
Explicit diagnostic and expanded50-seed combined regression run serially. This is a waiting
queue, not integration or runtime acceptance. The older original integration plan is unchanged.

New periodic evidence binds2,503 actual anonymous packets across1,078 grants and45 reports.
All400 recipient/observed-life3s fits have maximum29.205ms residual;319 span over60s with4..7
samples and periods2999.848267..3000.152812ms. A single fight-wide clock has maximum residual
91.544..1435.951ms;41 recipients have observed lifecycle boundaries. This supports testing a
persistent recipient-phase hypothesis across applications/actions, not exact native phase or
expiry ordering. The recipient-status audit retains all same-timestamp changes:1,425 consecutive
pairs,1,248 with changed status-ID sets. Ten selected Shockwave pairs across4 reports have exactly
one changed ranged-mitigation ID, positive HP damage, no absorbed/overkill and no same-timestamp
recipient changes. Seven contradict fully dynamic10% evaluation under explicit independent
95..105% variance and4-HP-rounding assumptions. This rejects that conjunction only: source effects,
same-ID stack/provider changes, omitted native state and variance bounds remain unproved.
No universal snapshot/base-damage rule follows. All new audits reuse326 immutable cohort inputs
with zero drift; receipts are `bleeding-target-clock-identities.json`,
`bleeding-recipient-modifiers-identities.json` and `bleeding-ranged-mitigation-identities.json`
under `DsrRemainingProgression20261108/reference/`. Periodic runtime damage, numerical bases,
snapshot/barrier/resource settlement and native/full-duty acceptance remain open.
Earlier timed checkpoint narratives below remain historical.

The13:49 JST continuation still has original working host49480 live, no child runtime pass.
Frozen supplemental controls preserve the original Explicit diagnostic skip/strict rejection,
then require that exact diagnostic to pass on the unchanged working DLL before aggregate
acceptance and serial33-case soul/22-case Resentment affected selections. No original frozen
runner/verifier was edited; all three original input/DLL verifiers pass zero drift.

Periodic evidence now matches1,428 actual Resentment ticks across719 grants and1,075 actual
Shockwave ticks across359 grants. The shared2951 status has separate6s/9s application contracts.
Do not force application+3/+6 ticks: first offsets vary, some grants have fewer observed ticks,
and same-timestamp expiry requires native review.564 Resentment packets include absorption,
313 have zero HP damage.56 Shockwave grants have different cast/status source labels; the retained
strict-source draft's50 apparent missing groups are corrected by original packet/target/lifetime
membership, without inventing source authority. Both periodic runtime/presentation paths remain
unimplemented. Base damage, snapshot modifiers, true barrier consumption and resource triggers
need their own contract and runtime/native checks. See the handoff for immutable audit receipts.

The user's new goal returns this unfinished work to Codex and requires the complete retail
encounter experience. The stages and dated results below are historical implementation evidence,
not whole-duty acceptance. No independent jury or concurrent agent is enabled.

The latest isolated P4/P6 successor `Builds/DsrResentmentDelivery20261108/` compiles ten staged
files/122,046 bytes and freezes1,629 inputs/63 DLLs. It unifies Resentment's visual and damage
release on original friendly Estinien, uses a bounded1.3s impact and grants only that original
nonzero execution/sequence/target-set permission to feed actual incoming damage back to job
models. Its22 new cases include actual WHM Bell-stack reactions, identity tampering and reset;
original shell58581 queues expanded affected coverage after exact soul wrapper44892 and its
terminal acceptance. No runtime pass, application, deployment or native acceptance is claimed.
The applied working parent49480 remains live at13:30 JST. Retained draft/compile/control issues
and exact current binary identities are in the handoff; no predecessor source/DLL was mutated.

The original45-report cohort now proves two same-instance blue-eye positive direct-damage
continuations above1 HP after their first zero/overkill samples; a third return is only1-HP
periodic bookkeeping. A first zero alone cannot justify an eye death/transition. All90 P4/P6
Resentment releases use Estinien and first impact1.284..1.340s later. Bleeding2951 has719
packet-bound grants (718 at6000ms, one5780ms); all1,428 attributed tick rows are simulated
FFLogs allocations. Actual tick-source isolation, health/barrier/resource settlement, blue
recovery, both-eye Steep/enrage and natural progression remain required. None of the requirement
rows below is closed by a compiled/staged direct-release correction.

The numerical target-effect and P4 resource successors are now applied together under
`Builds/DsrEyeResources20261108/` (25 files/1,774,714 bytes). Original target-effect1192-case
regression passes, but its terminal missing-class verifier failure remains retained. Forty-eight
corrected actual pet/player/source-response ownership cases pass on the same DLLs; aggregate
verification covers1,240 distinct cases including1,098 predecessors and all28 focused cases.
The P4 child separately passes114/114 with zero drift before guarded apply. Actual working build
succeeds and freezes1,603 inputs/63 DLLs. Original shell93279/host49480 runs the combined working
selection requiring all2,121 exact predecessor identities and50 catalog seeds. No working terminal
pass or native/full-duty acceptance is claimed. Target1.30/3.55s and red4/5-percent models remain
native-unaccepted; P4 blue/soul/pet/DoT/kill/progression and optimized all-job work remain open.

The next isolated successor `Builds/DsrEyeSouls20261108/` compiles seven staged files/130,116 bytes
and freezes1,617 inputs/63 DLLs with zero drift. Its33 new cases and expanded affected selection
are queued in original shell16294 after the exact live parent49480 and its terminal acceptance;
no runtime pass or working apply is claimed. It stages actual targeted soul grant packets,
native status confirmation/original-life damage permissions, south gathering and per-attacker
eye selection with a budget for future fixed red mechanic feedback. Normal live-owner pet and
periodic paths use6,230 actual-player ticks and372 packet-backed pet hits as bounded observations;
1,825 anonymous aggregate ticks are explicitly excluded. Post-loss/raise behavior, exact native
marker/ally lifecycle, blue/Steep feedback, natural P4 progression, optimized rotations and the
full original audiovisual requirements remain open. This staged work does not close the P4
requirement row below. See the handoff for exact identities and retained initial failures.

The following P2 checkpoint describes the preceding applied source, superseded by the candidate
above as current working identity.

`Builds/DsrP2Progression20261108/` now applies fourteen files/162,693 bytes after the preceding
actor regression passes1,856/1,856 and terminal hashes match. The initial build/control/fixture
failures remain retained. Repaired staged checks pass19/19; actual working build succeeds and157
expanded affected cases pass with zero drift across1,559 inputs/63 DLLs. A separate expanded
combined50-seed regression passes1,945/1,945 in38m4s with terminal zero drift; original shell94327
exits0. P2 uses actual registered-life party damage kills, scoped cancellation/resource persistence,
explicit completion blocking, two swings and real enrage-release failure. Other phases are still
scripted. The6.9s interlude is native-unverified. Discomposed1.30 remains a snapshot-controlled
model hypothesis, without numerical implementation. The new remaining-phase audit finds later
positive P3 HP after an earlier zero resource sample in13 reports; do not treat its coarse14.44s
median as a universal fatal-hit-to-eyes clock. Full rotations, all-phase outcomes and rendered/native
acceptance remain open; see the handoff for exact identities, failure retention and reference limits.

| Requirement | Current authoritative finding | Required acceptance |
|---|---|---|
| Real rotations and damage optimization | `CombatJobActionPolicy` is a priority selector with coarse Dragonsong burst holds. A separate selected NIN90 mudra/resource policy passes22 focused installed-CN/driver cases with zero drift across1,554 inputs/63 DLLs, including stationary/moving90s loops and conditional Trick/True North. Its expanded combined regression passes1,845/1,845 with terminal zero drift. This does not certify an optimized opener, encounter planning or native execution. Full encounter-aware openers, resource planning and optimized sustained loops remain incomplete. | Legal per-job 90 rotations, buff/DoT/resource/GCD/oGCD and movement/cast constraints; encounter uptime and kill-time plans compared against version-matched guides and logs, then native execution. |
| Healing, mitigation, invulnerabilities, tanks | The571-case incoming checkpoint shares actual resources/cooldowns, includes selected90 Reprisal and confirms enemy HP/EffectResult feedback before source reactions. Its39 real-engine/data source-action cases use a fake native boundary. Incoming HP scaling, exact barriers, other effects and full failure/recovery lifecycles remain incomplete. | Real action admission/resources/cooldowns, encounter-aware incoming forecasts, planned mitigation/heals and observed effect application; missing actions must remain consequential. |
| Adaptive mechanic strategies | Many strategies still use fixed moves/hidden state. The P3 observed strategy passes1,615 combined frozen cases. Copy lifecycle covers1,642 identities across1,547 primary passes plus95 exact supplemental passes, with zero drift. The following observable P2/P3 pattern/cadence candidate passes277 focused and1,789 combined frozen cases with zero drift. Later observable Broad Swing changes are applied and built, with 366 focused cases passing with zero drift; their separate expanded regression passes1,834/1,834 with terminal zero drift across1,552 inputs/63 DLLs. Remaining phases and native behavior are unaccepted. | Strategies react to observable casts, markers, debuffs, tethers and hazards, use an explicit strategy, account for player position/errors, and retain uptime only when legal. No human immunity granted by strategy. |
| Damage-driven phase progression | Same-phase actor continuity passes1,856/1,856 combined frozen cases with terminal zero drift. The following applied P2 candidate passes19 staged and157 actual-working affected checks with zero1,559-input/63-DLL drift; its combined regression passes1,945/1,945 with terminal zero drift. Actual owned-party damage to the original registered Thordan life triggers scoped cancellation and a provisional6.9s interlude; surviving the actual Aetheric Burst release marks failure. Independent drills remain timed. Other-phase bosses still hold at1 or use scripted endings. P3 sampled first-zero HP can later return positive, so its next transition requires a stronger fatal-state anchor. No all-phase/native acceptance. | Retail HP gates, targetability, interrupts, enrage and natural transitions with persistent party/combat state; direct jumps/restarts must initialize and clean independently. |
| P2 meteor entities and snapshot | Each drop now has its original model/action. Current code still samples the holder at the hit cue. A new audit of42 original cast locations across3 retained kills finds the inferred Prey holder2.838..6.724y away at that cue (median5.2455y), contradicting that same-time sampling. | Preserve original actor/packet identity while separating snapshot, visible spawn, hit and cleanup. Resolve clocks against footage and raw events before choosing a runtime lead; nearest earlier resource samples do not prove the server snapshot. Check link failures and restart/leave cleanup again after changing placement. |
| P2 knockback, Broad Swing, Ultimate End and arena | Push16 exists; human immunity hid failures. Current-client audit verifies221 resources/81 retained byte matches. Knight show4562 has no animation track. Seven applied files address slow-model readiness, shared Stage retirement and observable Broad Swing/parent execution guards. Staged/working builds succeed;366 focused cases pass with zero drift across1,552 inputs/63 DLLs. Their separate expanded50-seed regression passes1,834/1,834 with terminal zero drift. No native acceptance is claimed. Rendered completeness, real two-swing/enrage and HP gates remain open. | Actual displacement/resistance action, all swings, caster positions, environment transitions and each knight's animation/VFX during Ultimate End, checked in game against original-speed clears. |
| P3 copies and straight attacks | Historical changes reuse five copies and hide them after Geirskogul; timings and full rendered lifecycle still need current comparison. | Each entrance, jump, line snapshot/impact, departure, reuse, tower and tether matches its mechanic and original presentation. |
| P4 eyes and real mechanic consequences | The329-identity audit observes left full/right half HP in all45 original teleport snapshots and720 red-bound orb/dive hits. The eye-resource successor passes114/114 (34 new,80 unchanged), then applies with the target-effect successor after guarded hashes. Actual working build succeeds (1,603 inputs/63 DLLs); expanded working regression is live, not passed. It implements right-half-health initialization, original eye registration, pre-effect colour/life snapshots, nonzero-release red4/5-percent feedback and colour lifetime through Steep. Blue/Steep quantum, soul permission, both-eye Steep/enrage and real progression remain incomplete. The new audits separate720 player/374 pet/90 Alphinaud grants; inferred pet-aura rows do not prove native admission. | Real initial HP, soul grants/loss and damage permissions, hit-based feedback independent of mitigation, actual eye deaths/blue recovery, both-eye Steep/enrage, adaptive DPS allocation and natural transition, followed by native checks. |
| P5/P6 and remaining phases | Existing scenarios and scoped checks do not establish full mechanics or presentation. | Audit every phase/transition, including P1/Pure Heart/eyes/rescue/P7, all actors, missing effects/actions, shapes, failure outcomes and synchronized sound/music. |

The current progression audit in `Builds/DsrPhaseActors20261108/progression-reference/`
binds19 local identities and326 verified original cohort inputs. All45 kills have2733
application3.509..3.618s after Ultimate End and positive-health26215 surrender below3%.
All45 retain damage after surrender, contradicting immediate invulnerability/despawn.
Observed sparse resources and unisolated multiplier fields do not establish a universal HP
floor, threshold predicate, server delay or numerical Discomposed factor. Corrected authored
P5/P6 guide references describe the killed-Thordan failure after both dragons die; a missing
Hraesvelgr spawn is not supported. This kill-only cohort cannot prove the failed branch.
Actual actor continuity, damage-driven gates, two P2 swings/enrage, target-effect damage math
and the P5/P6 spare/kill outcomes remain implementation and acceptance requirements.

The following fatal/postzero audits match41 direct zero-HP/explicit-overkill packets. All13
reports with later positive resources show only1 HP; their14 positive damage amounts are periodic,
while nine later original direct hits have zero amount. Sixty-nine of71 later1-HP calculated
packets are marked unpaired. This is not evidence of recovery or a server death predicate.
Direct-zero-to-eye intervals span14.362..18.363s, still excluding a universal first-hit timer.
The two new receipts bind330/331 hashes respectively, reusing326 original inputs without copies.

Next P3 work under `Builds/DsrP3Observed20261108/` was applied after the cast-cue checkpoint's
terminal pass, zero-drift verification and original/staged hash checks. Its working-copy receipt
binds three initial source files. After preserving a67/74 failure, the wheel-positioning repair
passes74/74 focused cases with zero drift. The candidate is frozen at1,541 inputs/63 DLLs and
its combined regression passes1,615/1,615 with zero failures/skips and zero identity drift in36m7s.
The rewrite replaces
hidden-state movement with visible status memory and live cast/tower/tether observation, and moves
tower population checking to the actual snapshot with exact-count enforcement. Draft full-flow,
31-layout and failure/control checks are in that focused run. Its premature inner positioning
had pulled the second wave's ray baits through the third jumps; the repair waits for actual combo
bar completion without changing attack shapes, damage or failure checks. The separate raw audit
matches24 combo/wheel
events across three kills and identifies the actual direction countdowns; it does not establish
rendered timelines. Jump random-pattern coverage, copy departure/reuse and scenario cancellation/
retiming still require separate completion. No P3 or whole-duty acceptance is claimed.

The next `Builds/DsrP3Lifecycle20261108/` batch applied seven files/67,348 bytes after the preceding
terminal pass/identity check and all five baseline/seven staged hashes matched. Corrected
compilation succeeds and119/119 focused checks pass with zero drift across1,543 inputs/63 DLLs;
initial fixture compilation errors remain retained. Its exact combined coverage is1,547 primary
passes plus95 matching supplemental passes, all1,642 selected identities covered with zero drift
across1,543 inputs/63 DLLs. This is two runs, not one1,642-pass run. It reuses
the existing delivery GUID in actual resolve events so a ray completion cannot retire a clone
already reused by another bar or instantaneous jump. Per-copy release-driven departure checks
GUID, bar revision, actor life and context/run-end ownership. `ActionReleased` records actual
world release time only after a nonzero native ActionEffect receipt; the continuous run forwards
it. Zero/throwing receipts and external ownership cannot fabricate default release. This is
native handoff evidence, not rendered playback. The focused checks include zero/throwing receipts,
all three waves/five-actor reuse and continuous P3 after a130s prelude. The retained1.5s
release-to-leap padding is explicitly unverified against retail pixels. No working input
from the preceding regression was changed before terminal verification. Later source identities
and acceptance remain separate.

The extended raw assignment audit verifies45 complete eight-player CN kill sets and every input
page hash/pagination chain. All six arrow-group masks occur:1:3,2:5,3:13,4:10,5:6,6:8 samples.
Current masks1/3 exclude patterns seen in29 of45 kills. Four separate pattern files are staged,
uncompiled and untested in `Builds/DsrP3Patterns20261108/`, pending the lifecycle candidate's
terminal regression and identity check. They add all six observed combinations, first-group
all-circle/third-group-arrow letter allocation and full-P3 draft checks. Training selection is
explicitly not a recovered probability distribution. Friendlies-only logs and the two inspected
departure contact sheets do not establish full-duty or rendered lifecycle acceptance.
The same audit verifies45 four-tower sets/180 actor-action start/release pairs, with exact-packet
calculated player populations matching every capacity, including invulnerable hits. Sorted
families1124/1223/1133/2222 occur16/11/8/10 times. The current generator omits families present
in19/45 reports. The four staged pattern files now total17,150 bytes and include1133/1223,
UI presets and draft full-flow/31-permutation checks. Training weights remain uncalibrated.

The corrected P2 audit in `Builds/DsrP2Meteors20261108/` verifies45/45 retained CN reports,
630 comet releases and360 first-tower releases. Five-outer/three-inner occurs23 times and
six-outer/two-inner22 times; the preceding fixed6/2 generator omits the former. Its initial
6/2-only audit assumption is superseded explicitly. Five6/2 layouts lack a strict adjacent-inner
matching, so adjacency is not a universal generation rule. Eight begin rows are retained per
report, but absent positions/changing source IDs prevent individual begin/release association.
Five P2 files cover generator, observed strategy/scenario integration and focused/full-flow checks.
They join four P3 pattern files and four cadence diagnostics in one ten-file/61,315-byte batch,
with six working baselines. Lifecycle primary1,547 passes/95 environment skips plus the exact95
supplemental passes now cover all1,642 selected identities, verified with zero input/DLL/data drift.
The guarded ten-file application matched all baselines/staged hashes and copied/hash-checked each
target. P2 movement observes visible
Prey, actual tower/Faith bars, storm/tower resolves, comet releases and ground-object retirement.
Runway steps/clearance and training weights are uncalibrated policy. The630 inferred near-release
Prey distances have median5.298990y; the716ms
nearest preceding sample median is not a snapshot lead. No timing constant is changed.

The source-only cadence audit in `Builds/DsrNpcCadence20261108/` runs the actual generated bundle
and accepts WAR/WHM abilities inside their still-blocked GCDs. Real bridge/driver diagnostics
then reproduce both missed weaves:252/254 development cases pass, zero skips. The repaired
Dragonsong driver defers GCD/animation cadence to explicitly source-owned model plans; default
plans retain their recast gate, and the legacy Dsr driver is unchanged. The first expanded repair
passes275/277, failing two new fixture assumptions about initial targetability and mixed Assize
responses. Both failed checkpoints remain retained. The corrected277-case run passes277/277,
zero failures/skips,1m5s, with actual damage/heal target receipts, animation-lock/early-GCD
rejection, default-plan spacing, P2 full flows and P3 patterns. Zero drift covers1,547 inputs,
63 DLLs, retained snapshots and all data (`repair2-verification.json`). The separate expanded
frozen regression completes1,789/1,789, zero failures/skips,35m7s. Its09:01:48 JST verifier records
zero1,547-input/63-DLL/snapshot/data drift. It includes101 source-action,356 shared job-bridge
and15 catalog cases at50 seeds. Later P2/shared-presentation changes require separate evidence.
This is not optimized rotations, native timing, deployment or full-duty acceptance. See the
handoff for exact binary identities and14 changed/new snapshots/114,387 bytes.

Current working batch: `Builds/DsrFidelity20261108/`. Development checks and failures are retained
separately. A first fixture used only a fake proxy job override, which does not change a seated
bot's immutable job; the corrected fixture reseats the actual bot before testing each kit.
The first sealed regression passes 212 cases, including 15 catalog strategies at 50 seeds each,
against plugin `28f0ea678e65fa77f97dd23036aed99dff57197913e7b9a13185c28a4fdbdcde` with no input
drift. The project handoff records the exact changes and limits. The human's 16y knockback is
checked; headless ground geometry does not establish the resulting retail fall. Bot immunity
still needs real role-action execution. Charge recovery is now sequential for the simplified
kit, but these kit clocks still need unification with the actual source job models and persistence
across phase changes. No new deployment or native audiovisual acceptance has occurred.
The next sealed resource batch is `Builds/DsrResources20261108/`: 1,462 input identities, 63 DLL
identities,321 passing cases with zero failures/skips and zero post-run input/binary/data drift.
Plugin SHA256 `d755b70970ae0bf85ede1b5b5f5b6081f6f81a46a044d03e5af60a7ff1e6bc7f`.
It includes18 planner fixtures,9 actual embedded-engine/installed-CN-sheet fixtures and15 catalog
strategies at50 seeds. Natural transitions retain the fight and job sessions, while direct restart
creates a fresh owner. Real resource admission now replaces the kit for source-owned execution;
old log-fitted conditional recovery is disabled there. Reprisal, remaining per-action effects,
incoming feedback and native audiovisual acceptance are open; see the handoff for exact boundaries.
Whole-duty completion is open.

The subsequent selected Reprisal90 regression is retained as a **failed** checkpoint in
`Builds/DsrReprisal20261108/`: 775/776 passed, one teardown failure, no skips and zero identity
drift. The teardown disposed the factory's engine before its model. The four tanks' independent
90 enemy-area path and factory selection are implemented; rendered geometry, callback clocks,
actual reduction and complete incoming settlement are not accepted. The handoff records hashes
and the exact passing subsets without promoting this failed run to acceptance.

The `Builds/DsrIncoming20261108/` checkpoint passes571/571 in13m7s, with zero failures/skips and
zero drift across1,470 inputs,63 DLLs, retained snapshots, datamining and installed CN packs.
Its39 source-action cases include the two mixed/unknown damage-type cases;18 planners and all15
DSR catalog strategies at50 seeds also pass. Enemy actions capture actual
HP write/readback and publish only after their original EffectResult confirmation, preserving
source/recipient identity, phase generation and packet target index. The runtime confirms the
whole recipient batch before dispatching source reactions and avoids double source-clock advance.
The damage basis is explicitly the existing post-mitigation duty path; shield absorption is unknown.
This does not calibrate the legacy scaled log amounts, exact barriers or native presentation.
The retained CN rules for Excogitation/Corundum still require HP below50%, without a threshold change.

The sealed `Builds/DsrResistance20261108/` offline checkpoint selects
an independent90 Arm's Length/Surecast source contract for all21 jobs and queues actual role
actions for source-owned Sanctity II. Six-second native grants require successful original input,
callback and unchanged source-aware logical/native status ownership; the120s cooldown belongs to
the real job session. Simplified practice's anonymous bot grant remains a legacy limitation.
Its exact frozen regression passes960/960 in32m6s, including72 source integration,356 shared
job-bridge and15 catalog cases at50 seeds. A separate559-case shared transport/local-loopback/BGM
run passes from the same DLLs; both identity checks report zero drift. These are not Dragonsong
multiplayer or native/rendered acceptance. The later `Builds/DsrCastCues20261108/` working changes
replace its fixed immunity timestamp with actual native cast observation and invalidate waiting
requests on cancellation/recast/context changes. The corrected build has zero errors;25/25 focused
checks pass in2m50s after preserving an earlier19/20 run whose push assertion preceded movement
settlement. The separate combined regression passes1,545/1,545 with no failures/skips in34m11s,
and its verifier confirms zero drift across1,540 inputs/63 DLLs, retained snapshots, datamining
and installed packs. It includes95 source-planned cases and15 DSR catalogs at50 seeds.
Only seven changed/new input snapshots
were added (103,776 bytes); unchanged snapshots and datamining inputs are reused.
The2s response lead and1.1s/0.4s budgets are strategy policy, not retail calibration. This does not
solve the remaining adaptive movement, exact incoming/shield math or full audiovisual requirement.

The resistance batch also retains a read-only meteor audit under `reference/`: the repeatable
`meteor-position-observations.cjs` hashes all six raw event/masterdata inputs and deduplicates
verbatim rows and cast identities before counting42 casts. It associates each comet with the
nearest preceding sampled Prey holder; this association is inferred, not an exported ownership
edge. Every associated holder has a position sample within100ms of the cast and is at least2.838y
from its comet. The sampled earlier positions support delayed placement, but do not calibrate
an exact snapshot offset or supply spawn packets. `meteor-video2-frame-selection.json` binds a
small reference contact sheet and the inherited, unrecalibrated video anchor. The current runtime
has not been changed from these observations; the sealed resistance regression does not certify a meteor placement repair.
All42 original comet instances also emit a targetability-off update44..45ms after their cast.
The current prewarmed actors inherit `EnemySpawnConfig.Targetable=false`; an earlier diagnosis
that they stayed targetable was incorrect and is withdrawn. These raw events do not establish
earlier targetability, model disappearance or a despawn clock. The next placement repair must
retain the actual caster for pending native effects and separately verify the visible body/link
lifetime; removing the actor at the targetability-off event would be unsupported.

The user handed this work to Claude on 2026-11-04 ("Claude takes over"): bring Codex's numerical
data into the Dragonsong duty, and give the NPC party real raid and mechanic logic, so the duty
runs as a fight and not only as a sequence of mechanics. See the ownership note in
`DEVELOPMENT-HANDOFF.md`.

## Where things stand

- The console runs only `Scenarios/Dragonsong` (`DragonsongControlDuty`, `Plugin.cs`). Codex's
  older `Scenarios/Dsr` duty, which has its own rules engine, NPC combat driver (`DsrNpcCombat`)
  and boss HP table (`DsrBossHealth`), is not registered.
- In Dragonsong a boss hit is a pass/fail check. `Severity` decides who dies; the flytext shows a
  fixed 40,000/80,000/120,000; party HP never moves. Boss HP is never set (engine default) and no
  phase depends on it.
- The bots do not attack, heal or mitigate. Their `*MoguAi` moves them to Mogu positions at fixed
  scenario times, reading the block's state (debuff order, letters).
- Codex's combat runtime (`Control/ClientCombatRuntime`, `IDsrNpcCombatResolver`) resolves NPC
  casts with the 21-job formulas and job models (damage, heals, shields, mitigation, MP). It is
  only driven by `DsrNpcCombat`, and its owner check accepts only `DsrScenario` or the actual-DSR
  attribute mode.

## Numerical sources

`Tools/FFLogsDsr` (`incoming.tsv`, `enemy-hp.tsv`, `party-hp.tsv` per kill; `combine` merges them)
gives, from the three FFLogs kills:

- `Sources/DSR/FFLogs/numbers.tsv`: per phase and boss ability, the median unmitigated hit over
  every kill, the 10th/90th percentiles, each kill's median and their spread. Hits a shield took
  whole carry no unmitigated amount and are left out.
- `Sources/DSR/FFLogs/enemy-hp.tsv`: boss max HP. All three kills agree exactly, and so does
  Codex's `DsrBossHealth`.
- `party-hp.tsv` per kill: player max HP (tanks 98-117k, the others 60-76k, buffs included).

Rows with a large `kill_spread` are not one number: stacks split between targets (P7 Akh Morn's
Edge), vulnerability doubles a hit (P5 Ascalon's Might), DoT sums differ by uptime. Each needs its
own rule before use.

Two facts shape the model:
- The logged unmitigated amount keeps the target's defence. A tank logs about 0.66 of what the
  others do on the same hit (P2 Ancient Quaga 53,929 against 79,892; P3 Final Chorus 61,484 against
  94,493), so the table keeps a tank amount and an other amount.
- Retail parties let through only a third to a half of a raidwide. On Final Chorus a non-tank lost
  32,244 of 94,493 and a tank 8,618; on P2 Ancient Quaga 27,827 of 79,892. `tank_lost` and
  `other_lost` keep that HP actually lost, so the party's mitigation and shields are in the data.

## Stages

1. **Incoming damage.** A Dragonsong boss hit on a party member takes its FFLogs unmitigated
   amount, with ±5% variance, through the target's mitigation and shields, and writes HP. A
   member at 0 HP dies (not when invincible). Mechanic failures still kill as before. Flytext
   shows the amount. Shared hits split.
2. **Party combat.** A Dragonsong driver like `DsrNpcCombat` runs each bot's rotation through
   `IDsrNpcCombatResolver` against the block's boss whenever the strategy's movement allows:
   DPS attack, healers heal whoever is low, and tanks mitigate busters. The runtime's owner check
   accepts the Dragonsong run. Boss max HP comes from the FFLogs table.
3. **HP gates and enrage.** Each phase's push and enrage, from the logs and BossMod: a boss at
   0 HP ends its phase at the retail point; a boss left alive at enrage wipes the party.
4. **Mechanic logic.** The strategies react to what happens (casts beginning, markers, debuffs,
   tethers, positions), not to scenario clock times, and the bots keep uptime between mechanics.

Each stage keeps the 50-seed Dragonsong, multiplayer and BGM tests green and gets its own tests.
Live checks need the game.

### Stage 4 starting point

`AiManager.Move(time, positions, ...)` schedules a move at a fixed scenario time. Its `positions`
lambda already reads the block's state when it runs, so it is reactive about where to go but not
about when. The engine raises `ActionResolved`, `StatusAdded`, `StatusLost` and `TetherEnded` to the
scenario. It raises no event when a cast begins or a head marker appears; those would come first.
The plan is to add triggers (`ai.On(cast begins / status gained / marker / tether)`) and move each
strategy's fixed times onto the retail cue that sets them. Then a block runs off its own events
even when the clock drifts (rows 9 and 10 of `DSR-P2P3-DIFF.md`). Between mechanics, an uptime
layer brings melee back into range of the boss.

## Progress

2026-11-04: the reducer and tables are done (`numbers.tsv`, `enemy-hp.tsv`). Stages 1 and 2 are
built and tested headless. Nothing is installed or seen in game.

Stage 1 code:
- Engine:
  - `Core/EnemyActions/IncomingDamage.cs` holds `IDutyNumbers` and `IncomingHit`;
  - `SimWorld.Numbers` is reset every run and set by the Dragonsong phase;
  - `DamageEffect` writes HP through `TakeHealth`/`ApplyDamage` at the damage delay;
  - `SimEnemy.HealthFloor`.
- Data: `Scenarios/Dragonsong/DragonsongNumbers.cs` and `.Data.cs` (generated from `numbers.tsv`).

How a hit with a number works:
- A bot loses what a retail member in its place lost (±5%), because it presses no party
  mitigation yet.
- The human player takes the unmitigated hit, times the retail party's share, through their own
  mitigation and shields.
- Failing a mechanic still kills, and a tank buster on a non-tank still kills. With a number, HP
  replaces the old "required mitigation" check.
- A hit without a number, or with the switch off, is the old pass/fail check.
- The bosses spawn with their FFLogs HP and are held at 1 HP, because no phase ends on HP yet.

Stage 2 code:
- `Scenarios/Dragonsong/DragonsongPartyCombat.cs`, driven from `ClientCombatRuntime.Tick`.
- The runtime's owner check, the NPC vitals (bot max HP from the i605 presets) and MP recovery
  accept a Dragonsong run while the switch is on.

The switch is `Configuration.DragonsongRealDamage`, off by default. Turn it on or off with the chat
command `/moniqi numbers on|off`; it takes effect at the next phase start. There is no console
toggle yet.

Tests:
- `DragonsongNumbersTests` (Final Chorus per role, death at low HP, off unchanged).
- `DragonsongPartyCombatTests` (logged boss HP, the bots wear it down, the 1-HP floor). These use
  a stand-in resolver. Codex's real runtime needs the game.

### What is real so far (user question, 2026-11-04)

- Real, from the three FFLogs kills: every boss hit's unmitigated amount and HP lost (auto-attacks
  included), and the bosses' max HP.
- Not real yet:
  - boss DoTs and debuff damage (Bleeding, Burns, Frostbite, Mortal Vow, Deep Freeze; they are in
    `numbers.tsv` but left out of the game table);
  - vulnerability multipliers (P5 Ascalon's Might);
  - enmity, tank swaps and invulnerabilities;
  - planned mitigation.
- Codex's bot rotation is a fixed per-job priority list (`CombatJobActionPolicy`): the first ready
  action in the list, with personal mitigation pressed whenever it comes off cooldown. It does not
  align burst to the fight, plan mitigation or heals to boss casts, swap tanks or play positionals.

The user's requirement: the bots learn from and imitate real players, with rotations, burst,
positionals and greed; heals and mitigation pressed for real; tanks that hold the boss, swap, use
invulnerabilities and mitigate.

### Imitating the logged players

The logs hold every player action, so the plan is to imitate them. `Tools/FFLogsDsr` now writes:

- `mitigation` writes `Sources/DSR/FFLogs/mitigation.tsv`. Per raidwide in each kill it lists the
  boss debuffs players had on it (Reprisal, Addle, Feint) and the player buffs up on at least half
  the targets (Heart of Light, Dark Missionary, Shield Samba, Sacred Soil, Temperance and so on),
  with the non-tanks' median unmitigated hit and HP lost.
- `actions` writes `player-actions.tsv` per kill. It holds every player cast with its time, target,
  position, facing, the boss nearest and the angle off its facing (for positionals), and the boss
  cast it followed.
- `actions` also writes `Sources/DSR/FFLogs/cooldowns.tsv`: every ability a player pressed at least
  30 s apart (burst, mitigation, invulnerabilities, Provoke/Shirk, healing cooldowns), with each use
  and its cue. For example, in kill TH9p:
  - the Gunbreaker Provokes on Heavenly Heel in P2 and P5;
  - both tanks use their invulnerability together at P3 81 s and at P6 148-151 s.

The three kills have 14 jobs: WAR, DRK, GNB; SCH, AST, WHM, SGE; MNK, DRG, NIN, SAM; DNC, BRD;
BLM, RDM. PLD, MCH, SMN, RPR, VPR and PCT need a role-level stand-in.

Next:
1. Tanks: enmity and the boss's target, the logged Provoke/Shirk swaps, invulnerabilities and
   mitigation keyed to their boss cue (the boss cast begun, its occurrence), not the clock.
   Built 2026-11-04, see "Tanks" below.
2. Party mitigation and healing cooldowns from `mitigation.tsv` and `cooldowns.tsv`. A hit then
   takes the logged HP lost, scaled by the mitigation the party has up now against what the retail
   party had up (calibrated by construction). Built 2026-11-04, see "Healers and party mitigation"
   below.
3. Burst windows and DPS cooldowns from `cooldowns.tsv`, with the GCD filler from the job models.
   Built 2026-11-04, see "Burst windows" below.
4. Positionals and uptime from the angles and distances in `player-actions.tsv`. Built
   2026-11-04, see "Positionals and uptime" below.
5. Boss DoTs and vulnerabilities.

### Tanks (built 2026-11-04, headless tests only)

`Scenarios/Dragonsong/DragonsongFight.cs` is the phase's `SimWorld.Numbers` while the switch is on.
It holds the hit table, the bosses' HP, enmity, the tank plan and the bots' cooldowns.

- **Enmity.**
  - Each boss attacks its holder. A block asks for the tank its strategy expects
    (`DragonsongFight.Tank(world, boss, role)`); the first ask picks that tank up, and after that
    the boss stays on its holder until another tank Provokes.
  - Auto-attacks (`DragonsongAutoAttack.Swings`), Heavenly Heel and Ascalon's Might (P2, both
    P5 blocks) target the holder.
  - A bot tank Provokes on the plan. The human player's own Provoke (7533, resolved on the boss)
    moves enmity too (`IDutyNumbers.OnPlayerAction`, from `Game.DispatchPlayerActions`). If the
    human does not press it, the boss stays where it is. Ascalon's Might now kills a tank carrying
    Heavenly Heel's physical vulnerability.
- **The plan.** Each block schedules what the retail tanks pressed, from `cooldowns.tsv` and
  `incoming.tsv`, cited where it is scheduled:
  - Heavenly Heel (P2, P5 Wrath, P5 Death; `DragonsongFight.HeelSwap`): the off tank Provokes
    0.8s into the cast. The Heel tank presses a short cooldown and Reprisal; the off tank presses
    Rampart, its 30% and a short cooldown. In P2 and P5 Wrath the main tank Provokes back 11.3s in.
  - P2: Rampart and a short cooldown for the opening Mights, plus the others' cover (2026-11-04,
    after the first live run: the bot Warrior died to the third Might 12s in, at 59k a hit on 85k
    HP). The logged main tanks also carried the other tank's single-target cooldown (Nascent Glint,
    Heart of Corundum) and a healer's (Aquaveil, Haima, The Bole, Exaltation). Their Mights went
    through at 0.42-0.65 with 7-56k absorbed, 17.7-43.4k lost on 98k HP; Rampart and
    Bloodwhetting alone let 0.72 through. Now the healers' tank cooldown and shield and the off
    tank's `TankCover` (Intervention, Nascent Flash, Oblation, Heart of Corundum) go on the main
    tank before the first Might, and Bloodwhetting gives its Stem the Tide barrier. The second live
    run with that still lost the tank on the third Might: the Mights came in at 36-43k, inside the
    logged range, but nothing healed it between them. In two kills Excogitation (31-32k) and
    Catharsis of Corundum (15-17k) went off on the second Might; Codex's runtime answers
    Excogitation as unsupported. Now the Scholar's `TankShield` is Excogitation, and a hit that
    leaves its holder below half sets off Excogitation (0.32 of max HP) and Catharsis (0.165)
    (`IDutyNumbers.Damaged`, `DragonsongFight.BelowHalf`). A third live run still lost it: after
    two Mights the bot tank sat just above half of its 84,760 HP, so Excogitation waited, and the
    third (43k) killed it. The logged tanks had about 98k and sat at 34-40% there.
  - Party HP (2026-11-05): the bots' max HP (Codex's combat presets) is 13-14% under the logged
    party's for every role (tanks 98,432, melee 68,550, physical ranged 68,687, casters 61,688,
    healers 61,980, medians of the three kills). The bots' own heals are on the presets' scale, so a
    bot's hits are now scaled by its max HP over the logged one (`IDutyNumbers.HpScale`): each takes
    the share of HP a retail member in its place took. The human player's hits stay as logged.
    Both tanks' 30% and short cooldowns
    for the Holy Shield Bash charges, Dark Missionary/Heart of Light and Reprisal for Ancient Quaga.
  - P3 Soul Tether (about 250k a tank) and P6's double Cauterize (about 230k on the front tank):
    both tanks' invulnerabilities, as in all three kills.
- **Presses.** `DragonsongPartyCombat` presses the due entries first, for a bot tank that is free.
  - The press uses the level 90 action of the bot's job (`DragonsongFight.Kit`) and puts its
    statuses on the tank, the party within 30y, or the boss (Reprisal). It plays the action and
    starts its cooldown.
  - Recasts come from the CN Action sheet; durations from the logs' applybuff durations.
  - An action on cooldown is skipped. An entry waits 2s for its tank, then drops. The human player
    is never pressed for.
- **Hits.**
  - A tank-direct hit (one no non-tank took in any kill, plus the front of P6's Cauterize, which
    keeps its logged 230k tank amount) takes the tank's own unmitigated amount. It goes through the
    tank's statuses and the caster's debuffs (Reprisal, Addle, Feint), then its shields.
  - Hallowed Ground and Superbolide take nothing; Holmgang and Living Dead hold the tank at 1 HP.
    Superbolide drops its user to 1 HP.
  - `Mitigation.ByStatusId` gained the level 90 30% cooldowns, Addle, Feint and Aquaveil.
- **Tests.** `DragonsongTankingTests` covers the Heel swap and back, a human off tank who does not
  Provoke and then does, both tanks invulnerable at Soul Tether, and a Heel through Rampart,
  Vengeance, Holmgang and Hallowed Ground.

Not yet:
- P7's Trinity swaps (the logs show a Provoke around every Trinity pair). The other phases' tank
  cooldowns beyond the moments above. Shirk. The tanks' Provokes at phase starts (the first ask picks
  the boss up without one).
- Cooldowns reset with each phase's `DragonsongFight`.
- Living Dead's Walking Dead healing requirement.

### Healers and party mitigation (built 2026-11-04, headless tests only)

- **The retail plan per raidwide.** `Tools/FFLogsDsr partyplan` writes
  `Sources/DSR/FFLogs/party-plan.tsv`; `Scenarios/Dragonsong/DragonsongFight.Plan.cs` is generated
  from it. A raidwide is one enemy ability hitting six or more players within 1.5s. Per phase and
  raidwide it holds:
  - the cue: the enemy cast whose bar ends on the hit, and the seconds from its start to the hit;
  - the factor: the median share the percentage mitigation on a non-tank and on the enemy let
    through (shields left out), by damage type;
  - the kinds up in at least half the kills able to give them: Reprisal, Addle, Feint, a tank's
    party mitigation, a ranged's (Troubadour, Tactician, Shield Samba), Magick Barrier, a healer's
    field (Sacred Soil, Kerachole, Collective Unconscious), a healer's big one (Temperance,
    Expedient, Holos), Fey Illumination.
  - Examples: P2 Ancient Quaga let through 56.1% with Reprisal, Addle, Feint, a tank's party
    mitigation, a field and a big one; P3 Final Chorus 72.9%; P6's second Akh Morn 45.4%.
- **Presses.** `IDutyNumbers.ActionStarted`, called by `EnemyActionHandler.Start` for an enemy's
  action, hands the fight each enemy cast. When it is a raidwide's cue (or the raidwide itself),
  one bot able to give each kind presses it, timed to be up 2.5s before the hit. A kind with no bot
  able to give it, or every giver on cooldown, is missing. Final Chorus has no cast bar ending on
  it in the logs; its cue is Nidhogg's Final Chorus cast (hand-set, `HandCues`).
- **Healers on Heavenly Heel** (`HeelSwap`): each healer bot puts its tank cooldown (Aquaveil,
  Protraction, Exaltation, Taurochole) on the Heel tank 1.5s in and its shield (Divine Benison,
  Celestial Intersection, Haima) 2.2s in, then a shield on the off tank 5.5s in before the Mights.
  Benison and Intersection have two charges.
- **Hits.** Any hit that is not tank-direct, on a bot or on the human player alike, takes the HP a
  retail member lost, times what the mitigation up now lets through over the retail factor, then
  less the target's shields. With the retail plan up it is the logged hit; a missing kind makes it
  bigger (Final Chorus taken bare is 11.8k on a tank, 44.2k on the others, against the logged
  8.6k and 32.2k).
  - Mitigation up now is the target's statuses and the enemy's debuffs. Those count the caster's
    own and, through `IDutyNumbers.EnemyDebuffs`, those on any enemy the party debuffed, since the
    retail Reprisals on the boss count against its helpers' hits.
  - The human player's Reprisal, Addle or Feint on a boss counts like a bot's.
  - `Mitigation.ByStatusId` gained the party role buffs, Passage of Arms and the healer statuses.
  - The old split (a bot took the logged HP lost, the human the unmitigated hit times the retail
    share) is gone.
- **Tests.** `DragonsongPartyMitigationTests` covers the Final Chorus plan pressed, the healers'
  cooldowns on the Heel swap, and a Reprisal on Thordan counted against another caster's hit.
  `DragonsongNumbersTests` now expects Final Chorus taken bare.

Not yet:
- The standard party has no Red Mage, Machinist, Dancer, Sage or Astrologian, so Magick Barrier,
  Kerachole and the like never come up; that party takes more where the retail plan had them.
- Healing. The healers press cooldowns, but the heals themselves are still Codex's job models.
- Party shields (Succor, Eukrasian Prognosis, Divine Veil's real shield) are only in the logged HP
  lost, not pressed. A tank's shield the bots press is counted on top: a small overlap on the
  tanks.
- Charges recharge on their own here; retail's recharge one after another.
- The raidwide factor is a median over non-tanks; a tank's share uses the same ratio.

### Burst windows (built 2026-11-04, headless tests only)

Codex's rotation presses a burst action the moment it is ready. The retail parties line their
two-minute raid buffs up and push them to when the boss is up.

- **The windows** (`Scenarios/Dragonsong/DragonsongFight.Burst.cs`). Per kill and phase, the raid
  buffs (Battle Litany, Brotherhood, Battle Voice, Radiant Finale, Divination, Chain Stratagem,
  Embolden, Technical Step, Dokumori) grouped within 20s; each group's first use; then the median
  of each phase's first and second group over the kills (`cooldowns.tsv`).
  - Phase log time: P2 2.4 and 154.0; P3 86.4; P4.5 20.8; P5 59.7; P6 4.5 and 129.7; P7 31.2
    and 152.6. P4 has none.
  - The windows are the opener's two-minute cycle, each pushed to when the boss is up. P7's
    spread most (10.0, 31.2 and 68.4), since P7 starts later the longer P6 ran.
- **The hold.** A bot holds a burst action outside a window when the next window this phase is
  nearer than half the action's recast. In a window (from 1s before to 15s after it opens), or
  with no window near, it presses as Codex's priority says.
  - Burst per job, in Codex's keys: the raid buff, plus the personal burst the logs show pressed
    with it.
  - Two-minute ones (Living Shadow, Ikishoten, Raging Strikes, Devilment, Manafication) go only in
    the windows. One-minute ones (Lance Charge, Riddle of Fire, No Mercy, Delirium, Inner Release)
    go in the windows and again a minute after, as in the logs.
  - Ley Lines, used every ~60s in the logs on its two charges, is left free.
- **Plumbing.**
  - Each block tells the fight where it sits on its phase's log clock: `DragonsongFight.Clock`,
    with the offset its `DragonsongChoreography.Play` takes.
  - `CombatJobActionPolicy.Select` takes an optional `held` filter. `ClientCombatJobModels`
    passes `DragonsongFight.Holds` for a Dragonsong bot, and nothing anywhere else.
- **Damage.** A raid buff a bot presses already reaches the other bots' damage through Codex's
  party buff coordinator (`ClientCombatPartyBuffs`: each status on a party member or the boss is
  fed to every model). No phase ends on HP yet (stage 3), so the burst shows in the numbers only.
- **Tests.**
  - `DragonsongBurstTests`: the Dragoon keeps Battle Litany for P5's window and not Lance Charge;
    both go in the window; P4 holds nothing.
  - `CombatJobModelBridgeTests.AHeldActionIsPassedOver`: a held Chain Stratagem is passed over.

Not yet:
- The order inside a window (retail's Technical Step and Brotherhood first, the rest in the next
  few seconds) is Codex's priority, not the logs'.
- Pots, and the GCD side of burst (each job's burst-window GCDs, e.g. DRG's Geirskogul and
  Nastrond under Life of the Dragon) are Codex's models.
- A block run alone starts with every cooldown ready: its bots burst at the block's first window
  or, with none near, at once.
- Live check that the hold works through the real models in game.

### Positionals and uptime (built 2026-11-04, headless tests only)

- **The logs.** `Tools/FFLogsDsr positionals` writes `Sources/DSR/FFLogs/positionals.tsv`: per
  player hit on an enemy, the distance between centres and the bearing off the enemy's facing.
  - The player's position is its cast's; the enemy's position and facing are the damage event's.
  - FFLogs facing runs from +x towards +y; the game's is pi/2 minus it. The console check:
    132 of 134 boss auto-attacks land on a tank within 30 degrees of the front.
  - `actions` (`player-actions.tsv`) had the raw FFLogs facing; it now uses the game's too.
  - True North (status 1250) at the cast is recorded per hit.
- **Retail.** On the level 90 positionals, about 60% landed (44-68% by ability): 24-56% from the
  right side, 4-33% under True North. The rest missed. Some of that is noise: the facing is the
  damage event's, about 0.6s after the cast.
  - DRG Chaotic Spring 64%, Fang and Claw 60%, Wheeling Thrust 61%.
  - MNK Demolish 57%, Snap Punch 58%.
  - NIN Aeolian Edge 60%, Armor Crush 68%.
  - SAM Gekko 44%, Kasha 68%.
  - The melee stood 8-9y from the boss centre, inside its hitbox reach.
- **The bots.**
  - Codex's job source counts every bot positional as landed (`REAR_POSITIONAL` and
    `FLANK_POSITIONAL` default on). The engine now takes a `positional` op
    (`Tools/JobEngineBuild/headless/entry.ts`, rebuilt into `Native/JobEngine/Generated`; a
    rebuild before the change reproduced the bundle byte for byte).
  - `CombatJobModelBridge.SetPositional` sets the two. Before each press, a Dragonsong melee
    bot's side against its target decides them (`ClientCombatJobModels.Positioned`): rear past
    135 degrees off the facing, a flank from 45 to 135, as `PrepareNpcState` already split them.
  - Off its side for a positional weaponskill, the bot presses True North first when it has a
    charge (`TrueNorthFirst`); Codex's priority never pressed it.
  - Outside Dragonsong nothing changes.
- **Uptime.** Headless P2 Strength: the melee bots were within 3y of Thordan's hitbox on 98% of
  the samples he was targetable, and the tanks on 96%. That was 54% rear, 36% flank, 8% front: the
  strategies already park the melee behind and beside the boss. No change.
- **Tests.** `CombatPositionalTests`: a Dragoon's Chaotic Spring after Disembowel from a flank is
  300/340 of the same hit from the rear. True North first is not covered headless; it needs the
  live runtime.
- The engine's own smoke test (`smoke.cjs`) fails WHM, SCH, AST, BRD and RDM with the bundle from
  before the change too: their first ready action is refused.

Not yet:
- The bots do not move to a positional between mechanics; they keep the strategy's spot.
- Uptime in the other blocks is not measured.
- Live check in game.

Still open:
- Stage 2:
  - the bots' party shields (party mitigation and the healers' tank cooldowns are built, see
    "Healers and party mitigation");
  - melee uptime;
  - a console toggle;
  - a live check that Codex's job models act and heal in Dragonsong.
- Stage 3: HP gates and enrage.
- Stage 4: event-driven strategies.
