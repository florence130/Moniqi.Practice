# Source conditional and delayed healing

The native bridge now attaches delayed healing to a confirmed selected actor rather than resolving every healing potency as an immediate heal. Original standalone source behavior remains available when `ownedConditional` is false. The upstream checkout remains pinned and unchanged.

## Versioned effects

`Rules/cn-2026.10.06/conditional-healing.json` owns the installed-CN additions:

| Effect | Original source behavior reused | Native addition |
| --- | --- | --- |
| SCH Excogitation7434 | Original800 potency object, frozen source healing/Recitation modifiers, resource cost, cooldown and45-second resource lifetime | Hold that exact potency until confirmed recipient HP crosses the versioned threshold, or original lifetime expires. Native status1220 belongs to the selected target. |
| AST Exaltation25873 | Original cost, cooldown, application delay and8-second resource lifetime | Versioned500 healing potency through original Potency/modifier calculations, at original lifetime expiry. Native2717 belongs to the selected target; the existing mitigation table receives its declared10% reduction. |
| GNB Heart of Corundum25758 | Original25-second cooldown,0.62-second application and20-second Catharsis resource | Versioned900 healing potency, strictly below50% confirmed HP or original expiry; native2685 and mitigation companions2683/2684 belong to the selected self/party recipient. |
| DRK Shadowed Vigil36927 | Original120-second shared Shadow Wall cooldown,0.62-second application and20-second Vigilant resource | Versioned1200 healing potency with the same threshold/expiry contract;3902 and companion3835 are self-only, gated at92. The90 profile continues to use Shadow Wall. |

Installed action descriptions are retained in `cn-all-jobs-linked-actions-v2.json`; exact rows and hashes are in `Builds/ConditionalHealing20261026/evidence/provenance.json`. Status1220 is also explicitly identified by [XIVAnalysis's pinned SCH status source](https://github.com/xivanalysis/xivanalysis/blob/f532855e635bdfb4211cec8128d582dadfdc6a75/src/data/STATUSES/root/SCH.ts). Status2182 has the same CN name and is not chosen by name alone. Alternate action18949 has an obsolete4000-potency/15-second description despite its native PvP flag being false; it is not treated as a derived PvE heal. Other same-name Exaltation rows likewise do not prove a helper identity.

The installed CN description says HP below50%; this profile uses a strict comparator. The current [official Scholar guide](https://na.finalfantasyxiv.com/jobguide/scholar/) instead says50% or below. That exact live-CN boundary remains uncalibrated and is recorded rather than silently conflated. [Official Astrologian guide](https://na.finalfantasyxiv.com/jobguide/astrologian/) independently describes Exaltation's8-second duration and500 heal. Added Exaltation healing uses source modifier sampling at application; retail snapshot timing has not been independently calibrated.

## Ownership and timing

The adapter holds the original source healing object at application and registers an original Resources.Event for its original resource lifetime. It does not calculate cooldowns, healing formulas or timers in C#. Prediction cannot authorize healing: the native input marker and its unchanged-HP EffectResult must confirm, the actual native status must register, then the source attachment is confirmed with exact recipient HP. A low target can trigger immediately at that confirmation; a pending/failed input cannot.

`CombatConfirmedIncomingDamage` freezes MaxHealth alongside final confirmed HP, execution/response sequence, exact target token and world clock. The common queue routes a receipt both to its own model and to other models with confirmed attachments on that target. World/source clock translation queues future events without advancing an extra clock or clamping late receipts. Later healing or maximum-HP changes do not erase a previously confirmed crossing. An authoritative lethal receipt retires the attachment even if the target revives before the next tick.

Triggered healing retains the selected actor and original modifiers. It does not reapply cast-time range after an effect has attached, or consume the player's native request sequence again. Native HP and floating text use the existing periodic health presentation path; there is no second casting animation or guessed helper action. Recipient death, explicit status removal, world invalidation and disposal retire ownership. A dead provider's already attached effect can expire on its living recipient. Failed or uncertain native registration stops the model without replay or resource rollback.

This adds conditional healing ownership, not full healer-kit acceptance. Native delayed-heal animation IDs, live threshold/snapshot timing, numeric calibration, and interactions with unobserved same-status overwrite rules remain separate work. The pre-existing incoming reference remains explicitly uncalibrated.

## Checks

- `Tools/JobEngineBuild/verify-conditional-healing.cjs`:33 source checks, including original modifier equality, threshold/expiry, delayed scheduling, pending/retired suppression and retained standalone mode.
- `CombatConditionalHealingTests`: native selected-target status/HP, original expiry, caster death/range, target removal/death, frozen maximum HP, same-frame revival, failure containment and request-sequence ownership.
- `ClientCombatIncomingFeedbackTests`: actual transport event routing to another member's healer attachment, alongside existing queue/world-replacement/dead-clock checks.
- First native combined check27/27 and first routing check13/13 are retained separately. Final combined evidence belongs to the later frozen package; neither of those earlier runs includes subsequent tests or edits.

## Tank extension checkpoint

`cn-tank-conditional-healing-20261026.json` preserves newly extracted installed-CN action/status descriptions and export hashes. Both tank source modules originally grant only timed resources; the added healing uses the same source Potency, job healing modifiers and Resources.Event adapter already used for Exaltation. GNB's nested zero-delay application events are captured after they establish those resources. Neither cooldown nor HP healing arithmetic is reimplemented per skill in C#.

The original GNB resource declares Heart of Corundum8 seconds and Clarity15 seconds. Installed CN specifies8 and4 seconds. Only the owned current-CN companion profile shortens Clarity through the original Resource.overrideTimer API. Actual source availability and actual selected recipient's native mitigation status both end after4 seconds; this is not a HUD-only correction. Unowned standalone source retains15 seconds. Catharsis healing does not prematurely remove either mitigation companion. Existing same-status conflicts still stop before attachment and are preserved. Brutal Shell transfer is a separate shield contract and is not added by this conditional-healing extension.

Companions are native-confirmed on the same selected actor as the healing attachment, never generically mirrored onto the caster. Target death retires companions and the conditional heal; observing death before application also suppresses a later attachment after revival. Canceling before native completion retires the conditional source input, including an application that already ran in source time. Delayed successful completion emits the original native action only once and retains the original lifetime. A failed native confirmation cannot authorize statuses or healing.

The common source runner supports level70/80/90/100 configurations. Separate source checks execute DRK at100 and verify its1200 threshold/expiry behavior; native fixtures verify that90 cannot admit Shadowed Vigil and that the rule requires92. Actual native numeric profiles remain restricted to90, so this is not acceptance of native92/100 healing values. Tank healing continues to use the explicitly uncalibrated main-stat/tenacity reference. Live tank delayed-heal presentation and retail snapshot behavior have not been verified.

Evidence is retained in `Builds/CorundumVigil20261026/results`:27 source-specific checks, original428 mechanism regression at `Builds/JobMechanisms/engine-tests.json`, and `conditional-layered-final.trx` (40/40, including22 conditional cases,14 Haima cases and4 runtime incoming cases). The existing33 source conditional checks also passed on the final bundle. Final source bundle SHA256 is `0843D065BE80238F7AE948C5420A07846FE94864767197DCDF3811A9BFE2F845`.
