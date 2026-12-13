# Source-backed NPC i605 equipment defense

`NpcDefensiveProfiles` exposes equipment-only DEF/MDef, TEN and TEN applicability for the same nine explicit level90 benchmark loadouts as `NpcCombatPresets`. It neither reads nor writes a native NPC, supplies a boss's pre-defense damage, nor claims complete incoming context. All profiles retain `NativeValidated=false` and `CompleteIncomingContext=false`.

## Actual installed CN export

The existing `NpcProfileExport` now emits named defense fields for every selected item, in addition to its existing offensive stats. Export command:

```powershell
& Tools/vendor/dotnet-sdk10/dotnet.exe run --project Sources/Combat/Import/CombatDataImport.csproj --artifacts-path Builds/NpcDefensiveProfilesValidation/import-artifacts -- D:/ffxivsd/ff14_sd/game Sources/Combat/npc605-defensive-profiles.json --npc
```

The original `npc605-profiles.json` remains unchanged. The new JSON contains complete selected gear, actual item IDs/levels/quality, raw Item defense, defense additions, each cap input and result, job-level totals, and actual tank Trait/TraitTransient fields. Data is from CN `2026.10.06.0000.0000`; no process was accessed.

| Job | Equipment DEF | Equipment MDef | TEN | TEN applies | Established passive |
|---|---:|---:|---:|---|---|
| WAR21 | 4492 | 4492 | 1095 | true | Trait318, damage taken80/100 |
| PLD19 | 4492 | 4492 | 1095 | true | Trait317, damage taken80/100 |
| WHM24 | 1800 | 3145 | 400 | false | Unknown/null |
| SCH28 | 1800 | 3145 | 400 | false | Unknown/null |
| DRG22 | 3145 | 2473 | 400 | false | Unknown/null |
| MNK20 | 2473 | 2473 | 400 | false | Unknown/null |
| BRD23 | 2473 | 2473 | 400 | false | Unknown/null |
| BLM25 | 1800 | 3145 | 400 | false | Unknown/null |
| SMN27 | 1800 | 3145 | 400 | false | Unknown/null |

These are loadout-specific values, not role-average armor or values inferred from the player's Scholar projection. All selected items are explicit normal-quality items that cannot be HQ, without materia/food/party bonuses. There are11 slots per loadout; PLD also has a shield, giving12. TEN is the existing exported400 baseline plus each selected item's synced stat19 contribution. Its applicability agrees with the existing tank/non-tank profile definition; no extra target TEN is fabricated.

## Independent defense arithmetic

Actual equipment defense begins with `Item.DefensePhys` and `Item.DefenseMag`, plus explicit normal-quality BaseParam21/24 additions if present. A generic stat-map entry cannot replace the dedicated raw armor field. This separation follows the primary [ItemImpl c1dd6e6](https://github.com/xiv-gear-planner/xivgear-data-api/blob/c1dd6e6c637110cd7edb0f658f8695bffab22219/src/main/groovy/gg/xp/xivgear/dataapi/models/ItemImpl.groovy) and [gear reader f771f2b](https://github.com/xiv-gear-planner/gear-planner/blob/f771f2bceedde6c73b851563266dba6eb65db6bf/packages/core/src/datamanager_new.ts) references. This export independently uses the previously implemented defense-cap arithmetic rather than copying external code.

For each item above605, clamp each defense independently to the cap built from `ItemLevel605.Defense/MagicDefense`, `BaseParam21/24.MeldParam[Item.BaseParamModifier]`, and that item's slot percentage. Explicit zero slot percentages produce cap0. At or below605, retain the actual item value; do not lower it to an estimated cap and do not raise it to the cap. Every loadout's selected610 left ring therefore changes from raw1/1 to0/0. At605, accessories with actual dedicated raw1/1 retain it.

A useful CN boundary is SCH body38983: actual i605 physical defense424, estimated605 slot cap423. It retains424 because its own item level is already605. This and the retained accessory values explain why this benchmark's1800/3145 is different from the earlier player's projected1794/3141. Those two loadouts must not be substituted for each other. PLD's selected shield35264 has raw0/0 and cap0/0; this export neither invents shield armor nor models random blocking.

## Passive source and remaining context

The installed PLD Trait317 and WAR Trait318 are both 防护精通, level1, value-20, with matching ClassJobCategory membership. Their actual TraitTransient text explicitly reduces damage taken by20%. `IncomingPassive` therefore exposes a separately sourced80/100 factor. Current official [Paladin](https://na.finalfantasyxiv.com/jobguide/paladin/) and [Warrior](https://na.finalfantasyxiv.com/jobguide/warrior/) guides independently corroborate that effect. No damage-type restriction is added to that unqualified trait clause. Passive mitigation is not folded into armor or TEN and is not applied twice.

For the other seven jobs this increment has not established a generic passive incoming factor. `IncomingPassive` is null with an explicit reason; no implicit100/100 identity is returned. Likewise, active buffs, shields, block/parry, vulnerability, split/falloff, randomness and stage order remain caller-owned explicit contexts. Source-backed equipment totals do not prove that spawned native NPC attributes equal them, or that no innate baseline/other modifier applies. A native target readback or a separately justified application model is still required before representing these equipment values as actual client DEF/MDef.

## API and offline checks

`NpcDefensiveProfiles.TryGet(jobId, level, out profile, out reason)` accepts only the nine exported jobs at90. The result contains `EquipmentPhysicalDefense`, `EquipmentMagicalDefense`, `Tenacity`, `TenacityApplies`, nullable `IncomingPassive`, its source/unknown reason and game version. Unknown jobs/levels have no fallback. It does not construct an `IncomingTargetProfile` or a supposedly complete ordered context.

Source-contract tests cover all nine totals, every selected slot and cap input, unchanged TEN versus existing presets, the at-target424/cap423 boundary, above-target zero-cap accessories, PLD's additional shield, actual tank trait membership/value/description, unknown passive behavior and unsupported jobs/levels. They verify data composition and API boundaries, not native incoming settlement or calibration.

## Separate synthetic healing-validation fixture

`CombatHealingProbeDefinition` is a pure planner in `CombatResolutionHealingProbeDefinition.cs`. Its presentation Action25300 is only a cue: no actual action potency or encounter damage is inferred. The fixed pre-defense amount100000 and chosen DEF→TEN→passive→identity mitigation/variance/split/falloff order are labelled `SYNTHETIC controlled healing validation` on every stage. Zero shield is also an explicit fixture choice. The existing incoming calculator predicts48204 damage for the reviewed WAR benchmark, independently for physical or magical damage.

The builder accepts only a matching owned-party non-player WAR identity, its canonical reviewed armor/TEN/verified80% tank-passive profile, full positive health without practice protection, and a caller-confirmed neutral context. It requires predicted damage strictly below current HP. No native operation or HP mutation occurs here. Local P1, one-shot authorization, current ownership, fresh health/status revalidation and the subsequent healing action are controller responsibilities; this fixture is never a default DSR attack. The modeled benchmark armor remains explicitly different from an assertion about actual native target DEF/MDef.
