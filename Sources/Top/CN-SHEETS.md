# TOP reference rows from the installed CN client

2026-12-19 JST · Read-only Lumina review of CN `2026.11.25.0000.0000`, language `ChineseSimplified`. The review used the installed game sheets and the archived gear files. The observations below establish row identities, resource values and gaps. Encounter timing, placement, hit recipients and damage need separate observations.

## Duty and equipment sync

`ContentFinderCondition` row **908**, 欧米茄绝境验证战, points to territory **1122**. `ClassJobLevelRequired` and `ClassJobLevelSync` are both **90**. `ItemLevelRequired` is 0, `ItemLevelSync` is **635** and `FixedItemLevelSync` is false. [TopZone](../../Native/Runtime/AnoMech/Scenarios/Top/TopZone.cs) already uses territory 1122. Its origin `(100, 0, 100)` and 13.63-unit ring are existing scenario choices.

| `ItemLevel` row | STR, DEX, INT, MND each | VIT | Defense and magic defense each | Physical and magical damage each | Secondary attributes each |
| --- | ---: | ---: | ---: | ---: | ---: |
| 605 | 2172 | 2286 | 4486 | 120 | 1920 |
| 635 | 2555 | 2778 | 4802 | 126 | 2047 |
| 735 | 4485 | 4764 | 6564 | 146 | 2807 |

Secondary columns checked were Critical Hit, Direct Hit Rate, Determination, Tenacity, Piety, Skill Speed and Spell Speed. These are sheet inputs. Each slot has its own coefficients and caps. The [equipment reader](../../Native/Runtime/AnoMech/Core/Native/Implementations/CombatEquipmentReader.cs) and [sync calculator](../../Native/Runtime/AnoMech/Core/Combat/EquipmentSyncCalculator.cs) own that translation. Gear above the cap loses materia contributions under the existing calculation. A character's HP, damage and defense cannot be read directly from this table.

2026-12-21 JST · The [level selector](../../Native/Runtime/AnoMech/Core/Combat/CombatJobSync.cs) continues to return `Level90Item605V1` for a level-only request at 90. The [local TOP duty](INTEGRATION.md#bind-the-correct-level-and-equipment) selects `Level90Item635V1` explicitly. [CombatGear635](../../Native/Runtime/AnoMech/Core/Combat/CombatGear635.cs) supplies CN slot values for all 21 jobs and applies the configured party bonus through the shared calculator. This baseline uses normal quality equipment without melds or food. The historical loadouts below are separate reference material.

The [CN exporter](../../Tools/AllJobsProfileExport/Equipment635Export.cs) records physical damage, magical damage, delay and the main hand's `Item.Unknown3` field in each weapon tuple of the [i635 input](../Combat/equipment-90-i635-v1.json). On these 21 main hands the field is 25 for Bard, Machinist and Dancer and 3 for the other 18 jobs. The i635 contract uses this reach for auto-attacks and [actions with `Action.Range = -1`](../../Native/Runtime/AnoMech/Core/Combat/Player/PlayerTargeting.cs). Explicit action ranges remain unchanged. A simulated Dragoon check admits True Thrust and auto-attacks at 2.9 yalms beyond the combined hitboxes and rejects them at 3.1. This checks the model against the exported rows. The live client boundary still needs measurement.

### Archived loadout review

Inspected the [gear archive](../Combat/Research/numerical-20261031/repositories/bis-registry) at `<job>/ultimate/top.json`. All 16 files specify level 90 and sync 635. Excluding separators gave 65 sets and 716 slot references, including the PLD offhand. Of 169 distinct gear identifiers, 150 resolved to named CN `Item` rows. All 19 unresolved identifiers matched archived `customItems[].fakeId` values. Never truncate these synthetic identifiers to a sheet row. All seven food IDs and six positive materia item IDs resolved. Twenty `-1` entries represent empty meld slots.

| Job | Sets | Every referenced ID resolved | Resolved with no `relicStats` override | Original one-based set positions for the last column |
| --- | ---: | ---: | ---: | --- |
| DNC | 2 | 0 | 0 | — |
| DRK | 3 | 0 | 0 | — |
| GNB | 6 | 6 | 2 | 8, 9 |
| MCH | 2 | 2 | 0 | — |
| MNK | 1 | 1 | 0 | — |
| NIN | 6 | 6 | 4 | 3, 4, 7, 8 |
| PCT | 6 | 3 | 3 | 2, 5, 8 |
| PLD | 1 | 1 | 0 | — |
| RDM | 1 | 1 | 0 | — |
| RPR | 2 | 2 | 0 | — |
| SAM | 9 | 9 | 3 | 12, 13, 14 |
| SCH | 4 | 4 | 0 | — |
| SGE | 8 | 8 | 6 | 5, 7, 8, 10, 11, 12 |
| SMN | 9 | 9 | 0 | — |
| VPR | 2 | 2 | 1 | 1 |
| WAR | 3 | 1 | 0 | — |
| **Total** | **65** | **55** | **19** | **Six jobs** |

The positions include separators so a reader can locate the original JSON records. AST, BLM, BRD, DRG and WHM have no file at that path. All 679 resolved gear references matched their `ClassJobCategory` and `EquipSlotCategory` fields. Of these, 321 exceed i635, with no positive meld entries on those slots. The other 37 references use synthetic gear.

Of the 19 sets in the last column, SGE 10 and 11 both use item 47835 with `ItemSpecialBonus` 9, outside the current reader's accepted range. SAM 14 has a quality-sensitive feet slot. The remaining 16 sets avoid these two issues. The checks do not certify item quality, food, relic handling, actual meld contributions, job stats, party bonus, or a BiS ranking. No default has been selected.

**First controlled comparison.** NIN positions 3 and 4 have identical non-weapon item IDs, melds and food ID 49240. The weapon changes from 39169 (i635, three melds) to 46639 (i765, no melds). Both `Delayms` fields are 2560. Use this pair to check a weapon at the cap and one above it through the same shared calculator. Compare weapon damage, eligible melds, substats and auto-attack delay separately before comparing a hit. Keep Dragonsong's i605 case alongside it.

## Actor and area geometry

2026-12-21 JST · Cross-checked `BNpcBase.Scale` against the model or skeleton radius used by the local client doubles. Alpha Omega 15725 uses model row 3524 with a radius of 16.25 and a scale of 0.8. Its resulting 13-yalm hitbox leaves the 14-yalm Unlimited Wave Cannon route within melee reach. The large and small meteor rows 15726 and 15727 give radii of 3 and 1 respectively. Area checks use each actor's radius independently. The first two wave actions 31661 and 31662 have an 8-yalm effect radius. Action 31663 has a 6-yalm radius and 30 tenths of a second in the cast field. The simulator checks the cast end before the effect packet. These sheet values do not establish the client's movement latency.

## Blind Faith presentation

2026-12-24 JST · The installed CN `Action` row 31623 ends with timeline 4573. `ActionTimeline` resolves the skeleton placeholder separately for each actor. The [linked transition](../../Native/Runtime/AnoMech/Scenarios/Top/P6/TopP6Transition.cs) uses the following local resources. Frame counts come from the timeline headers.

| Actor | Skeleton | Timeline | Frames | Role |
| --- | --- | ---: | ---: | --- |
| P5 body in the female form | `m0514` | 4573 | 150 | Blind Faith release, fading out over frames 90–100 |
| 15990, small female form | `m0514` | 4574 | 1,598 | Eight consecutive `C168` camera segments from frame 30 to 1,598 |
| 15989, Alpha | `m0424` | 4573 | 1,560 | Visibility transitions and effects aligned with the female form |
| 15725, Alpha Omega | `m0771` | 4561 | 1,560 | A 25-frame fade-in begins at frame 1,035 |

`Status` 2408 locks movement and actions. `Knockback` 79 has direction 3, distance 50 and speed 50. The three `InstanceContentTextData` rows are `0x8BEF`, `0x8BF1` and `0x8BF3`. The [encounter observations](INTEGRATION.md#blind-faith-to-alpha-omega) supply the director cue times and distinguish the target flag from the first HP sample. The sheets alone cannot establish the weather change or the point where collision stops the push.

## Status identity

The initial review resolved all 26 `StatusId` constants then present in [TopConstants](../../Native/Runtime/AnoMech/Scenarios/Top/TopConstants.cs). The review also read the adjacent rows below to disambiguate repeated names.

| CN label or use | `Status` row | Implication |
| --- | --- | --- |
| 第一目标, 第二目标, 第三目标, 第四目标 | 3004, 3005, 3006, **3451** | Use an explicit four-entry mapping. 3007 is 石化. |
| 循环程序, 跟踪导弹P | 3456, 3424 | Keep the mechanic and its ordinal separate. |
| 大功率波动炮P | 3507–3510 | The four names and descriptions match. Determine the assignment from an observed application and expiry. |
| 狙击式波动炮, 狙击式大功率波动炮 | 3425, 3426 | Keep the underlying transition statuses separate from party signs. |
| 故障：中, 故障：远 | 3427, 3428 | Mid penalizes too close and too far. Remote penalizes too close. The sheet supplies no distance thresholds. |
| 修复错误, 潜在错误, 代码异味 | 3430–3433, 3434–3435, 3436–3439 | Resolve the individual status and recipient at each handoff. |
| 代码异味：近, 代码异味：远 | 3440 and 3503, 3441 and 3504 | Existing constants select 3503 and 3441. Verify phase-specific applications before reusing a pair. |
| 回归方程：近, 回归方程：远 | 3529, 3530 | These are separate from the preparation statuses. |
| 你好，近处世界, 你好，远处世界 | 3442, 3443 | The confirmed Delta sign mapping is Ignore1 and Ignore2 respectively. |
| 潜能量高涨 | 3444 | `MaxStacks` is 3. The cap does not establish which actions grant a stack. |
| 探测式波动炮 | 3452, 3453 | Existing constants call them right and left. Check facing and beam recipients for both orientations. |

## Action identity

All 110 existing `ActionId` constants resolved to rows, including 19 with empty CN names. A row can represent a visual helper, a cast or its effect. The values below use `Cast100ms / 10` for seconds, `CastType` for type and `EffectRange` for range. Zero cast time alone says nothing about the preceding telegraph or the encounter clock.

| Group | CN action rows | Sheet observations |
| --- | --- | --- |
| P1 循环程序 | 31491, 31640 | 31491 has a 4.0 s cast. Existing `ProgramLoop` is 31640 with 0 s. Keep both identities. |
| 清除记忆污染S, 引爆记忆污染 | 31492, 31493, 31494 | Instant type 2 with ranges 3, 3 and 100. A missed-tower observation is still required for 31494. |
| 冲击波 | 31495, 32374, 31498, 32373 | The first two are 7.9 s and 11.9 s casts. The other two are instant type 2, range 15. Other same-name rows include 31496, 31497 and 31641. |
| 全能之主, 导弹命中P, 跟踪导弹P | 31499, 31500, 31502 | 5.0 s, 3.0 s ground target with range 5, and instant range 5. |
| 火炎放射 | 31501, 32368 | Both 4.0 s, type 13, range 65. Confirm caster and orientation separately. |
| 大功率波动炮P, 扩散波动炮P, 波动炮P | 31503, 31504, 31505 | Type 12, 13, 12 with ranges 50, 60, 50 and `XAxisModifier` 6, 0, 6. |
| P2 协作程序PT | 31550, 31551 | Both 3.0 s. Existing scenario distinguishes M and F. |
| Firewall and filters | 31552, 31553 | 2026-12-24 JST · Status 3499 blocks M and status 3500 blocks F. The observed side near M receives 3500. The observed side near F receives 3499. |
| Twin departure and appearance | 31506–31511, 31561–31564 | 2026-12-24 JST · Transformation 493 selects model 2323 (`m0516`). Action 31562 maps to 4574, a 34-frame hide on `m0516` and a long camera track on `m0514`. Require the liquid skeleton before submitting that hide. Action 31564 uses 4561, a 305-frame show track on `m0515`. |
| Transition and bug effects | 31571, 31572, 31574, 31575 | Instant type 2, ranges 6, 6, 5, 20. |
| 探测式波动炮 | 31638, 31639, 31597 | Existing arm casts take 10 s. The instant helper effect has range 7. Check P3 separately. |
| P5 Delta, Sigma, Omega | 31624, 32788, 32789 | All three version casts are 5 s, type 2, range 100. |
| Near and Distant worlds | 31625 → 31626, 33040 → 33041 | Each initial effect has range 8 and its jump has range 4. The 31627 failure candidate has range 100. |
| P6 宇宙天箭 | 31650, 31651, 31652 | 6 s cast, 8 s type 12 indicator, instant type 12 effect. Check each event's time origin. |
| 宇宙龙炎 | 31654, 31655, 31656 | 5.6 s cast followed by candidate instant effects with ranges 8 and 6. |
| 波动炮 | 31657, 31658, 31659 | 10.9 s cast and two instant type 12 rows, both range 100 with `XAxisModifier` 8. The order of interception needs its own evidence. |

## Target signs and ground waymarks

The installed `Marker` sheet and the existing [Sign enum](../../Native/Runtime/AnoMech/Core/Native/Interfaces/Sign.cs) agree on all 17 slots. `SortOrder` controls the menu and differs from row order.

| Target signs | `Marker` rows | `Sign` indices | Icons |
| --- | --- | --- | --- |
| 攻击 1–5 | 1–5 | 0–4 | 61201–61205 |
| 止步 1–3 | 6–8 | 5–7 | 61211–61213 |
| 禁止 1–2 | 9–10 | 8–9 | 61221–61222 |
| 方块, 圆圈, 十字, 三角 | 11–14 | 10–13 | 61231–61234 |
| 攻击 6–8 | 15–17 | 14–16 | 61206–61208 |

`FieldMarker` rows 1–8 correspond to **A, B, C, D, 1, 2, 3, 4**. Their `UiIcon` values in that order are **61241, 61242, 61243, 61247, 61244, 61245, 61246, 61248**. Row 9 is the removal command (60026). Neither sheet allocates a target sign to a mechanic lock-on.

Use the [fixture checks](../../Tools/verify-top-fixtures.ps1) for the synthetic strategy examples. For the next CN build, re-read the named sheets using Lumina with the installed language and compare row identities before carrying observations forward. Record the encounter, phase, caster, event kind, time origin and result for every ambiguous row.
