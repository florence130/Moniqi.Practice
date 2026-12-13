# Source-owned multi-center healing

This additive owned-world reference contract bridges DNC Curing Waltz (16015). The pinned original engine remains the cooldown, application-delay and snapshot authority; standalone sessions retain the original behavior. BLU is excluded.

## Evidence and version

Installed CN build `2026.10.06.0000.0000` Action 16015 specifies 300 cure potency, self-centered radius 5, and the same effect around the actual dance partner. The complete read-only Action rows are retained in `Sources/Combat/cn-curing-waltz-actions.json`; the versioned rule records that file's SHA256. The [official DNC guide](https://na.finalfantasyxiv.com/jobguide/dancer/) agrees with potency 300 and radius 5. The [official 7.1 notes](https://eu.finalfantasyxiv.com/lodestone/topics/detail/9b42b2425f3a680caea3281ccd65c99677cb00e2) describe the previous radius 3 increasing to 5; the [5.1 notes](https://na.finalfantasyxiv.com/lodestone/topics/detail/3a23a8ba13b2c4152681ec4fa5716915b851002f) preserve the older potency 200 to 300 change. The [Balance skill overview](https://www.thebalanceffxiv.com/jobs/ranged/dancer/skills-overview/) explicitly describes stacking both overlapping centers.

Source commit `a880ff8721bc1f159bbadb1b8276b428f72a6fd7` DNC.ts supplies the unchanged 60-second cooldown and 0.58-second application delay. Its owned adapter supplies two original Potency snapshots of 300 at the original confirmation callback and resolves them at the original application callback. Original expected-critical normalization and existing modifiers are reused; there is no new critical RNG, cooldown arithmetic or scheduler.

## Delivery and identity

The input freezes exact owned party tokens and the confirmed partner revision. At application, current native world positions, living/current party membership, and the original partner's own-source native link statuses are revalidated. The source's abstract default dance-partner resource is never treated as a real recipient. The radius-plus-recipient-hitbox calculation is explicitly a geometry reference contract, not calibrated server collision evidence.

The source center emits the original 16015 response once and confirms its actual HP results. The partner center uses the existing HP/floating channel, with `GlobalSequence=0` and `ResponseEmissionStarted=false`; `ParentExecutionId` and `ParentGlobalSequence` identify the actual primary receipt. It does not replay the original ability or invent a partner helper packet. Overlap produces two distinct heals, including two full-overheal receipts. A dead, replaced, unlinked or departed partner cancels only that center. Source death, cancellation or disposal retires unapplied work without refunding the original spent cooldown.

Partial secondary confirmation stops the model without replay or compensating HP changes. Previously confirmed primary/secondary results remain auditable. This is not a claim that an uncertain native mutation can be automatically rolled back.

## API and strategy boundary

`CombatJobModelAction.MultiCenterHealing` is an optional trailing metadata flag derived from the reviewed job/level catalog; all older actions default false. `CombatJobModelBridge.MultiCenterHealingRules` and `FindMultiCenterHealingRule(uint actionId)` expose the same rules. This mechanism does not authorize new NPC automatic choices; the root integration excludes this family from the old generic HP-threshold self-recovery selector. Manual inputs and explicit probes retain the real positive potency.

## Verification and remaining limits

The shared final run passed 69 tests: 14 new multi-center behavior cases and the affected existing dance-partner/healing-payload cases. A final metadata-only change passed its focused case, and the exact final generated bundle passed all 428 original source checks across 21 jobs. Evidence paths are in the frozen task handoff. Initial import-order failures and the subsequent fixture-only range failures are retained, not overwritten. The source module follows existing import order because the pinned game/modifier modules have a cyclic initialization dependency.

No actual native Curing Waltz input, injured-player healing, retail healing-number/critical-roll calibration or partner helper animation has been accepted. Installed same-name helper rows 17467 and 17595 both have older radius 3 and do not establish which helper belongs to the partner; neither is used. The shared physical-job healing normalization (including DEX/main-stat context) remains reference/unvalidated. Partner-specific native emitter/timeline presentation and server geometry remain open. These limitations do not change the original standalone profile or the existing dance-partner mechanism.
