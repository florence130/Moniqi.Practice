# NPC healing practice policy

This pure policy proposes an action and target. It neither moves nor casts, spends MP, writes HP, or controls the local player. Generic immutable target tokens allow the owned combat service's identity tokens without introducing native dependencies into the data layer.

The caller explicitly supplies an owned-NPC source flag, owned living party HP snapshots, source-aware Regen refresh state, and practice thresholds. Targets with full HP, invalid HP bounds, zero HP, missing ownership or non-party relation are excluded. The lowest fractional HP is treated first. WHM emergency targets use Cure II; stable deficits may receive Regen if that source needs a refresh. SCH uses Physick. Stable targets already carrying this source's Regen do not provoke repeated refreshes; if all injured targets already carry it, direct healing addresses the remaining deficit. The thresholds are configurable practice policy, not retail rules or calibrated clinical predictions of future damage. No predicted damage or GodMode healing demand is fabricated.

## CN source definitions

`cn-player-actions.raw.json`, game `2026.10.06.0000.0000`, executable SHA256 `958B78E278AD896493C484EB313FF605AB41EDEFEF74F92B0EE078E69B281BF9`, contains typed local Action and ActionTransient rows:

| Action | Level90 branch | Base cast | Base recast | Range | Cost type/value | Cooldown |
|---|---:|---:|---:|---:|---:|---:|
| Cure II 135 | WHM24, potency800 at level85+ (otherwise700) | 2000ms | 2500ms | 30 | 3 / 10 | 58 |
| Physick 190 | SCH28, potency450 at level85+ (otherwise400) | 1500ms | 2500ms | 30 | 3 / 4 | 58 |

Cost type3 is the existing percentage-of-maximum-MP contract: at the supported10000 maximum these values are1000 and400MP. The helper retains raw cost fields rather than spending MP. Both permit self/party/alliance/ally, reject hostile targets, require line of sight, and do not require facing. This policy deliberately selects only owned party targets. Cure II has ActionProcStatus2; no Freecure proc, cost waiver or unknown buff is inferred. Actual cast/recast speed scaling, cooldown, MP ownership, LOS/range, target survival, modifier completeness, numeric formula and final native settlement remain shared scheduler/service admission responsibilities.

Regen137 uses the separately reviewed `CombatPeriodicDefinitions` and its source-aware `NeedsRefresh`. An injured local player may be a healing target, but the player is never an automatically operated source. Missing or absent incoming damage leaves full-health actors alone. A direct recommendation is still a cast (Cure II2s or Physick1.5s before scaling), not an invented instant emergency spell.

## Current native integration and limits

`ClientCombatRuntime` uses an explicit practice threshold of60% HP and minimum1000 missing HP, with support selection before hostile target selection. The existing scheduler preserves cast/recast/MP, movement cancellation and per-run identity guards. Direct healing uses the shared level90 candidate healing formula; Regen uses its separate snapshot and source-aware periodic service. Current range checks use actual positions and hitboxes. There is no independent line-of-sight readback yet; open-arena validation does not establish correctness through walls or other occlusion. Proc-driven free costs, full healer rotations, AoE healing, shields and emergency cooldowns remain unsupported.

Actual native verification is recorded in `Evidence/native-online/healing-combat-followup-20261025.json`. A fixed one-shot synthetic nonlethal injury is only exposed through the development CLI during early unprotected local P1. It is absent from normal mechanic definitions and Unity controls. Its pre-defense100000 input, identity mitigation/variance and shield-free context are artificial test inputs, not DSR numbers. Benchmark armor/TEN and the sourced tank passive are explicit fixture inputs, not a native armor observation. The resulting actual HP loss was followed by Cure II and positive Regen recovery, with native status158 attributed to the correct WHM. NPC Physick has combined fake-transport coverage; it was not live-tested in this batch.
