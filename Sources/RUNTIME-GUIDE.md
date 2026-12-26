# Runtime reference

2026-12-17 JST · Extracted from [runtime instructions](../Native/Runtime/AGENTS.md) for on-demand use. Project and test paths are relative to `Native/Runtime/`; plugin subpaths start at `AnoMech/`. Read only the relevant section.

## Build and tests

Use the [build reference](../README.md) and [verification stages](ACTIVE-DEVELOPMENT-PLAN.md). The plugin runs inside the game through Dalamud. Use focused headless checks for logic and client evidence for visible or audible behavior.

- NUnit suites: `tests/AnoMech.Tests` and `tests/AnoMech.Relay.Tests`.
- Scenarios run headless against fakes (`ScenarioCatalogTests`: every strat, random seeds, no
  deaths). `IGameData` in tests (`DataminingGameData`) reads real sheets from
  xivapi/ffxiv-datamining CSVs downloaded into `obj/datamining/<commit>/`; bump `DataminingCommit`
  in `AnoMech.Tests.csproj` for a newer patch only when updating that fixture, and add a sheet to `DataminingSheet` when `IGameData`
  starts reading it.
- Layout: one test file per concept tested, placed in the directory that mirrors the production
  code it covers (`AnoMech.Relay/Server/` → `tests/AnoMech.Relay.Tests/Server/`).
  Fakes of a production interface go in a `Fakes/` folder beside that interface's package
  (`AnoMech/Core/Native/Interfaces/` → `tests/AnoMech.Tests/Core/Native/Fakes/`);

## Architecture

- **Projects.** `AnoMech/` (the plugin), `AnoMech.Relay/` (multiplayer relay library: wire format
  in `Network/`, server in `Server/`), `AnoMech.Relay.Host/` (standalone relay exe + Dockerfile).
- **Frame loop.** `Plugin.OnFrameworkUpdate` → `Natives.Tick` (first, so the zone guard runs even
  when `Game.Tick` is paused or throws) → `RunController.Tick` → `Game.Tick` (`Core/Game/Game.cs`)
  → `Multiplayer.Tick`. `Game.Tick` ticks the `InstanceSession` and checks for falls, then, unless
  paused, ticks `EventScheduler` → `SimWorld.Tick` (map, party + `PartyHud` refresh, children, then
  `EnemyList`) → `ScenarioSession`. All on the Framework thread. `EventTimeScale` scales all three
  of those ticks, so sim-side cast, status and movement timers speed up with it; only the client's
  own animation runs at real time.
- **`Core/SimObjects/`** — in-world entities (`SimWorld` root, `SimCharacter` / `SimEnemy` /
  `SimParty`, `SimCast`, `SimStatus`, `SimTether`, …). Read the rules in the header of
  `ISimObject.cs` before adding a type: spawn through the parent's API (`SimWorld.SpawnEnemy`,
  `SeatParty`, `Tether`, …), never `new` from outside; helpers live in `Core/`, not here.
- **`Core/Game/`, `Core/Map/`, `Core/EnemyActions/`, `Core/UserActions/`** — orchestration (`Game`,
  `EventScheduler`, `Movement`, party creation, AI), arena/map state, boss action definitions, and
  client-side resolution of the player's own actions.
- **`Core/Native/`** — everything that touches the game client. `Interfaces/` is the game boundary
  and the only part of Native that sim code (`Core/SimObjects`, `Core/Game`, `Core/Map`,
  `Scenarios`) may name. Sim code reaches the game through the static `Natives` locator (Plugin
  installs implementations, tests install fakes via `FakeGame.Install`) and per-object proxies
  (`IBattleCharaProxy`, `IEventObjectProxy`). Implementations hold no sim logic. Plugin glue
  (`Plugin.cs`, `RunController.cs`), Windows, Multiplayer and UserActions handlers may use
  `Implementations/` directly. Where Dalamud already
  has a service interface (`IFramework`, `IChatGui`, …), call `Plugin.<Service>` and stand it in via
  `tests/AnoMech.Tests/Support/DalamudServices.cs`; `IGameData` is the exception, because Lumina
  rows can't be built without game files.
- **Native interop** walks `FFXIVClientStructs` types directly.

## Scenarios

- **Purpose.** Preserve the timing, positioning, hitboxes and cues needed for practice. Full duties also require combat, audiovisual presentation, frame-time performance and continuous completion. Follow the [shared encounter contract](ACTIVE-DEVELOPMENT-PLAN.md#shared-encounter-core-and-acceptance).
- **Job ownership.** Training and duties bind shared job rules to their level, actor, targets and clock. Keep one action and gauge owner per player. Never add a separate training rotation, gauge or numerical engine.

- **Keep it simple.** A scenario should read as a plain description of the fight. Logic that more
  than one scenario needs belongs in `Core/`, built once and reused, not copied between scenarios
  or hidden in a family's helper class.
- **Structure.** `IZone` (territory, origin, waymarks) ← `IPhase` (weather, BGM) ← `IScenario`.
  Each scenario points up at its phase, and `ScenarioCatalog` builds the menu tree from that. Register new
  scenarios in `ScenarioCatalog`. A family folder (`Scenarios/Top/`) holds `<Family>Zone.cs`,
  `<Family>Constants.cs` (IDs) and `<Family>Actions.cs` (`EnemyAction` definitions). Each scenario
  folder holds `*Scenario` (timeline, spawns, casts), `*Ai` (party strats), `*State` (per-run
  rolls) and `*StateOverrides` + `*SettingsWindow` (user-forced rolls).
- **Strats live only in `*Ai`.** `*Scenario` and `*State` describe what the fight does, the same
  for every strat, and never branch on which strat is selected. The one allowed exception is a
  simplification that depends on the strat, e.g. skipping something the selected strat makes
  irrelevant.
- **Timeline.** Prefer `world.Events.Add` with an absolute time literal from scenario start, kept in
  ascending order, so the scenario reads as the fight's timeline. Avoid offset arithmetic and
  scheduling from inside handlers by default; exceptions are fine where they make the scenario
  simpler.
- **Boss attacks** are `EnemyAction`s. Take cast times and AoE shapes from the Action sheet rather
  than hardcoding them. Use literal coordinates for spawns and moves unless a position really
  changes from run to run.
- **Sim events** reach the running scenario through its `IWorldEventListener` hooks
  (`OnActionResolved`, `OnStatusAdded`, `OnStatusLost`, `OnTetherEnded`). They are for what retail
  itself does when that happens: a debuff that detonates as it runs out or on its holder's death, a
  tether that snaps, an NPC that breaks when hit, a tower punished when left unsoaked. The timeline
  stays in `Events.Add`, and what an action does to its own targets stays in its `EnemyAction`
  effects. A reaction several scenarios share is a helper each one calls from its hook
  (`HelloWorldFailures`, `Lightsteeped`, `Towers.ResolveTower`). Scheduling the follow-up from a hook
  is fine, and beats storing a cast's result for a later timeline step. Add a new event type only
  when a scenario can't be written cleanly without it.
- **Debuff that goes off when it runs out:** drive it from `OnStatusLost` only when something can
  remove, cleanse or pass the debuff, or when its holder's death changes what happens. A plain
  countdown nothing interacts with stays a timeline step at its expiry time.
- **Avoid scenario state.** Every field a scenario fills mid-run is something to reset, keep in
  sync and reason about. Read what the event already carries instead (a tether's `TetherId`, a
  status's `Stacks`, a resolve's `Origin` and `Hits`), and pass values through the closure of a
  scheduled follow-up. Keep a field only when the fight genuinely needs memory across steps that
  no event can carry.
- **Randomness** for mechanics comes only from `world.Rng`, rolled into `*State`, so a seed reproduces a run.
  Preserve existing death-free `ScenarioCatalogTests` checks for catalog strategies. This coverage does not expand the console roster or require all-job AI.

## Multiplayer

- Keep room transport, routing and reconciliation in `Multiplayer/`. Minimize host and peer branches in Core and Scenarios. Keep remote objects such as `SimNetworkPuppet` and `RemoteMotion` small.
- The 1.0 target assigns personal combat, resources, movement and supported player AI to the seat owner. The host coordinates the common timeline, mechanics and boss state and validates results. Avoid running guest rotations twice. Check which side still owns each path before changing it.
- Route shared presentation through `Natives` proxies with deterministic spawn IDs. Rebuild or route self-only effects, statuses, knockback, gauges, LB, party HUD and enemy lists per client.
- Separate zone-in from start. The host starts after everyone enters. Send poses from each owner, interpolate remote motion and apply forced movement on the owning client.
- **LAN encounter progress, 2026-12-25 JST.** The host sends a numbered `ClockHeld` change when a missing party slot stops or resumes the encounter. Keep network and seat recovery running during the hold. Clear it on teardown. If a host attack shortens the countdown, send the revised deadline on the next link tick. Exclude the movement prediction lead from the guest's displayed time. For a delayed enemy cast, subtract the age of the ordered host batch and any subsequent local wait once. An expired cast must not start a bar or delay the following hit.
- **Eden phase display, 2026-12-25 JST.** A guest reads the accepted combat phase from `EdenPlan` for the current run. `RoomPhase` can also hold a transition cue. Keep `StartingPhase` for the retry. [REMOVED] Reading the idle guest scenario as the current combat phase. The [room progress checks](../Native/Runtime/tests/AnoMech.Tests/Multiplayer/RoomProgressTests.cs) disconnect a guest during the P1 handoff, check the P2 boss after reconnect and retry from P1.
- **Regression coverage, 2026-12-25 JST.** The [encounter core selection](../Tools/encounter-validation/test-encounter-core.ps1) includes room clock and scene recovery, delayed casts, Eden reconnect and retry, host-only pulls and the Dragonsong mechanics-only phase sequence. The LAN tests use local sockets and simulated game objects. Verify native rendering and real network conditions separately.
- **Paired captures, 2026-12-25 JST.** Run [compare-room-progress.ps1](../Tools/encounter-validation/compare-room-progress.ps1) with `-Path` pointing to the finished `observations.jsonl` from a paired client run. Each line carries `ms`, `host`, `guest` and optionally `readSpan`. The summary counts one-sided starts and resets separately, compares complete parties by role and records the first, last and longest run of mismatches. Times are relative to the first observation with either client running. Compare the raw elapsed difference with the read span and snapshot cadence before diagnosing clock drift. Review missing samples and incomplete parties separately. A capture without paired running observations cannot establish combat agreement.
- **LAN target signs, 2026-12-25 JST.** Some local marker changes bypass the indexed hotbar and marker window callbacks. Read the 17 native target slots during the room stay and baseline them on each new pull. Submit changed assignments and clears through the existing host sign handler. Compare against the local target of the replayed sign so a received edit cannot toggle itself off. A clear names its previous target and an enemy edit must match the current spawn generation. Keep field waymarks on their existing input path. See [room marker checks](../Native/Runtime/tests/AnoMech.Tests/Multiplayer/PracticeMarkerRoomTests.cs).
- Clear spawned objects and restore local overrides on run end, disconnect and host departure.
