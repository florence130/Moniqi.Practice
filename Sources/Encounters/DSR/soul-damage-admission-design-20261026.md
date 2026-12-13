# Shared outgoing damage admission, proposed boundary

This checkpoint began as a boundary design; packages24/25 now implement direct/automatic/ground permission through the shared transport. The actual attacking party member needs2748 for the original right eye or2749 for the original left eye. Periodic snapshot-versus-tick permission remains explicitly unresolved. No missing-buff instant-death substitute was added.

## Current implementation and native evidence

`CombatDamageAdmissionQuote` binds source/target tokens, action/category, phase identity and the actual permit SimStatus object/revision. The owned transport rechecks the quote before HP mutation. Source-model mixed AoE retains separate allowed/denied recipients and one original input acknowledgement. Ordinary direct and periodic services use the same boundary. Existing non-damage hostile utility grants and combo-derived self recovery are preserved. A denied target publishes no successful damage receipt.

Known denial uses Invulnerable type7 with zero parameters/value and the original action marker, as supported by the [pinned primary decoder](https://github.com/awgil/ffxiv_bossmod/blob/11867936fd87cfe38728deeb4f987a3a249584c4/BossMod/Data/ActionEffect.cs). Unresolved periodic applications acknowledge with only the marker and an unsupported receipt; unresolved ticks consume their reservation without damage or ability replay. This reference presentation is not a captured DSR server-packet claim.

Combined checks178/178 pass in `Builds/EyeDamageAdmission20261026/results/admission-final.trx`; final source-bridge coverage additionally passes32 cases plus the corrected non-damage-grant fixture. Its initial assertion incorrectly expected native status mirroring without the existing external party-effect coordinator. The final fixture verifies the actual confirmed grant, original sequence and owned recipient. Scenario quote/lifetime checks84/84 and the affected soul suite26/26 also pass.

Actual `Evidence/native-online/eye-permission-20261026T0715344440722Z` confirms BroilIV25865 sequence0→1 against left eye1073806856 while player269040004 lacks2749. Denied receiptGlobal27 has HP3851474→same, delta0; native LastUsed=LastHandled=1, no player/NPC model fault, and11 permitted NPC damage receipts remain. Original GCD is still active; source MP is consumed with its normal tick. Normal leave restores SCH28/settings and removes owned actors. Rendered immunity text and periodic permission remain unaccepted.

The first package24 attempt submitted no input because strict native range returned565. Package25 uses the original option-respecting AutoFaceTargetPosition helper at most once, then still requires range0. Actual range changes565→0 before input. This proves that helper resolves this observed condition, not that565 universally means facing. No raw rotation/position/config write or range bypass was introduced.

## Why an ApplyDamage-only predicate is insufficient

`CombatResolutionService.Apply` emits its damage response at line260before calling transport.ApplyDamage at line267. `CombatJobModelBridge` similarly emits the selected source targets before applying their HP deltas. Refusing at `SimCharacter.ApplyDamage` alone would leave a nonzero native damage entry with unchanged HP and trigger the existing partial/fault mismatch handling. `CombatResolutionPeriodic` and source periodic events also calculate an expected delta before presenting their tick. A refusal must be a typed non-emission result, not a silent zero from an otherwise accepted settlement.

## Minimum shared contract

An optional damage-admission transport contract should return an immutable quote for a bound source, bound target, action identity and damage category. The quote should contain Allowed/Denied/Unresolved, a reason, the current world/generation identity and the relevant policy revision. Ordinary encounters default to Allowed. The DSR adapter should configure only its actual original eye instances; friendly healing and original orb/dive feedback must retain their current paths. The status source belongs to the actual attacking party member, not the selected enemy or an unrelated model snapshot.

Preparation must evaluate this quote before calculating or retaining a releasable hostile target. The final pre-emission validation must recheck it with current bound identities and status revisions. An input already accepted by the source engine retains its ordinary cooldown/resource effects; denied recipients are reported without an invented refund or source-engine fault. Emission and HP settlement must consume the same accepted quote in one Framework operation, with a final defense against a different/unbound target. A changed policy before emission cancels the target; it must never first emit nonzero damage then discover that the same request was forbidden.

## Call sites that must share the contract

- `CombatResolutionService.BuildPlan` and `PreEmissionRejection`, followed by the transport settlement.
- `CombatJobModelBridge` selected-target construction before source direct/auto/ground emission and before periodic target application. CancelledTargets/typed cancelled receipts already provide the appropriate continuation behavior for other valid recipients.
- `CombatJobComboHealing` before its combined damage/self-heal release, so a denied hostile side cannot emit an unreviewed composite result.
- `CombatResolutionPeriodic` preparation/application and each reserved tick, with a typed non-emission/non-fault path. Source periodic execution needs the same policy category.
- Any future raw/native direct-damage path must use the quote instead of bypassing the shared transport; a final ApplyDamage check is defense in depth only.

Normal and protected practice must use the same outgoing eye permission. Protection suppresses incoming harm/control; it does not create a missing attack-enabling buff. Tests should verify no nonzero damage response, no HP delta, no false successful confirmation and no source fault for a denied target, while unrelated valid targets still settle. Removal after preparation but before emission must cancel, and restart/jump must invalidate the original world/generation quote.

## Native player acknowledgement is a separate requirement

The existing CancelledTargets path is insufficient for a whole denied local-player input: ApplyPotency returns false when no selected targets remain, before NativeSequence is consumed or any source-sequenced response is emitted. CompleteInput can nevertheless return true after discarding that event. Reusing this path alone could leave the native LastHandledActionSequence behind LastUsedActionSequence. The new policy must explicitly settle the accepted native input while preserving source cooldown/resource effects, without publishing a successful damage confirmation or claiming an unverified retail immunity encoding. Marker-only unresolved responses, reviewed type7denials and native interruption remain distinct semantics; the implementation above now selects the first two explicitly. Partial AoE denial also needs exactly one acknowledgement for the original sequence, independent of how many valid recipients remain.

## Remaining evidence limits

The local status descriptions establish the eye-specific permission but do not establish the exact server immunity response encoding, the random target distribution or whether a DoT's permission is checked at application, snapshotted for its lifetime, or re-evaluated at each tick. These must not be guessed by installing a broad silent post-write rejection. A first shared implementation can reject unresolved periodic admission explicitly until that semantic is source-backed, while keeping existing behavior and its documented gap separate from the tested direct-permission path.

