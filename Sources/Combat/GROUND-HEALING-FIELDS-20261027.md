# Source-owned ground healing fields

This additive CN2026.10.06 profile connects WHM Asylum3569 and SCH SacredSoil188 to the existing accepted-ground-position, source periodic potency and native healing transports. The pinned upstream checkout and original Bell v1 profile are unchanged. No NPC placement policy is added.

## Implemented contract

Both actions require the actual accepted native WORLD placement, reviewed CastType7 metadata and the original source action readiness. The original application callback emits one placement release with its original input sequence; later original-source HoT events use secondary HP/floating delivery with GlobalSequence0 and do not replay the ability. Frozen actual party tokens are geometrically evaluated against the accepted point as models advance; an unrelated distant party member cannot invalidate the ground cast.

Asylum uses the original100-potency/24s source HoT. At level78+, actual in-field receivers receive reviewed status1912. Only the exact owned field status/provider and matching native readback authorize the original source Modifiers.Asylum10% received-healing modifier, separately for each real healing recipient. The caster's own abstract ASYLUM resource is not a global authorization. Receiver windows freeze at the original healing potency snapshot; later loss does not rewrite an existing snapshot.

SacredSoil retains the original Aetherflow admission/spend, zone timer, level78 HoT100 and original per-recipient resource refresh/linger callback. Each recipient has an isolated facade over the original SACRED_SOIL_MIT resource and its existing timer; C# does not reconstruct the refresh duration. Actual299 is independently projected to recipients. Root's legacy DamageCheck10% mapping is separate from strict IncomingDamageCalculator stage authorization; this batch does not authorize299 in the latter.

Field status transitions explicitly flush the existing SimCharacter status sender, then verify native SID/provider count and unchanged HP/MP/shield HUD. This closes same-frame owner-death/removal followed by another caster's healing. It does not change the global world tick order. Foreign overlapping field statuses remain preserved and unsupported; readback uncertainty faults without automatic replay. Cancellation retains spent original resources/CD and prevents later field projection. Owner death retires the instance, its source recipient timers and owned statuses; revival cannot resurrect its old heals. Retired entries are removed from exported source state, with a bounded diagnostic counter.

## Evidence

Local installed-client exports: cn-ground-actions-20261027.json, cn-ground-statuses-20261027.json, cn-ground-whm-traits-20261027.json and cn-ground-sch-traits-20261027.json. Exact identity decisions are recorded in ground-field-primary-identities-20261027.json. The actual CN actions are ground CastType7, range30 and effect radius15. Trait310/313 level78 and recipient1912/299 are reviewed separately from ambiguous owner-zone names.

Primary enum cross-checks use awgil/ffxiv_bossmod commit11867936fd87cfe38728deeb4f987a3a249584c4:

- https://github.com/awgil/ffxiv_bossmod/blob/11867936fd87cfe38728deeb4f987a3a249584c4/BossMod/ActionQueue/Healers/WHM.cs
- https://github.com/awgil/ffxiv_bossmod/blob/11867936fd87cfe38728deeb4f987a3a249584c4/BossMod/ActionQueue/Healers/SCH.cs

## Verification and limits

The dedicated18-case source/fake-native suite covers real placement and moving recipients, correct recipient modifier, original Soil spend/refresh/expiry, player-style full party target input, source-only pretrait70 behavior, invalid point rejection, cancellation/replay, owner death/revival, same-frame cross-model status removal, and HP/MP/exact-shield preservation. Native healing normalization remains level90 guarded; lower-level source tests do not bypass that guard.

Client input, rendered ground assets, retail numerical calibration, sub-frame movement/refresh ordering and exact299 incoming mitigation are not accepted by these tests. Native UseActionLocation admission remains Root's explicit normal-client fixture. Asylum's initial periodic potency still follows its original source snapshot timing; this is a reference implementation, not a retail edge claim. Unknown owner-zone SIDs are not guessed. EarthlyStar remains separate: original pet-normalized values differ from current CN tooltips, and mixed damage/healing plus manual/automatic detonation needs its own reviewed contract.

Final evidence and exact frozen input hashes are in Builds/GroundHealingFields20261027/handoff.md and apply-manifest.json.
