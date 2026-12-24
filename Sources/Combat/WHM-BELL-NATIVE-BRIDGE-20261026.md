# WHM Liturgy native bridge

2026-12-23 JST · The ground callback now compares the source clock with its placement deadline using the source scheduler's `Debug.epsilon`. Repeated fractional advances can move the display clock a few floating-point units beyond the deadline while the source is processing that same expiry tick. The previous strict comparison discarded the final pulse after the source had already consumed the stacks. Instance, confirmation, owner and recipient checks still apply.

Three focused cases reproduced the loss before the change. At 20 and 60 frames per second two incoming hits each consumed one stack, then the three remaining stacks produced one final pulse. A further two seconds produced no duplicate. The P4 start at seed 635 crossed Delta with the Scholar at 54,058 HP before a 44,603 Distant World hit and reached the first P6 Cosmo Memory. These are development replays.

This adapter connects the pinned source Bell callbacks to confirmed native incoming HP loss and a fixed, confirmed ground position. It does not create a new healing formula or replace the source's pet normalization.

## Authority and identities

- Source checkout: `External/xivintheshell`, commit `a880ff8721bc1f159bbadb1b8276b428f72a6fd7`, unchanged.
- Version profile: `Rules/cn-2026.10.06/ground-effects.json`.
- Installed action rows: `cn-whm-ground-action-metadata-20261026.json`, also retained in `cn-job-bridge-data-v5.json`.
- 25862 is the actual placement input, with a submitted ground vector and 30 m placement range. 28509 is the actual manual dismissal input. 25863 is the 20 m derived healing action.
- The original synthetic `LITURGY_TRIGGER` is not exposed as an executable native input. Original source `ACTIONS.id` values remain unchanged; an explicit `nativeInputActionId` admits the real dismissal input only.

The source retains five stacks, its own 20 s resource lifetime, one-second trigger helper cooldown, 425 trigger potency, 212 per unused stack and `WhmPet` healing modifiers. The displayed 400/200 descriptions do not replace those normalized source values.

## Successful boundaries

`CombatResolutionService` and `ApplyIncomingBatch` publish `CombatConfirmedIncomingDamage` only after successful native confirmation and final matching HP readback. Receipts retain original execution, indexed response sequence, exact owned target token, before/after HP and absorbed shield amount. Replaying an execution does not publish another receipt. Partial batches publish only independently confirmed targets.

The runtime maps receipt world time to the recipient source model clock. `ObserveIncomingDamage` accepts current/future events within the source's advance bound; it never rewinds or clamps a late event. A disappeared attacker or subsequent HP change does not invalidate an already confirmed receipt. The current recipient identity and living owner still matter.

Positive confirmed HP loss queues an original `Resources.Event`. The callback checks the exact confirmed ground instance, then invokes the existing `LITURGY_TRIGGER.onConfirm` and source cooldown. Predicted placement, protected damage, zero HP loss and old-instance receipts cannot authorize a pulse.

Ground placement becomes active only after the placement's native marker is emitted and confirmed. It retains the actual world vector rather than substituting caster position. Ordinary advances project living owned party members around that fixed anchor; incoming pulses retain their own frozen roster. Expiry uses the current projected roster. Native delivery excludes stale/dead targets and uses the ground origin for range and presentation.

Manual dismissal releases its 28509 native input marker before delivering derived 25863 healing. The input's native request sequence is consumed by the marker once; the helper carries zero native request sequence. Empty ground range still consumes the original dismissal resource and completes its real input without inventing a heal. Failure leaves an uncertain source model stopped without replay or fabricated resource rollback.

Advancing a dead owned source cancels unfinished source casts through the original cancellation operation, discards uncommitted native responses and retires ground ownership. Source time and cooldowns continue; outgoing events while that owner is dead are cancelled. This does not invent job-specific death resource resets or roll back already confirmed instant source consumption.

## Integration and limits

- `OwnedWorldCombatTransport.IncomingDamageConfirmed` is the published event.
- `CombatJobModelBridge.ObserveIncomingDamage(receipt, sourceEventTime)` queues the source reaction.
- `Press` accepts optional trailing `Vector3? groundPosition` in world coordinates.
- `NativeMetadata(actionId)`, `GroundEffectReason` and `IncomingDamageFeedbackReason` expose adapter diagnostics.
- Full shield absorption is represented separately and is not admitted as health damage. Its Bell-trigger semantics remain explicitly uncalibrated in this adapter.
- Bell NPC/pet model identity and its rendered placement have not been independently accepted in the real client by these tests. The adapter proves owned HP delivery and anchor geometry with native fakes; it does not claim visual pet fidelity.
- The existing source-normalized numerical reference label remains. No new calibration claim is made.

## Verification

- `JobEngineTests --ground-effects`: 21 checks, including future scheduling, original helper cooldown, remaining-stack expiry, native aliases, retirement and manual dismissal.
- Existing source suite: 428 checks across all 21 standard jobs, BLU excluded.
- `CombatGroundHealingTests`: fixed-origin moving caster, dynamic party expiry, exact native request ownership, empty range, pending/dead owner rejection, native failure/readback mismatch, batch indexing and historical confirmed receipt handling.
- Combined native regression results are retained at `Builds/AllJobsPercentSource20261026/results/bell-combined.trx`.
