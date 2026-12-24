# The Epic of Alexander integration

2026-12-24 JST · Local practice, territory 887, Lv.80/i475

`TeaControlDuty` registers separate `P3.NA` and `P3.CN` entries. A bare P3 request cannot select a strategy. P1, P2 and P4 open the arena only. Retry recreates the scenario, party models and damage owner. TEA keeps a separate formation. No room protocol was added.

## Sources and assignments

The scenario and NAUR movement originate in AnoMech revision `dce4254e11c4f62765fde4707e661c323304b84` under AGPL-3.0. `I2TemporalStasis` and `P3AlexanderPrime` each select a separate CN controller. The controllers share mechanic state, actor geometry and combat settlement. The CN controllers have no NAUR fallback.

The CN references are [鱼子酱 P3](https://www.bilibili.com/video/BV1hT411R7RF/) for stasis, Inception and Judgment, and [二运](https://www.bilibili.com/video/BV1PU4y1C7rp/) for Wormhole. The reviewed material consists of preview frames. The assignments below describe the implementation. Exact waymarks, simultaneous crystal placement and the ordering of near-equal flame baits still need replay comparison.

| Window | CN assignments |
| --- | --- |
| Temporal Stasis | Short tether right, unmarked left. Supports north and DPS south. Long tethers split west for supports and east for DPS. Stack the penalties at Justice. |
| Tank swaps and Inception | MT takes the first invulnerability and ST the second. Cross the orb lines. Fill the heart-side crystal slots in deterministic role order. Face Prime as north for the three flame baits. |
| Heart and swords | Reset north to the golden heart. Tanks and the shared-sentence DPS go left. H1 north, H2 south, long-tether DPS west and ST east for the jump. |
| Wormhole | Odd numbers take Justice’s side. Four baits the jump and one directs the beam. Soak in pairs 56, 78, 12. Both tanks and the lower-priority-index marked DPS take south. Both healers and the other marked DPS take north. |
| Waves and Judgment | Kill Cruise Chaser first, then Justice and Prime. Tank AI attempts LB3 on the four-second cue if both tanks are delegated. A manual tank owns the input. The hit checks actual protection at resolution. |

### Inception recovery

2026-12-24 JST · Plasmaspheres acquire their marked players at 42.05 s. A missing holder on that frame no longer disables the chase for the rest of the mechanic. Every active sphere checks its original holder again until contact or expiry. If the displayed actor falls more than three ordinary movement intervals behind the simulated position, the movement owner resends its transform. This 2.28 y tolerance is a practice setting. Contact, speed, decay and the 55.1 s expiry still use the simulated position.

Both strategies can adjust the two delegated tanks to a manual Shared Sentence holder on the assigned wing before the 79.93 s snapshot. The holder must be inside 19 y, at least 15 y toward that wing and at least 31 y from the long-tether DPS. Both controllers retry a late golden-heart cue through the flight window. Prime retries a missed reveal while hidden before the stack and at Sacrament. A failed heart still hides the answer until Sacrament and retains the failure effects. Revealing the actor never reopens its damage window.

`TeaInceptionTests` simulates an interrupted glide, a dropped reveal and an off-centre manual stack. The local combat logs confirmed orb contacts and the stack recipients. They did not establish what the client drew.

## Combat and verification

`CombatJobSync.Level80Item475V1` selects the shared 21-job model and `equipment-80-i475-v1.json`. The table uses the CN 2026.11.25.0000.0000 data and synchronized unmelded gear. The same contract powers all five training layouts. Stasis holds personal timers while periodic events continue. `Tools/JobEngineBuild/tests/level80-sync.cjs` exercises the last Addersgall spend, recovery, Lucid ticks and isolation from standalone and higher levels.

**2026-12-24 JST.** `Tools/JobEngineBuild/tests/level80-buttons.cjs` compares the level-resolved actions of 21 jobs against their Lv.90 and Lv.100 buttons. The shared manual-input checks cover high-tier requests and native Chaos Thrust 88, including the delayed hit, status 118 and periodic damage. Territory 887 is sent before the first damage page so the ACT reader can pause the saved-party check during countdown when the parser agrees on the territory.

The opening occupies 24.8 seconds before the P3 clock. Target windows and confirmed damage govern add deaths and the Prime HP floor. The numerical run needs eight survivors with tank LB3 protection for Divine Judgment. The [community duty page](https://ffxiv.consolegameswiki.com/wiki/The_Epic_of_Alexander_(Ultimate)) and [Gamer Escape](https://ffxiv.gamerescape.com/wiki/The_Epic_of_Alexander_(Ultimate)) informed the HP estimates. The damage curve, J Waves, damage LB reference, summon delays and coordinates are simulator approximations. The shared damage LB reference still needs Lv.80 calibration.

`TeaPhaseTests` checks route assignments, rotations and failure paths. `TeaCombatTests` exercises owned combat, retry, manual LB3, medicine and empty entrances. `Training80Tests` and `CombatLevel80PolicyTests` exercise the job contract. Headless results do not establish in-client appearance, every possible roster or exact replay parity.

## Combined candidate evidence, 2026-12-24 JST

Revision `639336802017532190` includes both routes and TOP. `Builds/Tea-1224/lb1.trx` passed six eight-survivor runs across four rosters and two manual tank outcomes. `focus24.trx` passed 194 checks without skips, including 21 sustained job rotations. The healing suite passed 43 checks using the verified engine from revision `639336633668804275` as the comparison because the October batch-d fixture was absent. The original historical comparison remains unverified.
