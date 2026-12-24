# Product requirements for 1.0

2026-12-16 JST · Scope decisions for the CN practice client. These are requirements. See [current state](CURRENT-STATE.md) for implementation and evidence.

## 1. Manual play comes first

All 21 standard combat jobs must be playable manually, including jobs unavailable to AI teammates. Manual play must work with player AI off. A job needs usable inputs, correct targeting, cast completion and interruption, recasts, combo continuity and timely highlights. Confirm resources, procs, gauges, pets, status duration and actual effects on recipients. Damage, autos, healing, shields, mitigation and other effects must follow the selected level, equipment and job rules.

Training, Dragonsong and Eden share one combat system. For the same job, level, stats, state and valid target, the same input must produce equivalent results under equivalent conditions. Level sync, party effects, target availability and encounter timing can differ. A missing Dragoon gauge in training after it works in Eden calls for checking profile selection, initialization, state ownership, mirroring and reset. Do not create a second training gauge or per-duty job implementation.

## 2. Player AI and teammate AI

| Control mode | 1.0 scope |
| --- | --- |
| Player AI | Preserve supported jobs. Each player can opt in or out independently. Valid manual input takes priority and settles once. Additional job compatibility is deferred. |
| AI teammates | Keep tank and healer jobs fixed at their duty defaults. Offer only the DPS choices exposed by the console. These restrictions never limit the human player's manual job. |
| Formation | Use `推荐` as the label and explain the recommendation in job selection. Default eligible AI seats to the duty recommendation. Respect the human seat, locked seats and explicit saved choices. Use `Native/Shared/ControlProtocol/FormationRecommendation.cs` as the roster source. |
| AI bonuses (2026-12-23 JST) | Show independent damage and healing controls next to the party list. Default to +2% damage and +15% healing. Accept whole percentages from 0 to 100. Zero disables that adjustment. Apply the same settings to AI teammates and players during AI takeover, including manual inputs while delegated. A player with takeover off keeps normal values. |

## 3. Dragonsong and Eden

Prioritize stable continuous runs from P1 with each recommended party. Require sufficient sustained damage, survival, correct mechanics, target changes and timely healing and mitigation at impact. Carry earned resources and cooldowns across phases. Preserve burst for Eden P2.5 when P2 reaches its transition threshold. Retain prompt meteor targeting in Dragonsong P5. Use matched windows and landed hits to investigate job balance.

Direct phase entry is for practice and diagnosis. It need not guarantee a clear. Other formations and additional duty expansion are deferred. The current pass preserves completed recommendations and clear behavior without repeating full pulls.

Preserve encounter presentation and frame time, including Eden P2.5 named crystals, the frozen light-form boss, partial ice break, Gaia and time-slow effects, and P4–P5 cinematic, arena and music timing. [REMOVED] Eden post-clear movie row `3560`. Preserve the final defeat, victory music, completion and return.

### Interactive opening and retry (2026-12-18 JST)

After the player selects an encounter or specific entry, seat the party and wait for a manual pull. A wipe returns a full run to its original opening and a checkpoint run to the chosen checkpoint, even after the group has advanced. Keep the party and the room together. A surviving party can continue after an individual death. Training dummies remain immediately available.

**In-game panel, 2026-12-24 JST.** In the inn, offer a duty picker, entry with the current job, and separate Game Hall and multiplayer shortcuts. Keep the existing phase picker inside the arena. Leave detailed party and equipment settings on the desktop. Use client icons and clear feedback.

A missing optional shield or uncertain damage receipt must not freeze the entire encounter. Do not guess shield HP, synthesize success or repeat a disputed hit.

## 4. Multiplayer and identity

- **AI bonuses, 2026-12-23 JST.** The host sets the pair for everyone in the room. Display the values read-only to guests. A host save updates both the room and the host's personal settings. Joining, retrying and reconnecting preserve each guest's personal settings. The machine that owns the action applies the room values once.
- Each player's machine processes personal actions, job state, resources, gauges, movement and supported AI takeover. The host owns duty and phase selection, the common timeline, mechanics, boss state and final result validation. Reconcile once per action. Avoid duplicate simulation of guest rotations and visible teleporting. Check responsiveness under eight-player load.
- Sync lobby changes, countdown, combat information, personal instructions and results to guests, including late join and retry. Each client can use its own ACT and cactbot independently of the host overlay. Keep damage and elapsed time for the whole pull across phases and intermissions. Reset on a new pull.
- Use the chosen alias for multiplayer identity. Keep real character IDs, names and free-company tags out of displayed identities. Omit the `塔塔露` suffix on AI names.
- **Room shortcuts, 2026-12-24 JST.** [DEPRECATED] Requiring the desktop for all room actions. The practice panel can create or join a relay room, copy a six-character invitation on request, change the player's seat and leave. The host alone selects the room opening and brings the party into the arena. Keep advanced networking on the desktop and the legacy AnoMech room window hidden.
- Once all participants are seated, the host initiates the countdown. Guests follow its clock. Use the native game countdown text and audio without a black background. A retry must wait for a new host click.

## 5. Release scope

Prioritize manual combat, Dragonsong and Eden, multiplayer and performance. Additional console features may ship before 1.0. Preserve existing functionality while addressing confirmed gaps. [DEPRECATED] Treating every job in a ruleset or historical checklist as a required AI assignment. `Product/confirmed-requirements.json` remains an input to existing tools and a historical reference for earlier scope.
