# Dancing Mad (Ultimate) in Tataru Helper

2026-12-26 JST · Development integration for the CN client, territory 1363. Field acceptance is pending.

## Source and ownership

[阪鈴](https://space.bilibili.com/12090746/) created the ulab encounter, including the timeline, mechanic choices, assignments and CN party-finder routes. This integration uses [UmadLab 0.3.3.4 at a49561a](https://github.com/Lieng-ui/UmadLab/tree/a49561a1ff2f227448b627da1c3898cf6038049d/src/AnoMech/Scenarios/Umad) under AGPL-3.0-or-later. Both plugin archives include the license and a dated modification notice. The desktop duty and room selectors, in-game lobby and arena preparation view credit the author and link to the author's profile.

Only the encounter modules, required state, actions, IDs and CN replay data were imported. `P1Full` through `P5Full` schedule mechanics and movement against the supplied `SimWorld`. `UmadRun` owns one scenario lifetime. [REMOVED] The upstream plugin, room transport, chain controller, phase-local countdowns, forced kills, hotbar and cooldown snapshots, and separate settings windows have no role in this path. Existing isolated mechanic exercises keep their own entry points.

| Responsibility | Owner |
| --- | --- |
| Local and room selection | `UmadControlDuty`, `PracticeEntry.Umad`, `ProjectRoomDuty` keys `umad.full` and `umad.p2` through `umad.p5` |
| Countdown, early pull, restart | `PracticeOpening`, `PullCountdown`, `ScenarioSession` |
| Job state, manual input, auto-attacks, pets, healing and settlement | `CombatParty100` with `LiveCombatParty100`, `CombatJobActionPolicy`, the shared Lv.100 job models and `Level100Raid790V1` |
| Boss identity, phase gate, outgoing penalties and mechanic reactions | `UmadRun`, `UmadNumbers` and the current phase |
| Party movement and strategy | The author's full-phase AI through `AiManager`, with the existing navigation, forced movement and seat ownership rules |
| Rendering and replication | `SimWorld`, `EnemyCastHelpers`, the shared packet recorder, playback and room role snapshots |

The local character uses the equipped level 100 job. [REMOVED] The Eden i735 preset was accidentally inherited in the first package. Solo players, room participants and bots now use [the same i790 progression sets with i795 weapons](../../Combat/EQUIPMENT-SYNC.md#dancing-mad-practice-equipment-2026-12-26-jst), including after a job replacement. The live rotation uses the selected seat's job. Bots can prepare pets, paint canvases, choose a dance partner and precast eligible spells during a live countdown. A manual seat keeps control. The strategy uses the existing Big Box waymarks.

## Phase boundaries

All offsets below are seconds on the simulation clock. A checkpoint runs forward through P5. Only an opening pull from P1 can receive a full-duty result. Checkpoint gauge values are initial practice estimates. Continuous stage changes retain the existing gauge, party, active job state, buffs, cooldowns and pets.

| Stage | Progression | Practice HP |
| --- | --- | ---: |
| P1 | At 198.68 require less than 15% and record the statue puzzle result. Start P2 at 209.38. | 56,331,827 |
| P2 | At 172.80 require 1 HP and the recorded puzzle. Knockdown starts at 179.80. Switch music at 181.87 and begin the P3 introduction at 212.28. | 44,109,276 |
| P3 | Both originals become targetable 7.30 after the introduction. Resolve three Aetherlinks, hero/villain target restrictions, the tank LB and Black Hole. A surviving twin enrages after the first death. Both deaths lead to P4 after 4.46. | 37,552,669 each |
| P4 | At 132.57 require less than 25%. Start the P5 introduction at 133.57. | 42,678,194 |
| P5 | A continuous run has a 29.99 introduction. A direct start opens combat immediately. The original must die before the enrage check at combat time 219.96. | 56,943,803 |

The practice maxima interpret the HP entries in [Thaliak's timeline](https://thaliak.com/ultimates/umad/) as phase damage budgets. P1 and P4 need 47,882,053 and 32,008,646 damage respectively to cross their strict thresholds. P2 retains 1 HP after 44,109,275 damage. P3 splits 75,105,338 evenly across the originals. P5 uses the full final budget. The author's event timings remain in effect. These inferred maxima need confirmation from a full party log.

The shared automatic stop option can hold AI offense on confirmed threshold phases and uses the existing one-resume policy in P5. A delegated tank reserves the author's Limit Cut LB time and uses the normal three-bar action if available. The room's reserve toggle and manual control take precedence. No transition refills the gauge. Movement orders, callbacks, helper casts, objects, tethers and lingering mechanic statuses retire with their stage. An early twin kill retires the remaining mechanic schedule before the exit delay.

## Room consistency

The host alone schedules the fight, rolls mechanic assignments, evaluates hits and owns HP. `RoomLiveWindow` accompanies the existing pull, phase, generation and role frame. It carries the original boss handles and spawn revisions, preparation state, track origin, healing and LB windows and final defeat. `PeerUmadEncounter` checks the announced actor generation, base row and layout before selecting a target. Clones cannot become originals by sharing a base ID. The peer reads the same damage estimates for action choice. Its model owns only its local seat. A late frame from a retired pull cannot reopen an attack window or start a second victory cue.

## Evidence and limits

The routine per-target hits preserve the previous practice HP fractions approximately. The fitted HP ratio across the new roster is about 1.38 and estimates are rounded to 500. These inputs already account for target defense. Multi-hit totals and raw mechanic damage cannot be substituted for them. The provisional 1,590,000 melee LB3 scales the earlier 1,090,421 sample by the CN `ItemLevel` 795-to-735 strength and weapon-damage ratios (6050/4485 and 158/146), rounded to 10,000. This is a fixed practice estimate for this weapon tier. It does not model an observed retail LB formula.

Incoming damage, melee LB3, the 50% Accretion healing rate, White Hole petrification variant and duration, vulnerability multipliers and checkpoint LB amounts need combat-log calibration. The CN sheet identifies the status effects but does not publish every coefficient. A complete unprotected clear, every party composition, frame pacing, cue visibility and two-client convergence remain unverified. No installation, gameplay test or public release was part of this delivery.

Reference checks included [the author's source](https://github.com/Lieng-ui/UmadLab), [a P3 mechanic description](https://www.icy-veins.com/ffxiv/dancing-mad-ultimate-phase-3-guide), [the encounter guide](https://thaliak.com/ultimates/umad/) and [a CN clear recording](https://www.bilibili.com/video/BV1HWTM65EKH/) around 06:43–07:17. The recording illustrates the P2 floor and knockdown interval. See [presentation notes](../Presentation.md) for the shared clear behavior.
