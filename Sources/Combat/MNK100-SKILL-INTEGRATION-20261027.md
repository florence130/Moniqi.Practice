# MNK100 independent profile and skill integration

Scope: installed CN `2026.10.06.0000.0000`, source `a880ff8721bc1f159bbadb1b8276b428f72a6fd7`, explicit profile `cn-2026.10.06-owned-mnk100-v1`. This is an offline source-to-owned-transport adapter. It does not activate a level100 local player in the live client. Existing practice90 and original unowned/source100 identities remain separate.

## Actual-stat arithmetic boundary

`CombatMnk100Profile.TryBuild` uses an actual unsynced MNK100 `CombatStatsSnapshot`, identity, Strength/AttackPower, secondary stats and the equipped physical weapon including HQ bonus, condition and delay. It refuses missing/broken weapon, mismatched job/level/primary stat, unknown active effects and invalid values. No i605 benchmark or level90 numeric fallback is admitted. `CombatMnk100Reader` observes these inputs before entry and checks installed ClassJob20/ParamGrow100 constants. `ClientCombatRuntime.Snapshot.Mnk100Capture` reports the independent context, but `ProfileReady`, native90 selection and player ownership do not gain100 activation from this observation.

The constants main440/sub420/div2780, Strength job modifier110 and AP237 have retained provenance in `MNK100-NUMERIC-RESEARCH-20261027.md` and `mnk100-numeric-evidence-20261027.json`. A separately calculated synthetic fixture uses Strength4200, DET2200 and actual fixture WD150: AP21.25, DET1.088, WD1.98, original truncation stages, resulting in4577 physical damage at100 potency. These are synthetic arithmetic inputs, not a captured player or retail calibration. `NativeValidated` remains false.

The bridge requires explicit100 context, exact source entity, matching independently rebuilt profile and actual weapon auto-attack context. Its source configuration uses the captured speed/DET/Crit/DH totals. Setting the level to100 or passing legacy `ownedMnkEarth` alone does not enable the adapter.

## Connected100 skill contracts

| Actions | Offline contract |
|---|---|
| 猿舞连击36945 / 龙颚正拳36946 / 豹袭崩拳36947 | Actual level92 replacement IDs, source form/Fury/positional logic and original timing, with confirmed damage and native form projection through the fake transport. |
| 真空波36948 | Actual three beast-chakra Blitz selection/consumption and Lunar Nadi grant, rather than direct resource injection in the test. |
| 绝空拳36949 | Actual Wind readiness3842, original gain/consume callbacks, damage and CN15s expiry. |
| 乾坤斗气弹36950 | Actual Fire readiness3843, original gain/consume callbacks, damage/Formless and CN20s expiry. Pending input does not prematurely project readiness. |
| 牵制7549 at98+ | Existing exact original/native/provider1195 contract extended to15s for100; old70/80/90 duration10s retained. |
| 金刚极意7394 / 金刚周天36944 | Separate100 Earth profile reuses confirmed20%/10s mitigation, actual positive injury reaction,100/15s HoT, and Reply300/500. The100 injury fixture uses synthetic incoming damage, not100 defense calibration. |
| 浴血7542 | Separate100 confirmed physical-hit context preserves exactly one quarter of actual confirmed parent damage. Readiness3841/3842/3843 is availability-only; receiving modifiers such as Mantra remain refused. Old/general status allowlists are unchanged. |
| 义结金兰7396 | Explicit100 adapter reuses reviewed independent-recipient windows and exact self-loss capacity5/clamp contract. Original unowned100 remains separate. |

The Fire readiness ID3843 is additionally anchored by the retained pinned BossMod MNK enum. The installed description and original imported source IDs must not be conflated with ambiguous status4301.

## Initialization repair and retained iterations

Earth resource groups are constructed before post-constructor `nativeMnkEarth` initialization. Group eligibility now derives from explicit session/job/level at registration time. A real confirmed-injury fixture exposed this production ordering defect. Both100 injury HoT and the prior90 injury behavior pass the focused repair regression.

Retained staging artifacts in `Builds/Mnk100Integration20261027/results`: initial executed focus24/25 (fixture parent/child selection), expanded repair33/34 (Earth initialization defect), Earth repair8/8. Four initial NUnit argument-type compilation errors are recorded in `iterations.txt`. Failed artifacts remain retained; their results do not substitute for the final combined regression. Exact311/311 combined and12/12 supplementary counts,21 combined classes plus the separately tested reference class, source/binary identities and engine inputs belong to the batch handoff and `verification.json`.

The closeout class audit caught an incorrect namespace in the requested reference-test filter. The missing `AnoMech.Tests.Core.Combat.Level100HealingReferenceTests` was then run separately without rebuilding, passing12/12 against the unchanged final assemblies. The311-case TRX covers21 classes; the supplementary TRX covers the22nd. Both lists/results are retained.

## Remaining MNK boundary

Update2026-10-28: the actual-equipment native selection, original snapshot/restoration, owned100 player setup and gauge/recast projection are now implemented and passed the separate228/228 checkpoint in `Builds/Mnk100Runtime20261028/handoff.md`. The following paragraph describes the preceding adapter-only checkpoint, not the current implementation. Native100 execution/restoration has not yet been observed in game, and all skill utility/incoming/presentation gaps remain distinct.

Live100 activation still needs an owned capture/restore path for the original gauge, all recasts, HP/MP, attributes and exact equipped weapon identity; actual learned-action admission and safe exit restoration must be connected before player input is enabled. Current `PracticeJobOverride`, source gauge/recast mirrors and player-model initialization retain90 ownership. The capture implementation must not be described as playable100 integration.

Other open contracts: Arm's Length Slow retaliation and target immunity; Leg Sweep stun/immunity; Thunderclap displacement/bind/obstacles/reconciliation; Sprint and Six-sided Star movement speed; job-resource death reset; shield-only Earth trigger; full incoming base/defense/passive context; per-action live numerical, visible and audible acceptance. Thunderclap explicitly refuses before mutation in the100 adapter until movement is implemented.

No jury, deployment, client input or new live observation was performed in this batch. Shipped57 remains the client baseline. No whole job, all21 coverage or DSR completion claim is added. After MNK, the user-requested order remains DRG, NIN, SAM, RPR, VPR; NPC rotations remain behind skill and DSR timing gates.

