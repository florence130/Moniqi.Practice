# MNK100 numeric foundation research — 2026-10-27

This research closes the level100 MNK base-constant and role-coefficient evidence needed for a separate future100 builder. It does not add a builder, select a runtime profile, alter the level90 benchmark, deploy a plugin, or claim client damage calibration.

## Installed CN data read

The installed client is `D:\WeGameApps\rail_apps\ffxiv(2000340)\game`, version `2026.10.06.0000.0000`. A standalone Lumina reader opened its `sqpack` files read-only. No client process writes were performed. The reusable reader source/project are retained under `Builds/Mnk100ReadOnly/Program.cs` and `Mnk100ReadOnly.csproj`.

`Builds/mnk100-readonly.json` records actual ClassJob20: ModifierStrength110, ModifierVitality100, ModifierHitPoints110, PrimaryStat1, JobIndex2. MNK uses Strength, so WeaponJobModifier110 comes from the installed ClassJob.ModifierStrength row. That ClassJob modifier is not a level90-only attribute or a derived equipment stat.

The same read records ParamGrow100: BaseSpeed420, LevelModifier2780, HpModifier4205, ItemLevelSync690, MpModifier10000. **BaseMain440 is not a named field in this CN ParamGrow export.** Its provenance is the pinned community level table below. Do not relabel BaseSpeed420 as the main-stat base.

The existing AllJobsProfileExport read-only tool separately exported MNK traits (`Builds/mnk100-job-traits.json`) and actions (`Builds/mnk100-actions.json`). These include traits577/578/579 at92/96/100 and actions36945/36946/36947/36949/36950. Full paths and SHA256 digests are retained in the adjacent evidence JSON.

## Pinned formula evidence

Repository commit: `xiv-gear-planner/gear-planner@f771f2bceedde6c73b851563266dba6eb65db6bf`.

- [xivconstants.ts](https://raw.githubusercontent.com/xiv-gear-planner/gear-planner/f771f2bceedde6c73b851563266dba6eb65db6bf/packages/xivmath/src/xivconstants.ts), lines663–681: level100 BaseMain440, BaseSub420, LevelDiv2780; mainStatPowerMod Tank190, other237.
- The same file line298 defines MNK through MELEE_STRIKING; MELEE_STRIKING at175 inherits STANDARD_MELEE. This is the non-tank role route.
- [xivmath.ts](https://raw.githubusercontent.com/xiv-gear-planner/gear-planner/f771f2bceedde6c73b851563266dba6eb65db6bf/packages/xivmath/src/xivmath.ts), lines592–597: mainStatPowerMod selects the role-specific entry, otherwise `other`. The table has no Melee override, so MNK selects237.
- xivmath.ts lines243–245 uses that coefficient in the main-stat damage multiplier: truncate(AP coefficient × (main stat − base main) / base main), plus100, divided100. This is damage scaling, not a healing-only coefficient.

Downloaded snapshots are retained at `Builds/Mnk100ReadOnly/xivconstants.ts` and `xivmath.ts`. Their saved-file hashes include the local text encoding/newline representation; the adjacent JSON binds the exact saved bytes and pinned raw URLs. Mathematical facts are extracted rather than copying implementation into production.

## Read-only attributes and future integration

`Native/Runtime/AnoMech/Core/Native/Implementations/CombatStatsReader.cs` already copies actual job/level/sync identity, Strength, Vitality, Determination, CriticalHit, DirectHit, Tenacity, SkillSpeed, AttackPower and raw physical damage. It also observes equipped main-hand item identity, quality, condition, item level, sheet PhysicalDamage and HQ bonus via EquippedWeaponStats. It requires the Framework thread and logged-in identity agreement.

`CombatEquipmentReader` and `CombatProfileReader` currently implement90/i605 projection boundaries; those must not be treated as level100 settlement. A future explicit100 builder can consume genuine100 unsynced attributes plus current physical weapon evidence, use440/420/2780, ClassJob.Str110 and role AP237, and retain unresolved statuses/equipment contexts. It must not create a100 profile by merely changing Level on a90 benchmark. Runtime choice, restoration ownership, exact level/gauge admission and numeric calibration remain separate work.

No100 builder was added during the frozen root regression. The AP237 evidence is now present and is no longer a missing-evidence blocker for the next independent100 implementation. The prior suggestion to reuse195 was incorrect and is not evidence for100.
