# TOP party signs for CN practice

2026-12-26 JST · Progression and phase openings share the mechanic assignments for movement and signs. [REMOVED] Requiring delegated movement to schedule signs in these duties. The room host selects the saved P5 preset and owns the marks even with an all-human party. The December 19 comparison records the provenance of the two user-selected Delta signs. Additional icons are local practice conventions. Live display and room behavior still need verification.

## Scope and authority

In this plan, 科技 means assigning party signs to simulated seats. It is distinct from arena waymarks, encounter lock-ons and automatic movement. The local scenario in solo practice or the host scenario in a room owns each mechanic roll, including its targets and the ordered assignment. Each NPC, local AI and displayed sign must consume the same assignment. A peer never makes another draw. Signs never grant statuses, change targets or settle hits.

The 2026-12-19 local [manual marker candidate](../DEVELOPMENT-HANDOFF.md#manual-practice-markers-2026-12-19-jst) adds requests for players operating the native controls. Automatic TOP assignments continue through `AiManager.Automarker` and the same party sign owner. They require no TOP-specific room message or external trigger. A manual second press toggles a sign. A scheduled assignment sets it. Keep both within the simulated stay.

## Confirmed practice choices

On 2026-12-19 JST the project owner selected **fixed monitors** for the automated P3 strategy. The holder and non-holder rankings remain separate. Fixed refers to the formation. It does not establish how another tool numbers players or whether it uses position or role priority.

2026-12-23 JST · The owner requested both the original route and 莫灵喵 with 莫古力无脑塔. The local panel selects the entire P5 formation and sign table together before countdown. The [CN status rows](CN-SHEETS.md) for Near and Distant are 3442 and 3443. Both routes follow the holders irrespective of role priority. The [fixture](marker-fixtures.json) separates the two original reversed-priority examples from the complete presets.

[DEPRECATED] The two-sign Delta implementation has been replaced. [TopP5DeltaScenario](../../Native/Runtime/AnoMech/Scenarios/Top/P5Delta/TopP5DeltaScenario.cs) applies the statuses before the strategy reads the living holders. MainTank is a valid zero-valued role. Missing, duplicate or overlapping holders yield an empty assignment. The original standalone Delta exercise keeps its previous behavior.

| Local mechanic | Assignment |
| --- | --- |
| P1 Program Loop | Each round assigns Attack1–2 to towers and Ignore1–2 to tethers in Moogle priority. |
| P1 Pantokrator | Each round assigns Attack1–2 to cannon holders and Ignore1–2 to missile holders. |
| P2 Party Synergy | Queue in Moogle priority. Read each resolved row from top to bottom. West takes Circle, Cross, Triangle and Square. East takes Attack1–4. |
| P2 Limitless Synergy | Attack1–3 identify the three actual meteor targets in Moogle priority. |
| P3 intermission | Attack1–4 spread. Bind1–2 stack with matching Ignore1–2 partners. Each subset follows Moogle priority. |
| P3 fixed monitors (2026-12-26 JST) | Bind2 and Bind3 stay west and aim north and south. Attack2 and Attack3 stay on the east radius. Bind1 and Attack1, 4 and 5 change sides with the boss screen. The same plan supplies signs, positions and facing instructions. |
| P4 Wave Cannon | Bind1 marks the west stack and Bind2 the east stack after the round's position adjustment. |
| Standard, Delta | Ignore1 is Near and Ignore2 is Distant. Bind1–2 identify the other pair. Attack1–2 identify the Near jumps and Attack3–4 the Distant jumps after the position swap. |
| Standard, Sigma and each Omega pass | Triangle is Near and Cross is Distant. Bind1–2 identify the baits. Attack2–3 identify the Near jumps and Attack1 and Attack4 the Distant jumps. Recompute for the next pass. |
| 莫灵喵, Delta | Bind1 is Distant and Bind2 is Near at 10.2 s. At 43.6 s the two Distant jumps get Attack1–2 and the Near jumps get Attack3–4. The other two seats stay unsigned. The six assignments clear at 56.9 s. |
| 莫灵喵, Sigma spread | After the six targets appear, read clockwise from NNE facing M. The signs are Attack4, Attack3, Attack2, Attack1, Bind1, Bind2, Bind3 and Circle. Circle denotes the fourth bind position. The same assignment determines the knockback and the towers. |
| 莫灵喵, Sigma after towers and both Omega passes | Bind1 is Distant and Bind2 is Near. Ignore1–2 bait hands, monitors or tethers respectively. Attack3 then Attack4 take the Near jumps. Distant goes to Attack1 then Attack2 in Sigma and Attack2 then Attack1 in both Omega passes. The actual distance decides jump order. The assignments change at 43.9 s in Sigma and 28 and 47 s in Omega. |

### P5 movement timing

2026-12-24 JST · Both formation presets use the following segment clocks in progression and the corresponding duty openings. The original standalone exercises retain their own timing. Signs, tether thresholds, attack geometry and manual control are unchanged.

- **Delta** · After Swivel Cannon reveals its side, the first local pair starts moving at 43.85 s and waits about 12–13 yalms apart. The crossing member takes the last step at 48.35 s, after the monitor and Pile Pitch stacks expire. The second pair closes at 61 s after the world jumps. [DEPRECATED] The first pair used to wait until 50 s to start crossing.
- **Sigma** · The rotation cue appears at 47.88 s. The lane call and movement start at 48.2 s. Hold the lane through the first rotating shot at 58.59 s. The legs adjustment starts at 58.8 s and aims to finish by 60.5 s. Each member leaves for the 67 s Hello World positions according to travel distance. [DEPRECATED] Forcing a simultaneous departure at 62 s put short routes into the final shots.
- **Omega** · The first safe spot is assigned at 18.5 s with a 22.8 s arrival deadline. A cast may finish within the available travel budget. The second move starts after the first attack, at 24.7 s in numerical play or 24 s in the mechanics simulation. The two transfer assignments still follow the monitor and Blaster cues.

2026-12-23 JST · [Position and transfer tests](../../Native/Runtime/tests/AnoMech.Tests/Scenarios/Top/P5/TopMlmTests.cs) check the actual closest and farthest recipients. The Delta snapshot preserves an automated holder's facing. The two Omega transfers use precise arrival positions to keep Attack4 from taking the first Near jump.

These assignments use `SimParty.TryMarkUnassigned` and `ClearOwnedMarks`. An existing manual icon or occupied seat takes precedence. The assignment owner clears only its remaining icons at resolution or teardown. An icon cannot transfer a world status or force a jump.

## Moogle's published convention

The [original author's revised sheet](https://www.bilibili.com/opus/800287973844189204) and its [full diagram](https://album.biliimg.com/bfs/new_dyn/0013942d7a02b0c2fa16fb81e1b5f58e76006846.jpg) distinguish real party signs from labels printed on a diagram. The table records the author's directions. **It does not identify a specific automatic-marking tool.** For positions see the [formation notes](STRATEGY-CN.md). In runtime terms 攻击 means Attack, 锁链 means Bind and 禁止 means Ignore.

| Window | Who receives which signs in the sheet | What remains open |
| --- | --- | --- |
| P1 and P2 | The sheet describes priority, missile pairs and the original encounter symbols. | An automatic helper can add signs. The sheet establishes no single helper table for these windows. |
| P2.5 transition | Spread → Attack1–4. Stack → Bind1–2. No effect → Ignore1–2. Equal numbers pair the stack holder with an unmarked partner. | Confirm the ordering rule inside each subset. |
| P3 monitors | Three holders and five others are independently ranked in a vertical line from 4 toward 3. The author explicitly describes the Bind1–3 and Attack1–5 pictures as explanatory labels. | A helper that actually shows those icons is a separate presentation choice. Fixed and mirrored layouts use different destinations. |
| Delta · 一传 | The published diagram uses tether, fist, shield, monitor and world cues. | No automatic sign table is specified here. |
| Sigma · 二传 | A player with only one Dynamis stack and no world role takes an Attack number. A free player uses Ignore. Attack1–3 start at F, Attack4 opposite, and Attack5 fills a free position if present. World roles are identified by their status. | The sheet does not fully resolve every possible overlap of zero-stack and world seats or an extra eligible Attack candidate. Do not invent Attack6 behavior. |
| Omega · 三传 | The First in Line pair stays unsigned. Other one-stack seats, including Second in Line, take Attack. A two-stack seat with Second in Line takes Ignore. Other two-stack seats take Bind. | Select two monitor baits in the order Ignore1, Ignore2, Bind1, Bind2, Bind3. Higher takes left. Unused Bind seats fill open bait positions. Four Bind candidates are possible with only three Bind icons. |
| Omega · 四传 | The Second in Line world pair stays unsigned. Three-stack seats use Ignore1–2 for the two tethers. Remaining two-stack seats take Attack1–4. | Re-evaluate after 三传. Both world statuses and their corresponding line order must match the occurrence. |

On 三传, when both first-world players have one stack and neither second-world player has two, all four doubles are Bind candidates. The [CN manual discussion](https://ff14.17173.com/content/06272025/165039796.shtml) explicitly acknowledges this. Rank all four seats internally. The missing fourth icon cannot remove a seat from assignment, create a new icon or authorize a reroll. Verify the chosen helper's fallback before presenting that case as a CN default. Self-mark numbers can also depend on the order players acted. A deterministic role sort for an automatic preset is a separate choice.

Two small enumerations show where the sheet needs a fallback. These count distinct membership combinations, ignoring the order of Near and Distant. They make no assumption about in-game probabilities.

- With six single-stack players and two empty players, the 28 possible Sigma world pairs contain zero, one or two empty seats in 15, 12 and 1 cases respectively. That leaves four, five or **six** single-stack candidates outside the worlds. The last case is the specific unresolved manual numbering path.
- With four fixed doubles, choosing the first two world holders and then two different second holders gives 420 cases. Exactly zero, one or two second-pair doubles must take monitors in 90, 240 and 90 cases respectively. All 420 have at least two eligible doubles outside the first pair. Six cases have four ordinary Bind candidates. Check these six together with the translated and mirrored formations.

## Named automatic presets

The [Lemegeton TOP source](https://github.com/paissaheavyindustries/Lemegeton/blob/f20fb7fb6905b0c9a5a8ae03ec4a02b4f661a053/Lemegeton/Content/UltOmegaProtocol.cs) is pinned to a reviewed revision. These are its built-in role mappings, independently verified from the preset definitions. Availability in a public tool does not establish use by a CN pickup group. Its [sign aliases](https://github.com/paissaheavyindustries/Lemegeton/blob/f20fb7fb6905b0c9a5a8ae03ec4a02b4f661a053/Lemegeton/Core/State.cs#L1773-L1778) equate `Plus` and `Cross`. Its [coordinate priority](https://github.com/paissaheavyindustries/Lemegeton/blob/f20fb7fb6905b0c9a5a8ae03ec4a02b4f661a053/Lemegeton/Core/AutomarkerPrio.cs#L273-L285) uses increasing X for `CongaX` and increasing Z for `CongaY` unless reversed. A player out of line can therefore receive a different rank from a fixed seat sort.

| Built-in selection | Observed mapping |
| --- | --- |
| [Program Loop](https://github.com/paissaheavyindustries/Lemegeton/blob/f20fb7fb6905b0c9a5a8ae03ec4a02b4f661a053/Lemegeton/Content/UltOmegaProtocol.cs#L277-L280) and [Pantokrator](https://github.com/paissaheavyindustries/Lemegeton/blob/f20fb7fb6905b0c9a5a8ae03ec4a02b4f661a053/Lemegeton/Content/UltOmegaProtocol.cs#L459-L462) | Attack1–2 identify towers or beams. Ignore1–2 identify tethers or missiles respectively. |
| [Party Synergy](https://github.com/paissaheavyindustries/Lemegeton/blob/f20fb7fb6905b0c9a5a8ae03ec4a02b4f661a053/Lemegeton/Content/UltOmegaProtocol.cs#L819-L865) | Left symbols use Plus, Square, Circle and Triangle. Reading those same symbols in that order on the right, `BPOG - GPOB` uses Attack4, 2, 3, 1. `BPOG - GOPB` uses Attack4, 3, 2, 1. `BPOG - BPOG` uses Attack1, 2, 3, 4. These names and default party-list priority do not define MGL row order. |
| [Transition](https://github.com/paissaheavyindustries/Lemegeton/blob/f20fb7fb6905b0c9a5a8ae03ec4a02b4f661a053/Lemegeton/Content/UltOmegaProtocol.cs#L998-L1071) and [monitors](https://github.com/paissaheavyindustries/Lemegeton/blob/f20fb7fb6905b0c9a5a8ae03ec4a02b4f661a053/Lemegeton/Content/UltOmegaProtocol.cs#L1126-L1187) | Transition uses `CongaX` and the same three icon families as the published transition. Monitors use `CongaY`, Bind1–3 on holders, Attack1–5 on the rest. Matching icon families alone do not verify seat order or facing. |
| [Delta](https://github.com/paissaheavyindustries/Lemegeton/blob/f20fb7fb6905b0c9a5a8ae03ec4a02b4f661a053/Lemegeton/Content/UltOmegaProtocol.cs#L1369-L1379) | LPDU uses Triangle for Near and Plus for Distant. ElementalDC uses Ignore1 for Near and Ignore2 for Distant. |
| [Sigma](https://github.com/paissaheavyindustries/Lemegeton/blob/f20fb7fb6905b0c9a5a8ae03ec4a02b4f661a053/Lemegeton/Content/UltOmegaProtocol.cs#L1451-L1475) | LPDU uses Bind1–2 for arms, Triangle/Plus for Near/Distant, Attack1/4 for the far/close Distant baits and Attack2/3 for the Near baits. ElementalDC uses Attack1–2, Ignore1/2, Attack3/Bind1 and Bind2/3 respectively. |
| [Omega LPDU](https://github.com/paissaheavyindustries/Lemegeton/blob/f20fb7fb6905b0c9a5a8ae03ec4a02b4f661a053/Lemegeton/Content/UltOmegaProtocol.cs#L1664-L1684) | Bind1–2 for the monitor pair, Triangle/Plus for Near/Distant, Attack1–4 for baits. The [second assignment](https://github.com/paissaheavyindustries/Lemegeton/blob/f20fb7fb6905b0c9a5a8ae03ec4a02b4f661a053/Lemegeton/Content/UltOmegaProtocol.cs#L1783-L1806) reuses the two Bind slots for the projected three-stack pair. |

The [Souma repository](https://github.com/Souma-Sumire/raidboss-user-js-public/tree/6b5fd4978eca9c1838e458daa0c22ac6072c927e/raidboss) also publishes a TOP entry, `绝 - 欧米茄.o.js`. The reviewed file is obfuscated. Its listing establishes that an entry exists. Its preset, priority, client behavior and equivalence to MGL remain unverified. No third-party script was executed or added to the project. A preset name with version or an anonymized example of both P3 and P5 signs would identify the intended automatic convention.

## Existing implementation

| Existing source | Observed behavior |
| --- | --- |
| [Sigma AI](../../Native/Runtime/AnoMech/Scenarios/Top/P5Sigma/TopP5SigmaAi.cs) | The standalone Standard strategy schedules one map at 43.5 s. The two hand baits receive Bind1 and Bind2, four ordered jump recipients get Attack1–4, and the two world holders get Triangle and Cross in list order. |
| [Omega AI](../../Native/Runtime/AnoMech/Scenarios/Top/P5Omega/TopP5OmegaAi.cs) | Two maps at 28 s and 47 s use Triangle, Cross, Bind1–2 and Attack1–4. The second consumes the scenario's late HelloWorld2 list. These are relative standalone times and do not establish the CN icon convention. |
| [Delta AI](../../Native/Runtime/AnoMech/Scenarios/Top/P5Delta/TopP5DeltaAi.cs) | In the continuous strategy, `MarkWorlds` reads 3442 and 3443 at 10.2 s, assigns Ignore1 and Ignore2 and clears those signs at 56.9 s. [DEPRECATED] The earlier description of unmarked Delta applies only to the standalone exercise. |
| [AiManager.Automarker](../../Native/Runtime/AnoMech/Core/Game/Ai/AiManager.cs) | The scheduled callback clears signs, obtains the map and marks present, living simulated members. Missing inputs must never trigger a reroll or a replacement target. |
| [SimParty](../../Native/Runtime/AnoMech/Core/SimObjects/SimParty.cs), [ActorControl](../../Native/Runtime/AnoMech/Core/Game/ActorControl.cs), [Sign](../../Native/Runtime/AnoMech/Core/Native/Interfaces/Sign.cs) | The party projects a sign onto the simulated target. EndRun and Despawn clear signs. The existing enum has 17 entries, including only three Bind signs and two Ignore signs. Attack6–8 do not immediately follow Attack5 in the enum. |

### Resolution and replay boundaries

- [Sigma state](../../Native/Runtime/AnoMech/Scenarios/Top/P5Sigma/TopP5SigmaState.cs) chooses two hand baits among six one-stack seats after excluding both world holders. The four remaining seats have a separate order. [Sigma scenario](../../Native/Runtime/AnoMech/Scenarios/Top/P5Sigma/TopP5SigmaScenario.cs) identifies world index 0 as Near and 1 as Distant. The AI interleaves hands with jumps for movement. Its icon mapping still numbers the four jumps in their own order.
- [Omega state](../../Native/Runtime/AnoMech/Scenarios/Top/P5Omega/TopP5OmegaState.cs) excludes the first pair from monitors, reserves second-pair doubles first and fills from eligible doubles. [Omega scenario](../../Native/Runtime/AnoMech/Scenarios/Top/P5Omega/TopP5OmegaScenario.cs) resolves `HelloWorld2` at 46 s in the standalone exercise. It excludes the second pair and sorts the remaining six into three-stack and free groups, shuffles and borrows across groups if the split differs from 2+4. That last behavior is a practice fallback. It cannot establish a successful continuous transfer. The second AI map is empty if its data is still missing.
- [SimParty](../../Native/Runtime/AnoMech/Core/SimObjects/SimParty.cs) → [ActorControl](../../Native/Runtime/AnoMech/Core/Game/ActorControl.cs) → [PacketRules](../../Native/Runtime/AnoMech/Multiplayer/PacketRules.cs) uses target control `0x1F6`, `EachOwnPlayer` and actor argument 1. [PacketRecorder](../../Native/Runtime/AnoMech/Multiplayer/PacketRecorder.cs) and [PacketReplay](../../Native/Runtime/AnoMech/Multiplayer/PacketReplay.cs) carry and remap the simulated target. The receiver expects four arguments and a valid sign ID. Attack6, 7 and 8 map to 14, 15 and 16. Never compute the sign by incrementing Attack5. A clear must remain a clear when target mappings are missing.
- The [debug replay](../../Native/Runtime/AnoMech/Multiplayer/MultiplayerManager.DebugReplay.cs) can receive the later ordered role list. This is separate from ordinary peer presentation. Use a single sign producer for the occurrence and retain the existing control-target path. On replacement, clear the old set, validate new members and skip unavailable actors without reassigning their role. Test that stale updates cannot overwrite a later occurrence or a new pull.

## Other strategy examples

The [CN upper-half guide notes](https://www.bilibili.com/opus/797334393569935413) give the commonly used order H1, MT, ST, D1, D2, D3, D4, H2. Use an explicit role mapping in the scenario. A job ID, a character name, a party index or the order in which network events arrived cannot substitute for this list.

The [MLM Delta viewpoints](https://www.bilibili.com/video/BV1z14y127iF/) show attack, bind and free positions. The [manual Sigma example](https://ff14.17173.com/content/06202025/155228884.shtml) and [manual Omega example](https://ff14.17173.com/content/06272025/165039796.shtml) describe alternative self-marking conventions. Neither is proof of an automatic Moguri icon table. Never merge examples from these variants silently.

The [synthetic fixtures](marker-fixtures.json) separate the MGL formation, sample self-mark numbering, a named helper, local Standard projections and proposed failure checks. The sample input order is deliberate. It does not establish which automatic preset a player uses or predict real network timing.

## Initial acceptance criteria

- Keep the standard standalone scenarios and existing mechanics-only mode intact. Compare the same authorized scenario assignment with signs shown and hidden. Movement choices, HP, deaths, statuses, cooldowns, RNG and clear conditions must agree.
- Exercise a repeated event, missing late assignment, KO, restart, wipe and zone exit. No duplicate assignment, stale sign, invented target or carryover into the next pull is allowed.
- Verify that a host and guest looking at different local party orders see the same sign on the same simulated seat. Record the scenario, phase, occurrence, role and sign only. Keep actor names and private identifiers out of diagnostics.
