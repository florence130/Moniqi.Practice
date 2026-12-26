# Item-level synchronization

## Dancing Mad practice equipment (2026-12-26 JST)

[REMOVED] Dancing Mad no longer inherits the Eden i735 roster. The installed CN
`ContentFinderCondition[1094]` points to territory 1363 with class/job level sync 100,
item-level requirement 0, item-level sync 0 and fixed sync false. These fields do not
define an equipment set. `Level100Raid790V1` selects a fixed progression set with
i790 armor and accessories, i795 main hands and the i795 Paladin shield. The displayed
average is i790. The i795 weapon tier supplies 158 weapon damage. This is a practice
choice, independent of any later duty sync changes.

`UmadRun` and `PeerUmadEncounter` choose the same contract before preparing the
roster. `CombatParty100` uses it for local and remote job models, equipment, maximum
HP, attacks, healing, pets and consumables. A prepared model stays with its owning
transport. Weakness applies before the party bonus. All 21 jobs use the usual level
100 action rules. Eden, level 100 training and Action Lab keep the i735 baseline.
The ready-room preview only reads the job. The normal session and peer restore paths
own temporary HP changes. No gear, inventory or job unlock is modified.

The versioned [raid roster](Rules/cn-2026.10.06/equipment-100-raid790-v1.json) records
the xivgear source, zero-based set index, item and materia rows by slot, food, main hand,
delay, base and pre-party main stat, vitality and tribe where supplied. A missing tribe
uses the sheet's neutral base. Each row includes food, full melds and a 5% party bonus.
Grade 4 gemsap is a separate simulated action. No consumables are used from the bag.

To reproduce the export, save the xivgear `GET /fulldata/{raidSet.source}?partyBonus=5`
responses from `api.xivgear.app` under lowercase job names such as `sch.json`. Retain
the source responses when comparing revisions because `bis/{job}/current` can change.
Run [Export-Raid790.ps1](../../Tools/AllJobsProfileExport/Export-Raid790.ps1) with
`-InputDirectory`, `-FrameworkDirectory` for Lumina and `-SqPackDirectory` for the
CN data. The exporter checks the duty row, jobs, slot counts, weapons, offhand, item
levels, melds, food, medicine and HP. It recomputes HP from the job modifier and
fed vitality. The results are practice presets, pending in-client comparison.

## Equipped weapon attributes (2026-12-20 JST)

### Entry follow-up (2026-12-21 JST)

The live level-sync path now uses the validated `CombatEquipmentSlotReader` for Manderville
main-hand and off-hand rows. It no longer relies on the legacy materia-ID switch, so selected
attributes and item-level caps follow the same source as pre-entry profile capture. i615, i630,
i645 and i665 Manderville weapons use the same slot and speed rules, while replica i1 rows remain
outside the custom-weapon contract.

If a Manderville allocation or active meal or medicine cannot be reconciled with the panel,
local Dragonsong can start with the same job's reviewed i605 preset. The ready panel announces
that selection. The adapter rechecks the original actor, job and equipped-item identity and
uses the existing asynchronous practice-job preparation. The fallback never certifies an
incomplete allocation as actual gear. Explicit actual-gear selection still requires full coverage.

Pre-entry attribute capture accepts a reviewed food and medicine status when the current panel
matches the observed equipment. The captured `Current` snapshot retains the real bonuses for
diagnostics. Its DSR90 practice snapshot excludes those bonuses because the practice medicine
clock owns the simulated tincture. The inn's original food and medicine rows are saved with their
slot and remaining time, removed from practice-owned status packets, and restored after the inn
reload with elapsed time applied. Free Company and squadron effects that do not alter combat
attributes are retained in the status policy, including the CN city Sprint-duration effect.

The reported `mainHand` failure was item **40950**, the i665 Reaper weapon 曼德维尔盈满扎戈斧镰. The installed CN `2026.11.25.0000.0000` `Item` row supplies 416 STR, 458 VIT, 132 physical damage and a 3,200 ms delay. Its zero meld slots do not describe the player's three choices. [REMOVED] `TryReadAttributes` previously rejected every entry in `MandervilleWeaponEnhance` and `ResistanceWeaponAdjust` before it could resolve those choices.

The [equipped slot reader](../../Native/Runtime/AnoMech/Core/Native/Implementations/CombatEquipmentSlotReader.cs) reads each nonempty `InventoryItem.Materia` ID and its `MateriaGrades` index from the same copied item. The [typed inventory definition](https://github.com/aers/FFXIVClientStructs/blob/main/FFXIVClientStructs/FFXIV/Client/Game/InventoryItem.cs) and [XivGearExport](https://github.com/VioletStardustXIV/XivGearExport/blob/main/XivGearExport/XivGearSet.cs) provide independent references for the fields and their use. Installed `Materia.BaseParam` and `Materia.Value[grade]` supply the attribute and amount. Each observation retains the original socket, ID and grade for the second read and marks a weapon choice with `IsRelicStat`. The equipment identity already includes all five ID/grade pairs. A changed allocation on the same weapon invalidates the capture.

* `MandervilleWeaponEnhance` lists four options per weapon, including the i795 Phantom weapons in this CN build. The selected IDs must be distinct and match two large and one small index on that weapon. The Paladin sword and shield have separate indices. Grade zero is valid for the shield's small attribute. For 40950, the choices are Critical Hit, Direct Hit, Determination and Skill Speed. Two 306-point choices and one 72-point choice become 269/269/72 at i605 and 287/287/72 at i635.
* `ResistanceWeaponAdjust` lists allowed attributes and the per-attribute and total limits for i515 and i535 weapons. CN `Materia` rows 1249–1402 encode the seven secondary attributes in 22 rows each, covering values 1–220. Empty entries add nothing. The reader never fills unused points.

Only a complete, validated allocation contributes to `EquipmentSyncItem.BaseStats`. The shared calculator caps those values individually. Ordinary melds remain in `EffectiveMateria` and drop off above the target level. The [attribute reader](../../Native/Runtime/AnoMech/Core/Native/Implementations/CombatAttributeReader.cs) still compares all twelve unsynced attributes with the current panel before the synchronized profile can be selected. Unresolved allocations, invalid quality or job, broken items and unsupported bonuses still block activation. The legacy level-90 delta path and standalone level sync are unchanged. No inventory field is written.

The [installed-sheet tests](../../Native/Runtime/tests/AnoMech.Tests/Core/Native/Implementations/CombatRelicEquipmentTests.cs) use synthetic inventory entries. They cover all 744 allocations across 62 Manderville and Phantom weapons and shields, a full allocation on each of the 36 Resistance items, a twelve-slot Reaper panel fixture, reallocation, invalid input, ordinary melds and slot caps. The i735 check covers the shared item calculator. It does not change the selected Lv.100 gear profile.

On 2026-12-20 JST, the same 375 focused tests passed with zero skips on Blue (Dalamud 15.0.4.2) and Soil (15.0.4.3), including all 11 weapon allocation cases. Both builds' assembly references and the test copies of Dalamud and FFXIVClientStructs matched their respective [CN framework contracts](../../Native/Runtime/AnoMech/Cn/cn-client-build.json). With a separate output root, disable MSBuild candidate assembly lookup (`-p:AssemblySearchPath_UseCandidateAssemblyFiles=false`) to prevent existing local `bin` files from taking precedence over the selected framework. No plugin was installed. Live equipped-item capture and native duty sync still require separate observations.

## DSR rule and current implementation gap

Reviewed 2026-10-30. The [official duty entry](https://na.finalfantasyxiv.com/lodestone/playguide/db/duty/ba184b63c2d/) specifies level90 on entry and item-level sync605. These are separate constraints: observing level90 does not validate equipment attributes or effective weapon damage. Do not scale level100 damage by 90/100, or treat every player's synchronized gear as an identical stat profile. Slot caps, actual item stats, quality/relic semantics, applicable materia, food and party bonuses must be resolved individually. Installed `cn-gear-sync-sources.json` identifies its CN build and exports ItemLevel605 physical/magical weapon-damage fields as120; this is a cap source, not evidence that every equipped weapon has120 effective damage.

Current `Native/Runtime/AnoMech/Core/Native/Implementations/LevelSync.cs` applies the duty's level and has a complete-equipment projection branch gated by `CombatHealerJobs.CanProject605` plus captured coverage/identity conditions. The generic `GetSyncedAttributes` branch's supported attribute list contains only SkillSpeed and SpellSpeed. DRG is outside the healer branch, so the implementation does not establish complete i605 primary/substat synchronization for DRG. `CombatStatsReader` explicitly reports unresolved synchronized weapon damage; `Player/PlayerDamage.cs` falls back to the original weapon sheet value. Training explicitly disables duty sync. Existing MNK100/confirmed-practice-profile exceptions also mean a local practice mode cannot be assumed to follow retail DSR sync universally; preserve those contracts when designing a separate DSR profile.

No fresh real-duty or simulator entry/exit measurement was performed in this review. The user cannot readily enter retail DSR, so continue with offline equipment projections and retained logs; real-duty entry is not a prerequisite for that work. An eventual independent native-sync validation should compare the same character/equipment before entry, after real DSR sync and after exit, followed by equivalent simulator observations. Capture native effective level, equipment/HQ/materia/relic inputs, effective weapon damage, primary/secondary stats, HP/DEF/MDef, active food/party/status modifiers and available skill/trait branches. A displayed level, a matching GCD or an isolated damage sample is insufficient. Record profile provenance and missing inputs explicitly; do not compensate for incomplete synchronization by fitting skill damage multipliers. The two DRG players in the2026-10-30 retained-log audit have empty gear arrays and no primary/DET/WD profile, so their damage fits cannot validate native i605 synchronization.

`EquipmentSyncCalculator` is pure and writes neither native stats nor LevelSync. Supply every required slot (explicit empty slots are allowed), quality/relic-resolved item attributes, *effective* materia contributions after native caps, per-stat target caps and provenance. Above-target items clamp base values independently and remove materia. At/below-target items retain their contributions. Unknown quality, missing caps or incomplete slots return unsupported with no applicable delta. Partial item diagnostics remain visible. `FullCharacterProfile` is always false: food, party bonus, traits, race/job baseline and level sync need separate composition and rounding.

This revision covers item-level sync at an unchanged effective character level. Do not apply it for level changes; equip-level-forced synchronization and level-dependent special items need explicit support. Unique slot names must distinguish left/right rings. Effective materia is an input, not a guess from the maximum slot count.

Actual installed CN `2026.10.06.0000.0000` rows are exported in `cn-gear-sync-sources.json`: ItemLevel605/615, Item37867, BaseParam1..46, all EquipSlotCategory and Materia rows. The importer supports `--gear <itemId...>` for a subsequent full equipped inventory. It reads sqpack only.

For SCH weapon37867, actual MeldParam index6 and TwoHandWeaponPercent140 give i605 MND304, VIT288 (MeldParam90), DET/CRIT269. Its native MND321/VIT308/DET275/CRIT193 become 304/288/269/193 before any other profile modifiers. Materia72 in the test is explicitly synthetic, not the player's observed melds. Weapon magic damage is a separate ItemLevel field (605=120; 615=122), not obtained via the main/substat slot cap equation.

Mathematical reference: [xivgear fixed revision f771f2b](https://github.com/xiv-gear-planner/gear-planner/blob/f771f2bceedde6c73b851563266dba6eb65db6bf/packages/xivmath/src/xivmath.ts), `statCapWithJob`; [sync application](https://github.com/xiv-gear-planner/gear-planner/blob/f771f2bceedde6c73b851563266dba6eb65db6bf/packages/core/src/datamanager_new.ts), `applyIlvlData`; [reference vectors](https://github.com/xiv-gear-planner/gear-planner/blob/f771f2bceedde6c73b851563266dba6eb65db6bf/packages/core/src/test/stats/sync_stats_tests.ts). No license was found, so no source implementation is copied. Independent decimal arithmetic applies floor after job scaling, floor after slot scaling, then half-up integer rounding after division by10. Three regression values labelled as game-observed by upstream match our implementation; this does not constitute local CN in-game synchronization validation.

[DEPRECATED] The original review still needed full equipment inputs. The current attribute path captures all twelve slots with quality, materia and the supported weapon allocations above. A main-hand-only profile cannot establish DSR item-level605 totals.

## Independent defense projection

`EquipmentSyncItem.Defense` now records actual quality-adjusted item defense, raw sheet fields, bonus terms and target caps. `EquipmentSyncResult.Defense` contains complete current/projected equipment totals and deltas. `CombatEquipmentObservation.Defense` and `CombatProfileBuildResult.Defense` expose actual native DEF/MDef plus a nullable projected pair, target item level, coverage and reasons. This channel is independent of offensive coverage and **never enters Sync.StatDelta or native LevelSync writes**.

Actual defense starts with installed CN `Item.DefensePhys/DefenseMag`; normal/HQ map entries21/24 are additional terms, never replacements. The primary [data API ItemImpl, fixed c1dd6e6c637110cd7edb0f658f8695bffab22219](https://github.com/xiv-gear-planner/xivgear-data-api/blob/c1dd6e6c637110cd7edb0f658f8695bffab22219/src/main/groovy/gg/xp/xivgear/dataapi/models/ItemImpl.groovy#L86) distinguishes raw defense from quality bonuses. The [pinned gear reader](https://github.com/xiv-gear-planner/gear-planner/blob/f771f2bceedde6c73b851563266dba6eb65db6bf/packages/core/src/datamanager_new.ts#L700) reads independent defense values and skips DEF/MDef in its generic attribute map. We independently compose the actual native HQ flag and installed rows, without copying upstream source.

Caps use `ItemLevel.Defense/MagicDefense`, `BaseParam21/24.MeldParam[Item.BaseParamModifier]` and the actual slot percentage through the existing slot-cap arithmetic. `CalculateDefenseSlotCap` accepts an explicitly present zero slot percentage as cap0; missing fields/indices/caps remain unsupported. The ordinary offensive cap entry retains its zero-percent rejection.

Installed CN i605 defense is4486, healer physical/magic modifiers are40/70, head slot176 and body236. HQ head39057 is294/515 plus33/57, giving327/572 with caps316/553. Its NQ294/515 stays unchanged below those caps. HQ body39058 is438/767 with caps423/741; hands37789 and feet37791 are320/559 with caps316/553. The five fixture armor pieces total1843/3224 before sync and1794/3141 after per-item clamping. These are sheet-derived fixtures, not a player's observed loadout.

HQ accessory39070 has sheet0/0 plus explicit bonuses1/1 and target caps0/0. Under the referenced model it contributes1/1 before sync and0/0 when above target. That bonus1 cannot replace an armor piece's raw defense. At/below-target items retain actual quality-adjusted defense; no stat is raised to a cap or assumed HQ.

Character projection adds the complete equipment delta to actual unmodified native values. It requires all requested slots, resolved quality/special semantics, stable inventory/player identity, unchanged level90, equal defense readbacks and no active/unknown statuses. Current local scenes are not projected again: capture this baseline before entry. A native total below the complete equipment sum is rejected as unresolved baseline/quality decomposition. Failures preserve actual values but leave projection null with reasons, without disabling independently supported offensive coverage. No NPC armor, naked-defense default or passive mitigation is inferred.

Sources are `cn-equipped-regression-items.json` SHA256 `89FB6CDCEE00D80E2C58991B777809EBBE0BA78F50E40BE644895FE5F05AB44D` and `cn-gear-sync-sources.json` SHA256 `24C11894F513093C7E73CFE9EC1F6804F10CFD263D79ABCFE0C3C02AC850FE36`. Tests cover these rows, explicit synthetic native baselines, quality/zero-cap boundaries, partial inventory, buffs, legacy constructors and independent offensive coverage. This is read-only source-backed projection, not native CN rounding calibration or an implemented defense-sync/restoration step. No live read or client write was performed in this implementation.
# Actual defense projection follow-up

`Evidence/control-v2/p4-feedback-final-native.jsonl` actually reads SCH90 current DEF1848/MDef3229 and supported i605 equipment-only projection1794/3141, with an empty Unsupported list. Both Equipment.Snapshot.Defense and NumericProfiles.Snapshot.Profiles.Defense agree. This was captured after normal leave in inn990; it does not certify synchronized native defense, NPC armor or a full incoming target profile. No native defense was written. Final deployment/readback report: `Evidence/native-online/p4-feedback-defense-followup-20261025.json`.

