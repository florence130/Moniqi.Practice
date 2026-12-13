# MNK Mantra offline slice (2026-10-27)

This is a bounded Mantra implementation, not full MNK acceptance. No client deployment or live execution is included.

## Authority

- Installed CN version `2026.10.06.0000.0000`: `cn-all-jobs-linked-actions-v2.json`, Action65, identifies level42,90s recast,10% increase to received HP recovery and15s duration. The wording is not restricted to healing magic, so both healing spells and abilities receive it.
- `cn-action-catalog.json`, Action65, supplies self-centered CastType2 and30y effect radius. `Rules/cn-2026.10.06/job-native-bridge.json` maps MANTRA to CN Status102.
- Pinned XIV in the Shell commit `a880ff8721bc1f159bbadb1b8276b428f72a6fd7`, `src/Game/Jobs/MNK.ts`, supplies1.5s application delay and15s resource timeout. The delay is source-model authority, not a newly measured CN client timing.
- `Rules/cn-2026.10.06/mantra.json` retains these reviewed values. The generated engine manifest hashes this input; received-healing status identity and factor use this profile.

## Offline behavior

The real source MNK action must complete its owned input and reach its delayed application before a grant appears. The shared party transport freezes in-range recipients at application, projects Status102 with the owned provider, and removes it when its grant expires. The existing shared radius check includes actor hitboxes.

Healing receivers require matching native and logical status identity plus the exact status instance created by a confirmed owned party grant. Replacing a status with another instance of the same ID/provider does not inherit authorization. Unknown native providers or unconfirmed statuses fail before a healing response. Mantra grants require MNK, reviewed action/resource, level42–100, party scope, one stack, and a remaining window no greater than15s.

The received-healing modifier enters the existing per-recipient confirmation snapshot and therefore applies to both spells and abilities. It is distinct from Fey Illumination's healing-magic-only path.

## Validation and limits

Direct integration fixture: `Native/Runtime/tests/AnoMech.Tests/Core/Combat/CombatMantraTests.cs`. It exercises the embedded engine, owned transport, native fake readback, and actual healing resolution rather than an isolated multiplier function. Cases cover1.5s delay,15s grant lifetime,30y boundary, outside recipient exclusion and frozen membership, Cure and Tetragrammaton +10%, unconfirmed/replaced status rejection, and unknown native provider rejection.

Neighbor regression fixtures are `CombatSourceHealingMagicSnapshotTests` and `CombatSourcePartyResourceTests`. Final command result is recorded with the completion report; no passing result is assumed here.

## Riddle of Earth and Earth's Reply continuation

`mnk-earth.json` now separates the native level70/80/90 correction from source100 and unowned source sessions. CN Action7394 declares20% reduction10s, injury-triggered Resolve HoT100/15s and Rumination30s. Action36944 declares Reply300 or500 with Resolve. Installed `cn-job-bridge-data-v1.json` identifies1180 by its HP-over-time description;1311 instead describes damage increase/reduction. Pinned BossMod commit `11867936fd87cfe38728deeb4f987a3a249584c4`, `BossMod/ActionQueue/Melee/MNK.cs`, explicitly identifies Riddle1179 and Rumination3841. The parent retained this file in `Builds/MnkEarthResearch20261027/BossMod-MNK-pinned.cs`.

The owned native90-family catalog removes the incorrect immediate Riddle100 heal. Original source action/application delay0 and cooldown120 remain. A native-confirmed Riddle status and positive confirmed post-mitigation HP injury admit Resolve on the source event scheduler; duplicate receipts do not retrigger. Distinct confirmed injuries refresh Resolve using fresh source tick nodes. Shield-only or protected receipts do not establish an injury trigger. Resolve uses the original3s recurring HoT scheduler, original skill-speed normalization, and native healing calculator. Reply chooses300/500 at source confirmation;500 requires current exact owned native Resolve. Its reviewed5y self-centered party roster freezes at confirmation, excludes dead/foreign/out-of-range members and gives all recipients the same selected potency before recipient-specific received-healing modifiers. The shared mitigation reader supplies20% at its existing mitigation stage and treats exact confirmed Mantra as received-healing-only neutral. Other unknown buffs remain unsupported.

Raw native metadata retains unresolved Riddle/Resolve mappings. Only the enabled owned model uses a cloned reviewed mapping; source100 and unowned source sessions preserve original Earth semantics. The separate shared meditation graph correction below applies to all source profiles. A native90 model without the required Earth transport rejects these two actions before cooldown, ledger, HP or response mutation.

The20% stage is tested with an explicitly supplied synthetic incoming context. The existing controlled encounter probe remains WAR-only. Complete nativeMNK encounter base damage, defense/passive context and native rounding/order calibration are not established by this work. Physical-job HoT normalization remains a source reference, not retail calibration. Later client timing/presentation/readback acceptance and remaining job matrix entries still prevent full MNK completion.

## Retained test history

Initial Mantra regression batch:18/20 passed;2 existing party-resource cases failed during embedded-engine startup with Jint timeout, before assertions. Repeated batch passed22/22: `Builds/MantraContinued20261027/results/mantra-regression.trx`. The temporary Earth-admission-only stage passed8/8 in `mantra-earth-admission.trx`.

Earth implementation iterations retain separate TRX files rather than replacing failures: first7/10 (Riddle confirmation path), second9/11 (native fixture flush and HoT target setup), third10/11 (getter-only target-count assignment), then11/11 in `mnk-earth-implementation-final.trx`. Area/refresh extension first passed12/13; its failing frozen-recipient movement case exposed a generic application-time range recheck and is retained in `mnk-earth-area-refresh.trx`. The final area/profile result is `mnk-earth-area-profile-final.trx`; the parent owns the final combined regression.

The independent level70 profile check also exposed a pinned source self-recursion: ENLIGHTENED_MEDITATION's downgrade pointed to itself. A guarded source overlay points to INSPIRITED_MEDITATION, the existing inverse upgrade base at the same HOWLING_FIST_MASTERY74 boundary. No recursion limit is raised and no job catalog is omitted.

Final focused validation passed19/19:13 direct Mantra/Earth integration cases plus6 independent profile isolation cases, retained in `Builds/MantraContinued20261027/results/mnk-earth-area-profile-final.trx`. Frozen generated build:139 inputs,1301376 bytes. This includes enhanced500 self/near-recipient equality, frozen5y exclusion despite later movement, foreign-recipient denial before source mutation, distinct-injury HoT refresh, and level70/80/90/source100 isolation.
