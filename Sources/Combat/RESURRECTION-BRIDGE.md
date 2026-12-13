# Owned-NPC resurrection reference bridge

This additive profile connects the six original source job spells to exact owned dead party NPCs. It is not player resurrection offer/acceptance and has not been accepted in a real native client. No automatic raise policy, account unlock, offer UI, pet state, or NPC decision rule is added. BLU remains excluded.

## Rules authority and evidence

The unchanged XIV in the Shell checkout is pinned to `a880ff8721bc1f159bbadb1b8276b428f72a6fd7`. The owned adapter calls its original skill confirmation/application callback, cast, mana, cooldown and original scheduler. Source standalone mode remains unchanged.

| Job | Source key / action | Original cast | Original MP | Application delay |
| --- | --- | --- | --- | --- |
| WHM | RAISE / 125 | 8s | 2400 | 1.16s |
| SCH | RESURRECTION / 173 | 8s | 2400 | .98s |
| SMN | RESURRECTION / 173 | 8s | 2400 | 1.11s |
| AST | ASCEND / 3603 | 8s | 2400 | 1.07s |
| SGE | EGEIRO / 24287 | 8s | 2400 | .58s |
| RDM | VERRAISE / 7523 | 10s | 2400 | .81s |

Original Swiftcast, Thin Air and Dualcast handling is preserved. Installed CN `2026.10.06.0000.0000` Action rows expose `DeadTargetBehaviour=1` and party targeting for all five distinct action IDs; there is no assumed `CanTargetDead` boolean. The versioned native bridge index supplements these exact existing rows, retaining raw v5 and all unrelated metadata. Local evidence: `cn-resurrection-full-fields.json`, `cn-resurrection-statuses.json` and `Rules/cn-2026.10.06/resurrection.json`.

Installed status43 reduces STR/DEX/INT/MND by25%, status44 by50%; neither lowers vitality/maximumHP. The [official4.0 notes](https://na.finalfantasyxiv.com/lodestone/topics/detail/8937c86379b2124393409732025dac57f23839bc) specify those four attributes and100s, replacing historical120s. Status418 is Transcendent;1140 is a different raise-related state and is not used. The [authored WHM guide](https://www.thebalanceffxiv.com/jobs/healers/white-mage/basic-guide/) documents5s, movement allowed, action cancellation and piercing exceptions. The [official WHM guide](https://na.finalfantasyxiv.com/jobguide/whitemage/) establishes weakened-state revival but does not supply this profile's acceptedHP/MP values.

`cn-2026.10.06-owned-npc-resurrection-reference-v1` explicitly selects immediate owned-NPC acceptance at20% of current maximumHP/MP and escalation if a penalty existed at death. These acceptance values and escalation are **uncalibrated reference behavior**, not current-retail primary proof. They are versioned separately from original source skill timing and remain unsuitable for claiming player acceptance parity.

## Execution and confirmation

Press freezes the exact world/run/actor token and death revision. The original source application event waits for native completion rather than being lost if a whole Advance crosses confirmation/application. Cast cancellation retires only the unreleased source input; spent resources/CDs are not refunded. A second raise, second death, invalid range, despawn or new generation cannot be retargeted to self or a recycled entity.

At application, the corpse must still be an owned nonlocal nonhostile party NPC, logically dead and natively in Dead mode with0HP/MP. The existing exact-shield census has a narrowly scoped corpse option; all ordinary live callers retain their original guard. Native/logical shield/status ownership andHUD are checked without clearing unknown data. Application reads current maximumHP/MP. Commit retains an exact target lease, uses the existing NPC mode/status-list/HPMP path, checks Normal mode and accepted HP/MP, confirms the indexed original action response, and only then publishes `CombatConfirmedResurrection`.

One original action response carries the original local SourceSequence; no second ability/attack is emitted. The result's positive GlobalSequence is this actual response sequence. If another raise already won while the original target remains owned, only a cancellation marker and unchangedHP confirmation acknowledge the late input. A gone target has no substituted pointer/recipient. Any uncertain local response, including Emit throw/zero, a changed corpse after Emit, lease-acquisition failure or caster death between native completion and source application, retains its exact accepted-input ownership and prevents false restore/replay. Post-mutation failures retain the recipient's failed mutation lease. Uncertain state is not automatically compensated.

The source receiver observes the confirmed receipt synchronously, even if it was dead at the start of the frame. Original MANA is changed to the confirmed value once. A receiver with no previous model does not get one automatically; its later first constructor reads current actual native MP only when backed by the exact prior confirmed resurrection and current life revision, preventing a10000MP default from replacing2000MP. Source/world clock anchors are kept distinct.

Normal penalty/immunity expiry, later death and leave retire owned statuses through the original SimStatus clock, with provider/readback validation. The old protected `SimCharacter.Revive()` wipe/exit path is still a separate fullHP/fullMP cleanup. It is not replayed as spell acceptance. Disk-only decoding of the pinned native EXE shows old actor-control0x3C/0x51/0x5F9 handlers reset/play timelines; this is not evidence for an accepted server raise or a player offer protocol. This bridge does not fabricate an offer or claim a calibrated retail raise animation.

## Attributes, immunity and remaining contracts

The original numeric calculators receive adjusted main attributes, rather than a flat damage multiplier. Direct damage/healing, combo healing, AA's separate physical main stat, layered-barrier renewals, and periodic snapshots use the original source snapshot time and a world-time attribute window. Expiry cannot retroactively strengthen an already snapshotted HoT/DoT. Derived recovery already based on confirmed damage is not penalized a second time. Pet/helper inheritance under weakness is explicitly unsupported and stops numerical pet emission instead of guessing.

Confirmed Transcendent uses the shared protection quote before exact shield consumption. Only explicitly Eligible incoming attacks are prevented; Unknown refuses and Bypass retains normal damage/KO. Prevented damage creates no HP-loss, shield-break or incoming-damage reaction receipt. No DSR attack is newly declared Eligible. Moving or receiving healing does not remove it. An original accepted source Press removes it at action begin, including a long cast before CompleteInput; NPC Begin-as-start is an explicit reference convention, not a live retail timing measurement. Rejected/unsubmitted inputs do not remove it. The separate Sprint handler now notifies the exact owned resurrection binding at accepted Apply before granting status50. Only its confirmed418 is retired; weakness and unowned418 remain intact. Dead/inactive/native-zero-health Sprint attempts perform no writes, action-locked NPC requests never enter Apply, and changed native status ownership retains the failed lease before Sprint can mutate. The callback is removed with the original resurrection lifecycle. This follows the same action-begin reference convention; actual native Sprint/cancellation timing remains unmeasured.

The imported engine has no complete job-specific death-reset authority. On death, differing personal resources/timers are recorded against that source session's initial state; generic MANA, cast/movement locks, combat flag and party size are not job-reset rules. Affected actors expose `SourceDeathStateReason`, stop new inputs/ready actions and personal native-state/grant reprojection, and cannot bypass this by recreating a model in the same actor/run. Unknown gauges are not erased, nor are already-published periodic snapshots reset. This is an explicit unsupported continuation boundary, not a complete21-job death/reset implementation. Player offers, server acceptance, actual raise motion/pixels, pet-stat inheritance and complete death-reset rules remain open.

## Verification

The exact final staged bundle and before/after file manifest, original428-source JSON, targeted shared TRX, preserved failed runs and native disk evidence are delivered under `Builds/SourceResurrection20261027`. Tests execute all six original source spell paths, original cast/mana/Swiftcast/Dualcast behavior, exact corpse/target revisions, currentMax changes, cancellation/late completion, status/mode/native confirmation, partial ownership, first-model MP, penalty snapshot expiry, original wipe cleanup, pre-shield immunity and unknown/bypass behavior. These are source and fake-native proofs, not live acceptance.
