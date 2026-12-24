# Three-job roguelite playtest

2026-12-23 JST · The Soil Game Hall exposes `actionlab/rogue` in the desktop selector and in the in-game practice panel. Enter from an inn on a level 100 Dragoon, Dark Knight or Bard. The run uses the existing i735 player model, native PvP hotbar, targeting, action receipts and combat text. The three practice modes retain their separate point system.

## Implemented opening choices

`AdventureWindow` displays all seven descriptions, the four-fight route, current HP, enemy HP and a short tactical note. It replaces the narrow bridge only during decisions. The choice list scrolls independently of the confirmation buttons. On a small viewport the sidebar follows the list. Select a card and confirm it to commit an opening, claim or purchase. Refresh and Rabbit reveals are direct actions labelled with their cost. The two Rabbit options stay visible until confirmed. Fate reveals its second item only after the claim. Slots 8 and 9 retain movement and role actions. Only a blessing with a new active action occupies slot 10.

| Opening | Runtime effect |
| --- | --- |
| 幸福兔祝福 | Earn 11 tokens per reward instead of 10. Twice per run, reveal a different relic and keep either. A reveal consumes the use. Each free or paid pick allows at most one reveal. |
| 命运抽卡 | On the first victory, keep the normal choice or take two random relics. Only one is visible before claiming. |
| 以小钓大 | On the first pick, take it now or defer it. The next victory returns that pick, a distinct relic from its family and the normal choice. |
| 身经百战 | Start every fight with Dragoon 3178 and 29495 on slot 5 for 10 s, Dark Knight 3034 and a free 29091 for 15 s, or Bard 3137 and 29392 on slot 1 for 10 s. Existing follow-up and consumption rules apply. |
| 嗜血本能 | 12985 grants 1677 for 45 s with a 60 s recast. Direct hits recover 25% of HP actually removed, capped by missing HP. Eventide retains its own HP rule. |
| 疾风突袭 | 41595 moves to a target within 15 m and hits enemies along the path. Each hit release adds one stack of 4237 for 40 s, up to three stacks. Recast is 30 s. |
| 背水一战 | 13006 grants 1653 for 48 s, with a 90 s recast. Each of 16 stages adds 4% physical damage per stack, up to 64%. Every 3 s the current stage costs 360 HP per stack, including the last tick. This can kill the player. |

## Run and rewards

`ActionLabScenario` owns the fights and the local clock hold. `LabAdventure` owns the `actionlab.relics` random stream, tokens, current offers and pending decisions. Zero requests a fresh seed. A positive seed reproduces the draw order. `ClientBridgeWindow.Adventure` queues changes for a framework update and checks the original session before applying them. `/tataruhelper` reopens the panel.

The four encounters reuse the practice arena and the existing knight and stone opponents. Fight two staggered knights, a knight with ranged support, a tougher knight, then the final pair. The first three victories offer three distinct relics. Spend 3 tokens to refresh before picking or 20 to take an extra remaining item. Only the last victory finishes the pull. `ActionKit` keeps recasts and charges. HP and activated opening effects carry over. A transition clears buffered input, job replacements, old targets, fields, barriers and scheduled enemy attacks. The choice screens hold the local simulation clock while leaving the instance exit and framework input running.

Relics apply existing statuses at the start of each subsequent fight. Attack uses 1646, 4251 with 4252, and 2326. Recovery uses 2323, 4257 and 158. Guard uses 1191, 3188 and the existing exact shield owner for 3031. `PvpEffects` processes confirmed enemy HP loss, stack changes and healing. `SoloCombat100` settles direct hits and recovery. Double Edge uses the existing bounded HP write and periodic health event. Nothing writes to permanent actions, inventory or account progression.

The four encounters, economy, relic values, Bloodbath percentage, kick potency and 10% bonus per stack are simulator tuning. Client rows supply action identities, status identities, action recasts, shapes and motion data. Check actual hotbar transitions, native presentation and pacing in Soil separately from the focused `ActionLabAdventureTests` and installed sheet checks.

## Adventure balance and evidence

2026-12-23 JST · `[REMOVED]` Adventure's 960 minimum counter potency and multiplicative stacking between relics and opening bonuses. The other practice modes retain their earlier rules. The first divergence occurred in `ActionBook.Resolve`. The counter floor applied before distance, HP and multi-hit modifiers, so even a weak arrow could become a finisher. `AdventureBalance` now prices high-impact actions and scales the conditional bonus while preserving the job's thresholds. A counter adds 35% to the base hit. Direct secondary targets use 70% potency except Pitch Perfect, which retains 50%. `PvpEffects` adds adventuring bonuses together, limits the drain on 29490, 29087 and 41438 to 55% each and sets status 1982's drain contribution to 25%. Eventide retains its HP payment and recovery window. `SoloCombat100` still owns native receipts, individual rolls, HP bounds and meter credit. No health-relative damage cap was introduced.

`LabAdventure.Encounter` is the shared source of wave previews and spawns. HP by fight is 225k + 225k, 300k + 240k, 550k and 705k + 260k. With seed 1 and the same aimed Dragoon attacks, timed steps, Fishing and no invincibility, the first fight ended at 21.6 s and the fourth at 123.3 s with 74,520 / 150,000 HP. The previous script ended at 5.6 s and 75.3 s. With a counter ready, the new first-target samples for Sky Shatter, Eventide and four-charge Harmonic Arrow were 81,725, 77,986 and 65,483. These are reproducible samples, not maximum rolls or estimates of player clear times.

## Deep Dungeon map investigation

2026-12-23 JST · Read-only inventory of the installed CN client. `ActionLabMapTests.FirstDeepDungeonSetsResolveToLocalLayoutMarkers` joins the first `DeepDungeonLayer` for each duty through `RoomA/B/C`, `DeepDungeonMap5X` and `DeepDungeonRoom`. In these samples `Level[0].RowId` matches an instance in an `LVD_zone_*` layer of `planmap.lgb`. Each scene also has an LVB and `bg.lgb`. No map assets are bundled with the plugin.

| First territory | Layer | Grid IDs | Matched markers | Observed marker heights |
| --- | --- | --- | --- | --- |
| Palace of the Dead 561 | 1 | 1, 2 | 21 + 21 | −4 to +4 |
| Heaven-on-High 770 | 21 | 28, 29, 30 | 21 + 21 + 12 | −6 to +6.02, grid 30 at 0 |
| Eureka Orthos 1099 | 31 | 37, 38 | 21 + 21 | −1.07 to +6.93 |
| Pilgrim's Traverse 1281 | 41 | 49, 50 | 21 + 21 | 0 to +5.01 |

The 180 markers are shared effect positions. They do not establish floor safety, permitted edges, active walls, default visibility or party spawn points. The Palace background includes a separate door layer and boss parts. Heaven-on-High grid 30 has a flat 4-by-3 marker arrangement at 54-unit spacing. Its geometry still needs observation before assuming twelve separate rooms.

The current `ActionLabZone` uses the training territory and a fixed origin. The scenario clamps to a 17.5-unit circle and resets vertical offsets beyond two units. A territory substitution would leave those constraints in place. `MapController` already has map effects, while `ILayoutFunctions` describes active layers. The current adventure has no verified deep-dungeon wall mapping or route owner.

For the first in-client trial, examine one adjacent, nearly level pair on Palace grid 1 (markers for rooms 5 and 10). Check floor height, wall state, passage in both directions, enemy pursuit, ranged line of sight, step and dash, retry and exit. Use Heaven-on-High grid 30 as a flat movement comparison if needed. Only add verified edges to a per-territory graph. Use an independent seeded `actionlab.route` stream to pick a connected route with an optional fork, two early combats, an elite and a final encounter. Keep rewards, combat rolls and route rolls independent. A closed path must stay out of the candidate graph. No automatic floor generation, map selection or live zone transfer ships in this build.

## [DEPRECATED] Earlier design proposal

The following ideas remain historical context. Route selection, elite add waves, job-specific relics, evolving action rewards and the duration target are outside this playtest.

### Earlier encounter outline

Use a single existing arena and a level 100 job selected in the inn. Target six to eight minutes from first input to results. Start at the practice field's baseline PvP timing, with Sprint on slot 8, the selected role action on slot 9 and two empty reward slots. Start with one choice before the first fight. Offer another choice after each of the first three rooms.

| Room | Encounter | Decision to observe |
| --- | --- | --- |
| 1 | Two melee pursuers enter from different angles. Stagger their first telegraphs. | Group the enemies for an area hit or interrupt the first attacker. |
| 2 | Pick the pursuit route with fast enemies or the artillery route with a stationary caster. Show each route's reward family in advance. | Choose a challenge that suits the build, or fill a weakness. |
| 3 | An elite alternates a line attack, a delayed circle and a punishable recovery. One add joins at half health. | Spend movement on offense, save it for the circle or use the add for a job trigger. |
| 4 | A boss repeats the same readable patterns, then combines two of them with a staggered add wave. | Use the accumulated build under pressure. Finish with a short summary of the chosen upgrades and their contribution. |

Each transition stops enemy casts and pending hits, clears old targets and ground fields, and freezes player timers while the player chooses. Carry HP, remaining cooldowns, charges, earned skills and relics across rooms. A modest heal after the elite is an initial tuning option. Death, abandon and return to the inn dispose the entire run. Retry starts fresh with a replayable seed.

### Earlier job reward ideas

| Job | Baseline decision | Example job reward | First check |
| --- | --- | --- | --- |
| Dragoon | Spend Elusive Jump to open distance for Wyrmwind Thrust or save the jump to evade. | A Wyrmwind hit from at least 15 m shortens the next High Jump recast once per release. | A ranged finisher should give the player a way back into melee. |
| Dark Knight | Pay HP for Shadowbringer or time The Blackest Night to earn a free cast. | A confirmed shield break empowers the next blood weaponskill to restore HP. | An expired or replaced barrier grants nothing. HP costs never count as incoming damage. |
| Bard | Spend Chordal Arrow early or build four charges while repositioning and earning Pitch Perfect. | A four-arrow release grants one use of Pitch Perfect. | Four damage entries remain one release for reward and proc accounting. |

Offer three nonduplicate choices from a job modifier, a shared relic and a new or evolved action. Reuse the existing drain and haste rules as the initial shared pool. Use the existing Crescent Isle action pairs for slots 10 and 11. An evolution replaces its parent in place and retains its remaining cooldown. Exclude capped or invalid choices. Show the actual change in recast, health cost or trigger before accepting. Keep basic sustain available through rewards without reinstating the four removed common buttons.

### Earlier validation outline

1. A run controller owns the seed, current encounter, reward offers and transition state. Each room owns its opponents, telegraphs and event scope. Keep the same `ActionBook` and `ActionKit` for the run.
2. Keep all input and presentation on the scoped native hotbar. `PvpRotation` owns conditional replacements. `ActionKit` owns charges, locks and the input buffer. No queued action may cross a room transition.
3. Use `SoloCombat100` for HP, native action effects and recovery. Trigger rewards from confirmed releases, effective damage and actual shield breaks. Tag secondary hits so drain, procs and room rewards cannot feed themselves. Calculate drain from HP actually removed, capped by missing HP.
4. First implement one seeded route with the three job rewards above, two shared relics and two existing reward skill lines. Use the same route for all three jobs before expanding the pool. Check native slot restoration on abandonment, death and retry, including an active cast and a pending replacement.

For the first playtest, record time to first meaningful choice, time spent unable to act, effective healing, damage by source, unused rewards and the cause of defeat. Ask whether the player changed how they fought after a choice. If the same inputs still win every room, change the encounters or rewards before adding maps, more jobs or persistent progression.
