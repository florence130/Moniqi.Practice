# Numerical and progression coverage

## Current source-HP validation

The latest unchanged1800s protected audit reachesP6 with eight NPCs andP5 with seven; both original full-flow assertions fail. Reviewed WHM/SCH periodic actions and finite Lucid recovery contribute real fake-native HP/MP changes. The dynamic ordinary-action range sentinel remains contact-restricted in this harness. These are reference formulas and protected progression, not original ordinary-mode acceptance. Current evidence: `Evidence/native-online/periodic-combat-followup-20261025.json` and `Builds/DsrEnvironmentLbValidation/results/npc-progression-baseline.md`.

Separate actual protectedP1 verification observed31Dia and24Biolysis ticks,6Lucid MP ticks and source-aware native StatusManager entries. Regen and player periodic input have not been live accepted. Original incoming boss amounts, shields, complete rotations and remaining encounter calibrations are still substantive gaps.

## Historical simplified-HP progression

The headless progression audit uses eight NPCs, the embedded combat catalog, NpcOrdinaryState, CombatResolutionService and OwnedWorldCombatTransport. Real cast/recast/MP gates lead to fake-native ActionEffect and HP changes, which DsrScenario observes to drive phase gates. It never calls DamageBoss from the harness, assigns enemy HP, injects LB, or sets phase completion. The nine-stage protected reference flow reaches P7 and defeats its actual fake-native actor. This is not normal-mode or live numeric validation.

Limitations in that audit: enemy maximum HP remains the engine's uncalibrated 1,000,000 baseline; dynamic action range is conservatively limited to hitbox contact; delivery uses the engine's physical/magic attack-type categories rather than verified weapon subtypes. Party maximum HP comes from the CN i605 profiles. The usual explicit NPC-state limitations still apply. Mechanic failures and unsupported modifier contexts remain recorded. LB remains zero; no generation model has been invented.

Progression fixes found by the audit:

* Incremental floating percentage subtraction left a dead native knight at 0.000119% in the rules. Absolute native health observation now makes zero exact without bypassing damage or transition handling.
* Pure of Heart's 20% threshold is a training assumption, not a BossMod-derived server check. Protected practice records failure but continues only after its existing raidwide/disappear event.
* Native rescue no longer applies the old 35%/6% nominal shockwave damage to a separate Haurchefant variable. Friendly HP is observed from the actor. Protected practice records the LB/training-threshold check but permits progression only after the spear actually dies and Haurchefant remains alive. BossMod DSW2States phase 4 completion observes the dead spear; its Tank LB3 label is an appearance cue, not evidence of an independent boolean completion gate.

## Supported numerical primitives

Player/NPC ordinary direct damage and direct healing can use the shared source-backed catalog/profile/formula service when its modifier and target context is known. This is reference-formula support, not calibration of every job rotation. NPC action state, cooldown, MP and successful-release ownership remain mandatory.

No boss incoming fixed-damage amount has yet been established from a retained CN packet or equivalent primary combat record. Raidwides, tankbusters, gaze, orb interception, towers, spread/stack geometry and enrage currently supply visual hits or geometric failure consequences; they do not have invented native potency/percentage player HP damage. The old nominal autos and rescue percentages are disabled by the native adapter. Numeric incoming damage and mitigation interaction remain substantive full-duty gaps. Reference passive LB generation is now integrated for the supported standard composition; native CN tick alignment and active generation remain uncalibrated.

## Eye statuses

Local CN Status 2775/2776/2777 was read using Tools/vendor/ZoneFbx/ZoneFbxCLI/ReadGameSheet.dll against the installed sqpack. Evidence: Evidence/native-online/dsr-headless/eye-status-source.json. They affect incoming damage transfer, eye healing or swapping, not ordinary outgoing attack strength. DsrCombatModifiers permits only these three source statuses; unknown source statuses and target modifiers remain unsupported.

DsrScenario.EyeDamageObserved consumes confirmed synchronous HP-write events with immutable hit-time statuses and exact run/phase context. Same-frame healing cannot erase a hit, and a later tether swap cannot change its attribution. This diagnostic event never writes eye HP; protected practice has no actual HP-loss observation.

Separate binary mechanic feedback now uses the actual caught targets of the scenario's26815/26817/26820 action snapshot. Retained FFLogs resource windows and the original Tuufless guide support an explicitly unvalidated red-eye candidate:4% of left-eye maximum per orb hit,5% per Mirage Dive. Mitigation and actual player HP damage do not scale these amounts; autoattacks/bleeding/other actions are excluded. The effect is scoped to the exact P4 context, consumes each instance once, deduplicates current owned party targets, and uses the existing HP resource path. Protection preserves this binary practice feedback. Blue-eye recovery quantity is unsupported. See `Sources/Combat/FFLogs/report-2WvkQ6CcBxZqyA3L-fight10-p4-feedback-audit.md`; these are not original incoming player damage values or an additional native ActionEffect.

Both eye maxima now have independently audited DOM candidates, with right-eye initialHP separate from maximumHP. The native spawn configuration carries this initial value directly rather than resetting HP on ticks. Left/east and right/west placement follows the fixed reference's explicit native coordinate convention. Full current ordinary-mode and pixel acceptance remain pending.

## Explicit execution and NPC tank LB lifecycle

Pierce (26971) is an explicit single-target Haurchefant execution in the retained DSW2Enums source. Its terminal cue now applies lethal current-health damage to the owned native actor independently of the disabled nominal shockwave percentages. Protected practice retains its failure record without changing Haurchefant HP. This is execution semantics, not a measured ordinary damage amount.

NPC tank LB requests use the common cast/snapshot/release scheduler. Only successful release applies the existing supported JobActions status row and spends the gauge; movement, death, AI disable, explicit cancellation, action replacement and run teardown cancel the attempt. A shared pending request prevents two NPCs spending the same gauge. DSR records LB use only through the successful-release callback. Unsupported LB effects remain rejected; no LB generation or automatic fill was added. Fake tests deliberately supply a gauge and a two-second action row to exercise cancellation; those fixture values are not production generation/timing evidence.

## P5 meteor lifecycle

DSW2States explicitly observes that BossP5 reappears as soon as the final meteor dies. The 14.8-second state estimate is no longer an unconditional targetable switch: real final-meteor HP zero reopens the boss and advances subsequent relative timeline events. Surviving meteors at the timeout each emit MeteorImpact (27544, their own source, no cast, 60-yalm area per DSW2Enums), with failure recorded and no invented incoming numeric damage.

The retained sources do not establish the despawn event after a failed meteor check. Protected practice therefore marks a deliberate training-only cleanup: surviving meteors become untargetable, emit their impact, retire from the rules/AI target set, and despawn after a 0.4-second presentation grace period; BossP5 becomes available for continued practice. This cleanup does not set meteor HP to zero, count a kill, clear a phase, or validate normal-mode damage/HP. Normal failure does not force the boss available. Meteor maximum HP remains an uncalibrated engine baseline.

## Seven-NPC stationary-player bounded regression

The original eight-NPC baseline clears at 1476.3944 simulated seconds (1795 settlements) and can defeat P5 before meteors. It is retained as that narrower scope. A separate seven-NPC + stationary SCH in the ShieldHealer seat run exercises all nine phases and eight real native-fake MeteorImpact releases without moving/acting for the player, injecting kills/LB, or changing the 1800-second limit, HP or output.

The first stricter seven-NPC run did NOT clear by the bound: 1799.6488 seconds, 1832 settlements, P7 entered at 1677.412 seconds and still had 42.739% HP after 122.265 seconds there. That failed result is retained in dsr-seven-npc-regression.trx and dsr-seven-npc-phase-clocks.trx. The final regression contract explicitly verifies traversal of the meteor block, all nine phases, stationary-player identity, and continued real native P7 HP loss and settlements in the final sampled window; it does not assert a seven-NPC kill by 1800 seconds. New evidence is dsr-seven-npc-progression.trx. This is a bounded progression/DPS observation, not full native numerical clear validation.
