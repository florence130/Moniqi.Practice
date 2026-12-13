# Lux Solaris payload and adjacent capability audit

## Selected completed source boundary

Installed CN build2026.10.06 Action36997 (日光普照 / Lux Solaris) is level100, self-centered15m,500 cure potency and requires Refulgent Lux. The [current official SMN guide](https://na.finalfantasyxiv.com/jobguide/summoner/) agrees with500 and15m. The actual installed rows are retained unchanged in `cn-all-jobs-linked-actions-v2.json` and `cn-job-bridge-data-v5.json`; 400 is not used for this skill.

Pinned source commit `a880ff8721bc1f159bbadb1b8276b428f72a6fd7`, SMN.ts1408, already has Lux Solaris's60s cooldown,0.62s application, original resource requirement and original onConfirm consumption. It lacks a healing payload. This batch adds only the versioned500 party-area row to `healing-payloads-v2.json`, preserving the original six rows. The originalv1 JSON remains unchanged and the native parser still accepts its schema/profile.

The existing healing-payload adapter creates the original Potency at source confirmation and resolves it at the existing application callback. The same source required resource and callback consume Refulgent Lux. The existing Holos party-area facade preserves actual token order, per-recipient modifiers, application-time native geometry checks, successful-target receipts and the single original response. There is no new skill timer, MP/CD arithmetic, RNG, helper ID or NPC selection.

The new rule is `ExplicitOnly=true`. `CombatHealingPayloadRule.ExplicitOnly` and trailing optional `CombatJobModelAction.ExplicitHealingPayload` expose this boundary. Root integration excludes this metadata family from the previous automatic self-recovery selector; manual input and explicit support probes retain actual source metadata. It does not fabricate learned actions or bypass native gates.

## Verification and native limits

Focused tests use the original Summon Solar Bahamut action to earn the real source Refulgent Lux grant; no resource injection is used. They verify source resource admission/expiry,500 potency/three frozen identities,0.619→0.621 application boundary, once-only/changed-recipient protection, cancellation retaining spent resource/CD, standalone unchanged behavior, actual15m metadata, oldv1 loading and current native90 refusal.

Native practice profiles remain90. Lux is unavailable at90, has no loaded healing rule at90, and emits nothing. The parent64 level90 candidate explicitly refuses100 instead of using90 constants. This batch supplies no100 numeric reference; a separately reviewed100 calculator may later be added without altering that90 candidate. Accordingly, this delivery is source100 payload completion plus a reusable existing native delivery contract; it is not positive native100 HP, numerical calibration, client-pixel or learned/pet admission acceptance. A reviewed100 numeric/profile adapter and actual native100 admission must be supplied separately before native100 effects can be accepted.

## Adjacent audit: Physick

SMN data defines Physick16230, while current SMN job code contains only a PHYSICK comment. There is no SMN skill factory registration or hidden healing overlay found. SCH Physick190 remains a different job-scoped action. Actual CN16230 is400 potency,1.5s cast,2.5s recast,400MP, friendly30m. The official skill guide also lists400.

A future implementation needs the correct MND/healing attribute contract and actual level-correct stats, rather than reusing SMN's primary INT profile. The tooltip supplies potency and action timing, not the complete stat formula. Existing exports may contain primary attribute values, but their presence alone is not a calibrated action-specific healing formula. This batch does not pretend Physick is complete or replace it with another job's skill.

## Adjacent audit: Improvisation and Finish

DNC.ts947 already grants the15s channel/regen resources and schedules the original3-second Rising Rhythm stack/regen refresh recurrence. Its channel cancellation consumes Improvisation and Rising Rhythm. This original engine behavior must be retained; it is incorrect to call the mechanism wholly absent.

Current CN16014 and the [official DNC guide](https://na.finalfantasyxiv.com/jobguide/dancer/) describe an8m dynamic self/party100-potency HoT,15s duration and action/move/turn channel cancellation. There is no matching actual HoT Potency/recipient aura bridge in the current overlay. Dynamic entry/exit and residual status time require a real aura refresh contract; freezing initial targets cannot establish that behavior.

Current CN25789 and the official guide specify an8m self/party shield of target MaxHP5/6/7/8/10% at0/1/2/3/4 Rising Rhythm,30s. The original source finish currently has a120s cooldown and only grants its proc, while CN shows1.5s. A later versioned adapter must preserve the standalone source behavior and snapshot real stacks before the original channel cancellation order, then use the existing exact percent-shield/ownership channel. No speculative tier formula, aura residual rule or NPC channel strategy was added here.

Exact audit file/hash provenance and final test results are in `Builds/SourceLuxSolaris20261027/audit.json` and its frozen handoff.
