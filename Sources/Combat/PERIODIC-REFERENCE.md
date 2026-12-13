# CN Scholar and White Mage periodic reference

This increment supplies pure definitions and noncritical, unmodified **reference tick baselines**. It does not schedule ticks, create native status effects, write HP/MP, or emit action responses. All calculator results retain `NativeValidated=false`. Native periodic settlement and CN tick timing remain uncalibrated.

## Installed client data

`cn-periodic-source.json` combines typed local Action, ActionTransient and Status exports for build `2026.10.06.0000.0000`. The existing `CombatDataImport` was reused; its new `--statuses` option exports actual named Status fields. No second exporter/project was introduced. The two raw exports are `cn-periodic-actions.raw.json` and `cn-periodic-status.raw.json`.

| Job/action | Target Status | Level90 periodic potency / duration | Tooltip initial component | Range |
|---|---|---|---|---|
| SCH28 Biolysis16540, 蛊毒法 | 1895, 蛊毒法 | Magical DoT70 /30s | None | 25 |
| WHM24 Dia16532, 天辉 | 1871, 天辉 | Magical DoT65 /30s | Magical direct65 | 25 |
| WHM24 Regen137, 再生 | 158, 再生 | HoT250 /18s | No direct-heal clause | 30 |

Each Action has cast0ms, base recast2500ms, cooldown group58 and primary-cost type3/value4. At an explicitly supported maximum MP10000 this is400MP. At level94, Biolysis/Dia descriptions select85; those branches are deliberately rejected by this level90 definition API. Regen's description selects250 only for WHM at85+, otherwise200. Raw global-number interpretation is retained in the complete macro expressions; the caller must establish actual profile/job/level rather than borrow another job's profile.

The Action `StatusGainSelf` and `ActionProcStatus` fields are zero; neither links these target statuses. The mapping is corroborated by pinned primary [BossMod SCH AID/SID](https://github.com/awgil/ffxiv_bossmod/blob/aa70fc3ef0e88a5c8136eca790f70334dfc3f476/BossMod/ActionQueue/Healers/SCH.cs) and [WHM AID/SID](https://github.com/awgil/ffxiv_bossmod/blob/aa70fc3ef0e88a5c8136eca790f70334dfc3f476/BossMod/ActionQueue/Healers/WHM.cs), then checked against actual CN Status names/categories/descriptions. Names alone were not used to choose a Status: CN also contains different PvP/status rows with the same spell name. Duration and potency come from ActionTransient, not Status icons, `ParamModifier` or unnamed flags. A live status's caster identity must come from the owned application context; sheet flags do not supply a runtime source actor.

## Tick, snapshot and replacement references

Primary simulator [GameState at52d8a66](https://github.com/xivintheshell/xivintheshell/blob/52d8a66e74cec15ed60137d8bfb41909cc516add/src/Game/GameState.ts) maintains separate repeating DoT and HoT clocks at3s, with independent initial offsets. It captures periodic potency/modifiers at confirmation and applies the status later. Refresh replaces unresolved ticks and duration for the affected target, then associates a fresh snapshot; the global clock continues. This supports a source/target/status-owned reference model, not a new3s clock per cast. Different casters must retain separate application ownership. The native first phase, equal-time refresh/expiry ordering and source-coexistence behavior have not been measured in this CN client. The root service's exclusive expiry (`includeExpiry=false`) is an explicit candidate boundary, not an established native rule. No ground-target instant tick rule is imported for these three target effects.

Primary [SCH](https://github.com/xivintheshell/xivintheshell/blob/52d8a66e74cec15ed60137d8bfb41909cc516add/src/Game/Jobs/SCH.ts) confirms70/30s at90 but uses300MP for Biolysis, differing from the current CN Action400MP. Local CN cost wins. Primary [WHM](https://github.com/xivintheshell/xivintheshell/blob/52d8a66e74cec15ed60137d8bfb41909cc516add/src/Game/Jobs/WHM.ts) defines Dia65/30s and Regen250/18s. Its Regen also assigns initial healing potency as well as a HoT. That extra initial heal is not justified by the CN tooltip and is not added here. `InitialPotency=0` means no initial direct component in this reviewed definition; it is not proof about native application-time tick behavior.

## Selected caster DoT arithmetic

The selected primary [xivgear f771f2b](https://github.com/xiv-gear-planner/gear-planner/blob/f771f2bceedde6c73b851563266dba6eb65db6bf/packages/xivmath/src/xivmath.ts) reference places the speed floor inside its caster calculation, before trait and the low-potency bonus. For admitted ordinary WHM/SCH90 profiles, use normalized factors:

```
WD  = floor(390 * weaponJobModifier /1000 + weaponDamage) /100
AP  = (truncate(195 * (Mind -390) /390) +100) /100
DET = (1000 +floor(140 * (DETstat -390) /1900)) /1000
SPD = (1000 +floor(130 * (SpellSpeed -400) /1900)) /1000
AD  = floor(AP * DET *100) /100
PW  = floor(tickPotency * WD)
D1  = floor(PW * AD)
D2  = floor(D1 *1)       // admitted healer TEN factor
D3  = floor(D2 * SPD)
D4  = floor(D3 * trait)
tickBaseline = max(1, D4 + (tickPotency <100 ?1 :0))
```

Each intermediate is retained in `Steps`. Multiplying an already rounded direct amount by SPD is incorrect even within this selected reference: the test fixture produces1122 rather than1123. This calculator does not include variance, critical/direct outcomes, buffs or target defense.

The [alternative Ama magical-DoT implementation](https://github.com/Amarantine-xiv/Amas-FF14-Combat-Sim_source/blob/69a0d53cf756294919cd215f65d926ff531ed66d/ama_xiv_combat_sim/simulator/calcs/compute_damage_utils.py) has a different order, explicitly flags rounding investigation and omits the extra1. It was not substituted into the existing direct-formula reference family, and neither implementation is claimed to establish installed-CN exactness.

## Explicit HoT candidate

The [original Allagan5.x research](https://www.akhmorning.com/allagan-studies/how-to-be-a-math-wizard/shadowbringers/damage-and-healing/) distinguishes periodic healing from direct healing: speed is included before weapon and trait, with variance before critical multiplication. Its old magical-DoT order also differs from the selected modern xivgear reference. These historical equations cannot establish current CN constants or precise modern DoT floors.

For an ordinary non-tank90 HoT baseline, this increment combines that explicit operation order with the existing level90 HMP candidate documented in `healing-level-research.json`, and the existing modern DET140 candidate. It has a separate `HealingSourceRevision`:

```
HMP = (truncate(569 * (Mind -390) /1522) +100) /100
H1 = floor(tickPotency * HMP * DET)
H2 = floor(H1 *1)       // admitted healer TEN factor
H3 = floor(H2 * SPD)
H4 = floor(H3 * WD)
tickBaseline = max(1, floor(H4 * trait))
```

No damage AP, direct-hit factor, damage low-potency bonus or extra Regen initial heal is substituted. This is an extrapolated reference candidate, not a newly established90-level healing formula. Variance, critical outcomes and healing buffs are excluded; their historical ordering is only documented for future work. The current xivgear `baseHealing` helper was not used as a modern HoT proof.

## API and checks

`CombatPeriodicDefinitions.TryGet(actionId, jobId, level, out definition, out reason)` admits exactly the three reviewed level90 definitions. `TryManaCost` requires an explicit10000 maximum MP. Definitions retain the complete original CN macro in `CombatSource` and the independently corroborated Status mapping. Modified definitions are rejected.

`CombatPeriodicCalculator.Calculate(definition, profile, spellSpeed, profileJobId)` requires matching source job24/28, CN build, level90 constants, explicit bounded SpellSpeed, weapon job modifier115, AP coefficient195 and reviewed trait1.3. A profile does not carry job identity itself; the caller supplies that actual/owned actor fact explicitly. Missing profile/provenance, unsupported stats or forged definitions produce unsupported results. No fallback attributes are fabricated.

Source-contract tests check complete macro equality, actual typed status rows, costs/timing/range, hidden conditional branches and rejected mismatches. Arithmetic tests use explicitly labelled synthetic fixtures and a floor-order discriminator; they do not calibrate a native tick. External implementation files were reviewed as mathematical/behavioral references, not copied into production. URLs, pinned revisions and reviewed file hashes are retained in the combined source JSON.
