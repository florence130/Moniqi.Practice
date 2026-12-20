# Moniqi Architecture, Module Boundaries & Developer Onboarding Guide

2026-12-20 JST · Documented desktop release notifications and the boundary between public announcements and installation. Use [current state](CURRENT-STATE.md) for open issues and [product requirements](PRODUCT-REQUIREMENTS.md) for 1.0 scope. Historical implementation details below are useful for tracing a path. Verify the active owner in the selected build.

### Dragonsong incident follow-up (2026-12-20 JST)

- The desktop target editor passes sparse assignments through `DragonsongTargeting` to the scenario's seeded plan. Coupled rows are resolved together. Proximity, enmity and tower occupancy remain live checks. See [Dragonsong incident details](DSR-REBUILD.md#latest-incident-corrections-2026-12-20-jst) for the strategy and evidence limits.
- The actual-equipment guard distinguishes player identity, class, sync, maximum vitals and consumable failures. A previously observed local medicine countdown may cross zero one native frame before the model tick. The check preserves the source, parameter, grant revision and native slot. Practice protection keeps explicitly requested mechanic knockbacks and formation teleports while blocking ordinary pushes.
- P2/P5 Thordan attacks use the sheet's cone. P3 Nidhogg uses the sheet's line and starts the opening formation from Final Chorus. P5 uses Zi Yan's horizontal queue, confirms Chain Lightning before its delayed mark, and replaces a fire bait only after death.
- P6 Wroth Flames shares each `ActionResolved` origin with its residual pool. Only a confirmed release creates a pool. The opening pair may overlap. Ground visibility and harmful contact have independent deadlines. A bleed tick checks the original life and status revision. Paladin defaults to the outside ST for both Hallowed Plume sets with Warrior MT. A single glowing mouth instead sends the other dragon's tank outside for Wyrmsbreath. The incoming P7 tank uses Provoke. If Rampart is still recharging after the transition, the off-tank uses an available heavy cooldown.
- P7 captures facing once per mechanic, resumes tracking current first enmity at the observed turn window and keeps the helpers fixed to their cast headings. The Mogu route uses the rear Exaflare origin and 3/3/2 groups for all three Akh Morn sets. Trinity uses two enmity ranks and proximity. Ice and Flames retain their self-targeted effect on a full dodge. Gigaflare uses staggered omen delays on simultaneous helper casts.
- **Peer motion, 2026-12-20 JST.** `ModelSync` emits a zero-speed `ActorMove` without motion flags for an in-place turn. After the peer model loads, `PacketReplay` preserves that packet when the actor is already at the endpoint. A completed displacement still uses `ActorSetPos`. A newer placement cancels pending motion. The P7 opening exercises the turn through the normal host and peer streams.
- Headless CN checks on framework `15.0.4.2` covered all four initial Mortal Vow targets from P6 descent through P7 210s. The fixture defeats both dragons by script at P6 161s and preserves the party's resources and cooldowns. The first tower assigns Aquaveil using the Paladin's available Oath after reserving Holy Sheltron. All four runs confirmed eight survivors, seven Provoke actions and sixteen Trinity baits. Native visual timing and intermittent client shutdowns remain live verification items.

---

## 1. System Topology & Frame Execution Lifecycle

### 1.1 Multi-Process Topology

```mermaid
flowchart TB
    subgraph Desktop["Desktop Process: MoniqiConsole.exe (Tools/PracticeConsole, .NET 4.8 WPF)"]
        UI["ConsoleWindow + Formation + Last Run + Message Center"]
        News["GitHubReleaseNews / UpdateInbox"]
        Installer["EnvironmentInstaller / PracticeUpdates"]
        Act["ActOverlays (ACT / Cactbot WS & Timeline Adapter)"]
        Client["ControlClient + ControlFraming + ControlContract\n(Native/Shared/ControlProtocol)"]
        UI --> Client
        UI --> Installer
        UI --> News
        UI --> Act
    end

    subgraph CLI["Automation CLI: ControlBridgeCli (.NET 10)"]
        CliApp["Program.cs / Verify-EncounterFieldRun.ps1"]
    end

    Pipe[["Named Pipe: \\.\pipe\Moniqi.Client.v2.<PID>\n4-byte LE Length + UTF-8 JSON (CurrentUserOnly DACL)"]]
    Client <--> Pipe
    CliApp <--> Pipe

    subgraph Game["FFXIV CN Client Process: ffxiv_dx11.exe (2026.11.25 / Dalamud API 15)"]
        subgraph Plugin["tataruhelper.dll (Native/Runtime/AnoMech)"]
            Control["Control Layer (AnoMech.Control)\nControlPipeServer -> ControlRuntime -> GameRuntimeControlAdapter\nClientCombatRuntime (21-Job Orchestrator & Player/NPC AI)"]
            Sim["Pure Simulation & Combat Core (AnoMech.Core.* & Scenarios.*)\nGame -> EventScheduler -> SimWorld -> ScenarioSession\nCombatJobModelBridge / CombatJobActionPolicy / Calculators\nOwnedWorldCombatTransport / CombatResolutionService"]
            NativeIf["Game Boundary: AnoMech.Core.Native.Interfaces (Natives.*)"]
            NativeImpl["Client Interop: AnoMech.Core.Native.Implementations\nFFXIVClientStructs, Hooks, ZoneControl, CnFrozenKeepalive,\nPracticeJobOverride, SourceJobGaugeMirror, UserActions"]
            ALC1["Collectible ALC: Moniqi.JobEngine.dll + Jint\n(21-Job Pinned xivintheshell Bundle)"]
            ALC2["Collectible ALC: Moniqi.BossModAdapter.dll\n(Pinned BossMod KageBLM Lv.90)"]
        end
    end

    Pipe <--> Control
    Control --> Sim
    Control --> ALC1
    Control --> ALC2
    Sim --> NativeIf
    NativeIf -. "In-Game: GameNatives.Install()\nUnit Tests: FakeGame.Install()" .-> NativeImpl
```

#### Desktop release notifications (2026-12-20 JST)

- **Upgrade policy, 2026-12-20 JST.** Set `PreviousConsoleVersion` in `PracticeConsole.csproj` to the preceding four-part release version for each new release. The official desktop reads `updates/desktop/<gameVersion>.json`. Inspection, update, download and login preparation compare `previousConsoleVersion` with the running desktop. A newer offer with a missing or different predecessor directs the user to the fixed [latest Windows ZIP](https://github.com/florence130/Moniqi.Practice/releases/latest/download/Moniqi-Practice-Windows.zip). Same-version repairs and a fresh bundle with an older profile remain supported. Keep existing settings and progress. [REMOVED] Multi-release automatic upgrades and the 0.x updater descriptors.
- **Feed migration, 2026-12-20 JST.** Publish a byte-identical copy of the 1.0.3 offer at `updates/<gameVersion>.json` for 1.0.2. The released 1.0.0–1.0.2 desktops share that URL and send no version discriminator. They cannot enforce the new predecessor rule. Point older users to the full bundle in the first line of the notes. Do not put later offers at the root. Custom sources retain their per-game layout. Upload all three archives and verify their SHA-256 values before switching the descriptors and both plugin indexes.
- **Room build identity, 2026-12-20 JST.** The two API 15 loaders require distinct DLLs. `roomBuilds` records the version and both complete SHA-256 values in the manifests and installation receipts. `PluginBuildInfo` checks that the file matches the loaded MVID and the local hash belongs to the pair before accepting the other member's version and 16-character wire checksum. When a loader rewrites its manifest, use only that profile's receipt. A room code is private. The handshake is a compatibility check and does not authenticate or encrypt a peer.
- **Diagnostics, 2026-12-20 JST.** `desktopDiagnostics.v1` carries a catalog code, UTC ticks and an optional HRESULT. `PracticeFault` maps `MQ-P`, `MQ-C`, `MQ-D`, `MQ-U` and `MQ-R` to plugin, control, desktop, update and room guidance. The desktop retains up to eight recent entries in memory. The in-game panel exposes the latest fault. Clipboard text contains catalog wording and validated version, build and framework fields. Keep exception text, account details, paths, network addresses, invitations and logs out of the report. Copying is explicit and does not submit a report.
- **Login profiles, 2026-12-20 JST.** The Windows ZIP contains one desktop and two plugin archives. Blue (OtterCorp, `--practice-login`) keeps `PracticeClient`, its runner override and `tataruhelper.zip`. Login-free startup also uses Blue. Orange (AtmoOmen Soil, `--soil-login`) uses `PracticeClient-Soil` and `tataruhelper-soil.zip`. The Soil 3.1.1 launcher targets Windows 11 x64 and receives only `--roamingPath` with the isolated profile. Its schema 4 `launcherConfig.json` stores `Game.GamePath` or `Game.WeGamePath` and `Dalamud.Enabled`. Soil checks for updates at startup. Before launch the desktop checks the official launcher feed, framework release and file list online to prevent an unverified restart losing the selected profile. A changed release requires a new compatibility check.
- **Framework binding, 2026-12-20 JST.** Both hosts expose API 15. Build Blue against Dalamud `15.0.4.2`, FFXIVClientStructs `7.58.1.9614` and Lumina `7.0.0.0`. Build Soil `26-12-18-02` against Dalamud `15.0.4.3`, FFXIVClientStructs `7.58.1.9792` and Lumina `0.0.0.0`. `CnBuildBinding` verifies the game executable and a matching pair of framework binaries for the plugin's compile target. The connected plugin reports `practiceFramework`. Each profile has its own installation receipt and plugin repository. Blue uses `ThirdRepoList` with `dalamud-repo.json`. Soil uses `RepoList` with `dalamud-repo-soil.json`.
- **Packaging and checks, 2026-12-20 JST.** Pass both verified framework trees to `Tools/build-practice-console.ps1` with `-FrameworkDirectory` and `-SoilFrameworkDirectory`. To reuse existing outputs, supply the corresponding `-PluginDirectory` and `-SoilPluginDirectory`. The modern offer retains the Blue fields for older readers and adds `soilRelease` and `soilPlugin`. Keep both archives next to the desktop. Run `Tools/verify-practice-logins.ps1` under Windows PowerShell 5.1 with a fresh work directory. Run `Tools/LoaderChecks/FrameworkLoaderCheck` in separate processes with `soil-config`, `soil` and `blue`, each followed by that work directory. These checks cover settings, integrity, plugin discovery and assembly resolution. A live login is still needed to verify game integration.
- **Practice cache, 2026-12-20 JST.** The desktop verifies that it can create and write a temporary file in both `temp` and `downloads` before using a cache root. Automatic selection falls back to the per-user console cache on access or I/O failure. An explicit `MONIQI_CACHE_ROOT` keeps priority and reports a configuration error if unwritable.
- **Blue launcher downloads, 2026-12-19 JST.** Setup checks the framework, runtime and pinned launcher separately. `EnvironmentInstaller.Launcher` reuses a verified adjacent or cached portable archive, then checks the cached or online `6.8.0-2` full package from the CN launcher publisher. [DEPRECATED] GitHub as the first network route. It and the existing mirrors remain available if the CN request or digest check fails. The unversioned CN portable link tracks newer builds. Pin the full NuGet package and GitHub 7z separately by SHA-256. Stage the same portable tree from either format and check the launcher EXE and DLL before replacing the previous copy. Run `Tools/verify-launcher-packages.ps1` with both pinned archives to compare all staged files in fresh profiles.
- `ConsoleWindow.Updates` checks on launch, after login preparation and every 15 minutes while open. The message center also offers a manual check. Only one check runs per window. Changing the game path or source, starting installation or closing the window cancels the pending check. Background checks skip the full launcher and framework scan.
- `GitHubReleaseNews` reads public stable release tags and short plain-text notes only for the default repository. The public latest-release redirect provides a fallback tag during API throttling. A custom feed has its own history and does not trigger a GitHub announcement request. The desktop never installs from a note or from saved history.
- **Release notes, 2026-12-19 JST.** Put the player-facing summary in `Tools/PracticeConsole/ReleaseNotes/<assembly version>.txt` and use those lines at the start of the GitHub release body. The 1.0.1 reader previews up to five lines and 240 characters. `build-practice-console.ps1` copies the matching text into the embedded descriptor and the modern CN offer. A pending offer uses its own notes or a matching GitHub preview. Without an offer or announcement the window shows the bundled desktop notes, including during a network failure. The current version is shown once. Displaying its notes cannot generate an update, unread alert or reminder. The game can still be running the previous plugin until the player restarts it.
- `PracticeUpdates.InspectUpdates` and the installer share `ResolveRelease`. `UpdateInspection` distinguishes a plugin update, a desktop update, both, and repairs. An announcement may precede the compatible CN package. Clicking the update action resolves the manifest again and rejects a changed offer before installation. [DEPRECATED] A startup-only status line was the sole indication of an available release.
- `UpdateInbox` keeps up to eight versions per source under the configured cache directory. A named mutex coordinates reading, acknowledging and deferring a message across windows. A package arriving after an announcement inherits the version's read flag and 24-hour reminder. Background, minimized, busy, in-room and in-practice windows defer the popup. Active practice also disables the message center's install action. Run `Tools/verify-practice-update-check.ps1` against a packaged desktop and a fresh fixture directory.

### 1.2 Per-Frame Execution Order (`Plugin.OnFrameworkUpdate`)

Everything inside the game client mutates state strictly on the Dalamud `IFramework.Update` thread in the following deterministic order (`Native/Runtime/AnoMech/Plugin.cs`):

1. **`Natives.Tick(deltaSeconds)`** *(runs first, isolated `try/catch` per service so safety guards always run even if a scenario pauses or throws)*:
   - `ICombatPetRetirement.TickPetRetirements()` — Safely retires despawned native pet `BattleChara` slots once pending packets clear.
   - `Natives.Zone.TickGuard()` — Maintains inn containment (`ZoneControl`), outbound packet firewall, and `CnFrozenKeepalive` heartbeat (`cn-zoneup-48-v1`).
   - `Natives.UserActions.Tick(deltaSeconds)` — Resolves deferred player cast completions; **skips** legacy `Jobs/*StateHandler.cs`, `TimedGaugeHandler`, `kitServer.Tick`, and `AutoAttackHandler` whenever `DirectResponseResolver.OwnsJobState == true` (`Dragonsong`, `Eden/FRU` non-DRG models, numerical `Training`).
2. **`Runs.Tick()` (`RunController` -> `Core/Game/Game.cs`)**:
   - Between `Runs.Tick()` and `Game.Tick()`, `PracticePresentation.Tick()` samples the selected enemy for `_PartyList` (2026-12-16 JST). `IPartyEnmitySource` reads the current holder in Dragonsong and Eden combat. `PartyEnmity` ranks the other living members by tank priority, descending phase damage excluding limit breaks, then seat. This preserves Pandora’s existing target order without changing tank assignments. Only first place has a full bar. The simulation has no percentage for the other ranks.
   - The room host includes per-enemy seat order in `RoomMeter`. Each peer resolves its own selected enemy through the replay mirror. `PartyEnmityDisplay` maps local entity IDs to the current HUD rows, lends the ranks to the native requested update and restores the original fields immediately afterward. Target changes, run end and zone exit clear stale ranks. Mechanics-only sessions do not supply rankings.
   - Checks arena fall/deathwall bounds and ticks `InstanceSession`.
   - Waiting seats tick presentation only. Active sessions use real seconds during the countdown and in rooms. Outside the countdown, a local run applies its selected speed to the following work.
     1. `EventScheduler.Tick` (fires scheduled fight timeline events in chronological order).
     2. `SimWorld.Tick` (map state -> `SimParty` & `PartyHud` -> spawned `SimEnemy` / `SimEventObject` / `SimTether` / `SimTower` children -> `EnemyList`).
     3. `ScenarioSession.Tick` (`IScenario.Tick`) and `game.PartyCombat?.Tick()` advance the scenario and shared i735 actor clocks, party effects and pets. Only the Eden adapter runs its recorded or alternate rotations and encounter recovery.
3. **`Multiplayer.Tick()`**:
   - In host-run rooms (`AnoMech.Multiplayer`), broadcasts `Natives` proxy calls to connected peers via `AnoMech.Relay` and applies peer movement poses (`RemoteMotion`).
4. **`PullCountdown.Tick()`** presents the local or replicated deadline through `Natives.PullCountdown`.
5. **`runtimeControl.Tick()`** (`ControlRuntime` -> `GameRuntimeControlAdapter`):
   - Dequeues and executes at most one queued IPC `ControlCommand` (`enter`, `start`, `jump`, `restart`, `leave`, `setPracticeJob`, `setPartySetup`, `setPlayerAi`, `setCasterMobileCast`, etc.) and records its terminal `CommandReceipt`.
   - Calls `ClientCombatRuntime.Tick()`:
     - **In `Eden / FRU` (`FruPartyCombat.Of(game) != null`)**: Wires `RequestPlayerInput`, `OwnsSteeredRequest`, `ReadPlayerGcdRemaining`, `RequestPlayerField`, and (if Player is Lv.100 DRG) ticks `TickEdenDragoon` with `ObserveRecovery` GCD wakeup.
     - **Dragonsong, 2026-12-19 JST.** Sync party and player `FedPartyMaxHealth` separately from job ownership. Initialize a `CombatJobModelBridge` for the local player and each locally owned NPC. `TickModels`, `TickPlayerAi` and `CombatPeriodicResolutionService` also drive the guest's single seat. The host or solo driver budgets one NPC decision per non-batch frame in `DragonsongPartyCombat.Update`.
   - Publishes a throttled (`100 ms`) immutable `RuntimeSnapshot` for `ControlPipeServer` status polls.
6. **`ClientBridgeWindow.Tick()`** rechecks a queued panel command against its original stay, selection, run and room pull before calling the shared adapter. Rendering never launches an encounter directly.

#### Interactive practice (2026-12-20 JST)

- `Native/Shared/ControlProtocol/PracticeEntry.cs` supplies the player-facing selection for both consoles. The runtime catalog still exposes individual mechanic blocks for development. Resolve a custom-seed retry from the published `resumePhaseId`. Older snapshots can fall back to a complete phase token. A desktop poll follows a changed runtime selection and preserves an unsubmitted choice otherwise. The active encounter phase and the original retry point have different lifetimes.
- **Local DPS seats, 2026-12-20 JST.** Dragonsong and Eden use `LocalPartyProvider.FixedRoster` to exchange the player's default job seat with the requested D1–D4 position. `NpcControlService` passes the same selection to the Eden preview, formation editor and full or staged opening. A Black Mage choosing D1 or D2 keeps the caster rotation while the displaced melee moves to D4 with its saved job. The desktop shows each DPS job's role icon. Retry keeps the selection and automatic assignment restores the default seat. [REMOVED] Eden's unconditional assignment to the default job seat.
- `Game.EnterPractice` previews the selected phase's default through `IZone.WaymarkPresetsFor` when the local instance becomes ready. `PrepareRunNow` applies the opening layout to a seated party, including rooms. `SimWaymarks` owns the accepted layout throughout an interactive stay. An identical preset needs no redraw. A successful manual edit, even clearing every slot, takes priority until exit. Unedited Dragonsong presets follow the phase on both host and peer. Target signs belong to `SimParty` and retain the marked actor across a pull, with replacement, reset and exit ending the assignment.
- **Hotbar input, 2026-12-20 JST.** [REMOVED] The `PracticeMarkerInput` hook on the pointer overload `ExecuteSlot`. On CN `2026.11.25.0000.0000`, Soil `26-12-18-02` resolves it to the same entry as `ExecuteSlotById`. Interpreting the bar number as a slot pointer stopped ordinary input before `UseAction`. The December 20 crash dump identifies `PracticeMarkerInput.ExecuteSlot` as the source of the unhandled null reference. Both profiles now use `ExecuteSlotById`. Only a ready, isolated practice session inspects a target sign in the active bar and slot spans. Forward the original module, bar ID and slot ID once and preserve the native result, including for out-of-range IDs and nested requests.
- [REMOVED] The indefinite “准备中” label for a loaded local arena with no opening. The Dragonsong and Eden panels offer “确认起点并就位” when the entry preview matches an available opening. The button and phase picker both send `start` through the existing job and party checks. The preview expires on successful selection or zone exit. The desktop submits any custom seed and Dragonsong target choices with its own `start` command. Seating still waits for a separate 15-second countdown request.
- [REMOVED] The in-game speed selector and the desktop's single-option strategy selector. The desktop retains speed controls and sends the strategy from the selected runtime entry. Tooltips describe the compact controls. The medicine button reads the existing owner's `cd_TINCTURE` and cannot create or advance a job model while drawing.
- [REMOVED] The in-game start button no longer guesses a scenario from a display label. The desktop and client use registered duties. `Game.SelectPractice` retains the resolved opening factory and seed. Arena layout and party seating are separate from script execution. A full wipe or terminal failure settles once and returns to the original selection after the failure window. Stop and leave clear the selection.
- [DEPRECATED] Starting automatically as soon as the room settles applies only to legacy scripted playback. Interactive rooms use the same Enter/Entered handshake on each new pull. The original wire entry stays fixed while RoomPhase advances. The host unlocks the pull button after all entries and settling. The peer cannot initiate a pull. Enter, ready, start, abort, reset and end carry the pull identity.
- Scripted countdown entries own their existing cast, boss and transition schedules. Other entries count down before the run clock starts. Their peer follows a remaining-time sample from the host with one-way delay compensation, then waits for Start before spinning up the script. A new deadline never replays elapsed seconds. The native presenter only uses an idle local timer in the contained zone. It never sends a game countdown command. The notice fallback may use a different sound.
- [REMOVED] A single unconfirmed shield quote, consumption or health readback no longer freezes every participant. Reproject a stale owned display only after logical and native sources and exact shield keys agree. An uncertain target can recover after an independent empty census. Keep execution history. Unknown HUD-only amounts are never converted to HP.

---

## 2. Strict Module & Interface Boundaries

Understanding the boundary between **Pure Simulation Code** and **Native Client Glue** is the single most important rule for working in `Native/Runtime/AnoMech`.

### 2.1 Namespace Ownership & Allowed Dependencies

| Layer | Namespaces / Directories | Allowed Native Dependency | Headless Testable (`FakeGame`)? | Responsibility |
|---|---|---|---|---|
| **Pure Sim Core** | `Core/SimObjects`, `Core/Game`, `Core/Map`, `Core/EnemyActions` | **`Core/Native/Interfaces` ONLY** *(never `Implementations`)* | Yes (100%) | World graph, event clock, movement, party seats, mechanic teaching, boss actions, incoming damage math (`IncomingDamage`). |
| **Shared 21-Job Combat Core** | `Core/Combat/*` *(excluding `Core/Combat/Player/{KitState,PlayerActionServer}.cs`)* | **`Core/Native/Interfaces` ONLY** | Yes (100%) | `CombatJobModelBridge`, Lv.90/100 action policies, damage/heal/periodic/auto/pet settlement calculators, `OwnedWorldCombatTransport` shields/barriers/pets/fields. |
| **Encounter Scenarios** | `Scenarios/Dragonsong`, `Scenarios/Fru`, `Scenarios/Uwu`, `Scenarios/Training`, `Scenarios/Top`, `Scenarios/Ucob`, `Scenarios/Umad` | **`Core/Native/Interfaces` ONLY** + Seeded `world.Rng` ONLY | Yes (100%) | Encounter timelines, boss spawns/casts, `*State` RNG rolls, `*Ai` party movement strategies, `IDutyNumbers` damage tables, `FruPartyCombat` / `DragonsongPartyCombat`. |
| **Native Boundary** | `Core/Native/Interfaces` | None (pure C# interfaces & value records) | Yes (`Fakes/` in `AnoMech.Tests`) | Static `Natives` service locator and per-actor proxy contracts (`IBattleCharaProxy`, `IEventObjectProxy`, `IZoneControl`, `IUserActions`, `IGameData`). |
| **Native Client Glue** | `Core/Native/Implementations`, `Core/UserActions`, `Cn`, `Plugin.cs`, `RunController.cs`, `Windows` | `FFXIVClientStructs`, Dalamud hooks, native memory/packets | Via interface fakes or targeted interop tests | Memory/packet synthesis, `ZoneControl`, `CnFrozenKeepalive`, `PracticeJobOverride`, `SourceJobGaugeMirror`, `RecastTimes`, ImGui windows. Holds **no** fight or rotation logic. |
| **Control & Engine Orchestration** | `Control/*` | May bridge `Core/Combat` <-> `Core/Native/Implementations` | Partial (`FakeGame` + `EmbeddedJobEngine`) | Named pipe server (`ControlPipeServer`), `ControlRuntime`, `DutyRegistry`, `ClientCombatRuntime`, `EmbeddedJobEngine`, `EmbeddedBossModRotation`. |
| **Shared IPC Protocol** | `Native/Shared/ControlProtocol/*` | Zero Dalamud / Unity dependencies (`net48` + `net10.0` compatible) | Yes (`ControlBridgeTests`, `ControlClientTests`) | Wire DTOs (`ControlContract`), length-prefixed framing (`ControlFraming`), async client (`ControlClient`), pipe ACLs (`LocalPipeSecurity`). |

### 2.2 Compile-Time & Code-Style Rules

1. **Deterministic Seeded RNG (`BannedSymbols.txt` + `.editorconfig`)**:
   - `Microsoft.CodeAnalysis.BannedApiAnalyzers` enforces `RS0030 = error` across `AnoMech/Scenarios/**.cs` for `new System.Random()`, `System.Random.Shared`, and `Enumerable.Shuffle`.
   - Always draw randomness from `world.Rng` (or `world.Stream("<key>")` for independent combat hit/crit/direct roll streams so changing a job rotation never perturbs boss mechanic RNG!).
2. **Comment Policy (`Native/Runtime/AGENTS.md`)**:
   - **`*Ai.cs` strategy files must contain ZERO comments** — express mechanic intent purely through descriptive method and local names.
   - Everywhere else, write sparse, load-bearing comments only for non-obvious invariants or client quirks (never narrate git diffs or log filenames in source code).
3. **`ISimObject` Spawning Rule**:
   - Never `new` a `SimEnemy`, `SimPartyNpc`, `SimEventObject`, or `SimTether` outside `Core/SimObjects`; always spawn through `SimWorld` parent factories (`world.SpawnEnemy`, `world.SeatParty`, `world.SpawnEventObject`, `world.Tether`) so lifecycle and teardown remain leak-free.

---

## 3. Core Interfaces Reference

### 3.1 `AnoMech.Core.Native.Interfaces` (`Natives.*`)
- **`IGameData`** (`Natives.Data`): Reads `Action`, `Status`, `BNpcBase`, `TerritoryType`, `Omen` metadata (Lumina in-game; `DataminingGameData` CSVs in `AnoMech.Tests`).
- **`IBattleCharas`** (`Natives.BattleCharas`): Creates/queries `IBattleCharaProxy` slots. In-game `BattleCharas` also implements:
  - `ICombatPetRegistry` / `ICombatPetRetirement` / `ICombatPetCommandContext`: Spawns/retires owned `SubKind == 2` pet `BattleChara`s and reads `LocalSummonerBuddyListed` (`UIState.Instance()->Buddy.PetInfo.Pet != null`).
  - `ICombatStatsSource`: Reads live client attributes before arena entry.
  - `IPlayerGroundActionReadback`: Captures ground-targeted placement coordinates by `SourceSequence`.
- **`IBattleCharaProxy`**: Per-character client handle (position, rotation, HP/MP/Shield%, statuses, cast bar, `ReceiveActionEffect`, model state, plus `TrySetDragonsongPlayerMaxHealth` / `TrySetEdenPlayerMaxHealth` / `ConfigurePracticeMaxHealth`).
- **`IZoneControl`** (`Natives.Zone`): `IsInInn()`, `Enter(zone, dutySync)`, `Leave()`, `IsContained`, `TickGuard()`.
- **`IUserActions`** (`Natives.UserActions`): Hooks player `UseAction`, exposes `DirectResponseResolver` (`IPlayerActionResponseResolver`), and mirrors model job gauges via `PresentJobGauge(CombatJobModelBridge)` and `RestoreSummonerBuddy()`.

### 3.2 Encounter Contracts (`IZone`, `IPhase`, `IScenario`, `IControlDuty`, `IDutyNumbers`)
- **`IZone` -> `IPhase` -> `IScenario : IWorldEventListener`**:
  - `IScenario.Run(SimWorld world, int? selectedAi)` schedules timeline callbacks on `world.Events.Add(seconds, ...)` and seats party AI strategies (`AiStrats`).
  - `IWorldEventListener` delivers `OnActionResolved`, `OnStatusAdded`, `OnStatusLost`, `OnTetherEnded`, and `OnDamageApplied`.
- **`IControlDuty`** (`Control/DutyRegistry.cs`):
  - Exposes a duty to `MoniqiConsole.exe` and `ControlBridgeCli`. Exactly **4** duties are registered in `Plugin.cs`:
    1. `DragonsongControlDuty` (`"dragonsong"`, Lv.90 continuous `DragonsongRun` + `P1`..`P7` phase starts)
    2. `FruControlDuty` (`"fru"`, Lv.100 continuous `FruEncounterScenario` + `P1`..`P5` / slice starts)
    3. `UwuControlDuty` (`"uwu"`, Lv.70 continuous `UwuRun` + phase starts)
    4. `TrainingControlDuty` (`"training"`, 1 / 3 / 5 stationary dummies or one moving dummy)
       - **Manual practice (2026-12-15 JST, 0.8.37)**. `Training100Scenario` uses the current Lv.100 job with the i735 combat rules. It keeps the player HP cap, excludes Eden NPC decisions and restricts enemy targets to the active dummies. An active practice override selects `TrainingScenario.UsesSelectedProfile` and the client combat runtime instead, including Lv.90 i605 practice and synced equipment profiles.
       - Start, restart and phase changes require a ready player combat model. Stationary practice keeps advancing even when the event queue empties. Directly constructed, unowned training scenarios retain their original mechanic-only behavior.
- **`IDutyNumbers`** (`Core/EnemyActions/IncomingDamage.cs`):
  - Attached to `world.Numbers` (`DragonsongNumbers` in DSR; `FruEncounterNumbers` in Eden). Supplies boss `MaxHealth`, phase `HealthFloor`, retail `IncomingHit` profiles, proportional `HpScale`, `PartyDamageReduction`, `EnemyDebuffs`, and `MeleeLimitBreakDamage`.

### 3.3 21-Job Combat Ownership Contract (`IPlayerActionResponseResolver`)
Training, Dragonsong and Eden select a level contract and bind the current actor, targets and clock. The same job at the same level must use the same action semantics and one authoritative job state. Route accepted input through one owner, apply each effect once and mirror the resulting state to the native gauge. On a discrepancy compare level selection, reset order, ownership, transport and native mirroring before changing a job rule. Keep simulated gauges in tests. Never duplicate job mechanics in a training or duty adapter.

`ClientCombatRuntime` implements `IPlayerActionResponseResolver` and connects to `UserActions.DirectResponseResolver`.
- `OwnsJobState` is true while the local actor has a model through `OwnsDsrPlayerModel` or `game.PartyCombat.OwnsPlayerJobState`. All 21 standard jobs follow this ownership check, including equipped Dragoon.
  - `ResetHandler.OnScenarioStart` skips `JobActions.ApplyStartingResources`.
  - `UserActions.Tick` skips all `WritesJobState` legacy handlers (`BlackMageStateHandler`, `SummonerStateHandler`, `MonkStateHandler`, `TimedGaugeHandler`, etc.) and `kitServer.Tick`, preventing frame-level gauge corruption ("left-brain vs right-brain" conflicts).
  - [REMOVED] The separate equipped Dragoon kit path no longer owns the shared Lv.100 player. Legacy standalone practice retains its own ownership rules.
- **`OwnsAction(PlayerAction)` / `Prepare(PlayerAction)` / `ObserveAccepted(PlayerAction)` / `ObserveInterrupted(PlayerAction)`**:
  - Routes accepted native casts/skills directly into `CombatJobModelBridge.Press(..., deferNative: true)` and releases damage/healing/statuses/shields through `OwnedWorldCombatTransport` on `CompleteInput`.
- **`PermitsSteeredCast(uint action, ulong target, ushort sequence)`**:
  - Permits AI-steered player movement (and `CasterAiMobileCast` hardcasts while walking) without `CastInterruptHandler` cancelling the cast, while manual player WASD movement immediately cancels hardcasts as in retail.

### 3.4 IPC Named Pipe Protocol (`Native/Shared/ControlProtocol/`)

#### Room selection and personal AI (2026-12-20 JST)

An `MQ1` invitation carries the host's advertised IPv4 address, TCP port and room code. The host and guests connect directly to the embedded listener, including on reconnect. [REMOVED] HTTP proxy routing for invitation rooms. Configured relay connections retain their proxy settings. Automatic suggestions prefer an Ethernet or Wi-Fi interface with an IPv4 gateway and skip link-local and benchmark addresses. A manually supplied virtual LAN address or mapped public endpoint must be reachable from the guest. The desktop explains this before room creation. A transport timeout includes the endpoint and firewall guidance for its address family.

**IPv6 direct rooms (2026-12-20 JST).** `desktopRoomIPv6.v1` enables IPv6 hosting and joining. The desktop lists preferred addresses on active local adapters when the host selects IPv6 or refreshes the list. It prefers global addresses and marks unique-local addresses for connected private networks. `roomOptions.address` carries the selected IPv6 literal and `roomOptions.port` the TCP port. The runtime verifies local assignment before listening and rejects simultaneous IPv4 forwarding options. `MQ6` carries 32 hexadecimal address digits, the four-digit hexadecimal port and the existing room code. IPv4 retains `MQ1`. Link-local, scoped, loopback, multicast and IPv4-mapped IPv6 addresses cannot be shared. The embedded IPv6 listener accepts the selected destination and `::1` only, with `/host` restricted to loopback. Standalone relay defaults are unchanged.

Every 30 seconds the host checks the chosen IPv6 address in the background. Losing it suppresses the invitation while the session remains open. The same address can recover. Changing addresses requires a new room. IPv6 direct rooms use no UPnP or NAT forwarding operation. Both peers need a working IPv6 route and the host's router and OS firewalls must allow inbound TCP. An IPv4-only guest needs an IPv4 room or a mutually reachable virtual network.

**Public TCP forwarding (2026-12-20 JST).** `desktopRoomPortMapping.v1` enables an optional `createRoom` field, `roomOptions.portMapping`. The desktop omits it for LAN hosting, joining, selection and start so older strict v2 plugins still accept those commands. `address` and `port` describe the local target. `manual` advertises `publicAddress` and `publicPort` without accessing the router. `upnp` uses the selected adapter's IPv4 gateway and the requested `publicPort`. A blank external port in the form follows the local port. Both public modes retain the existing `MQ1` format and the loopback host connection. Guests need no mapping. The public endpoint appears only in the desktop room snapshot. Do not log the invitation in test receipts.

`MultiplayerManager` starts automatic discovery after the embedded host receives a room code. `UpnpRoomGateway` confines SSDP replies, device descriptions and SOAP requests to that adapter's gateway. It disables proxies, redirects and external XML resources. `RoomPortLease` checks for a public WAN IPv4 and an unused TCP port, requests 600 seconds, then reads back the destination, session-specific description, enabled flag and remaining lifetime. Only a verified grant enables copying the invitation. The framework polls background work and renews at half the confirmed remaining lifetime. A transient renewal failure hides the invitation and retries after 5 and 15 seconds. A failed initial mapping returns to setup. A lost renewal leaves the existing run intact. Leaving, logout and disposal cancel work and attempt to remove only a matching rule, including a late add. A new automatic mapping waits for that cleanup. LAN and manual rooms cannot reuse the same local IPv4 port during cleanup. The desktop warns if cleanup cannot be confirmed. Manual rules remain under the host's control.

The room transport uses unencrypted WebSockets. Share an invitation privately with trusted peers. A gateway confirmation cannot establish WAN reachability, open Windows Firewall or bypass upstream NAT. Verify from a separate network. `RoomPortMappingTests`, `UpnpRoomGatewayTests`, `RoomIPv6Tests` and `HostRoomTests` use isolated adapters, a simulated IGD or local sockets. They must never request a mapping from a real router.

`desktopRoomSelection.v1` advertises `room.selectedScenario` alongside the translated title. `roomSelect` accepts a listed `roomOptions.scenario` from the host in the lobby. `roomStart` checks the published ID. Entering Eden resets the Dragonsong job choice to the equipped job. A different arena after a reset requires leaving the old arena.

`setPlayerAi` changes only the caller's preference. Preserve the lobby acknowledgement and the distinction between an occupied seat and an empty AI seat. Keep movement-only practice and local replay behavior separate.

**2026-12-19 JST.** `HelloMessage.LocalCombat` reserves verified guest seats before the host builds the party. `IsManualRoomRole` describes the player's choice. `RemoteCombatSeat` identifies the combat owner independently. Use `NavigationEnabled` for a host-side mechanic assignment and `AiEnabled` only for a host-driven NPC. The guest consumes encounter facts, chooses actions and steers its own actor. The host reconciles results with the shared timeline, mechanics and boss state. [REMOVED] Starting a second job or transferring gauges when a declared guest changes control. See [room ownership](ROOM-LOCAL-OWNERSHIP.md#current-ownership).

#### 3.4.1 Desktop status extensions (2026-12-13)

- Negotiate `desktopBriefing.v1` and `desktopLastRun.v1` independently in the `status` request's `+`-separated `queryCommandId`. Each new pipe connection starts without these subscriptions. Legacy snapshots omit both fields. A missing `briefingEnabled` means false and a missing `lastRun` means no report is available on that connection.
- `setBriefing` takes `command.enabled` and updates only `game.World.Teaching.BriefEnabled`. It defaults to false. The host still distributes seat instructions when its own display is disabled. `MultiplayerManager.Tick` owns local and network delivery. The adapter advertises the personal toggle after removing local-only commands in a room.
- `game.CaptureLastRun()` returns a copy of the most recent report. The desktop copies each row independently. `player` identifies the receiving user's seat. Keep `damageMeter` independent for live ACT polling.
- [REMOVED] The desktop sandbox and installer appearance package metadata are no longer required for packaging. Old appearance metadata is ignored.

#### 3.4.2 Transport and command lifecycle
- **Endpoint**: `\\.\pipe\Moniqi.Client.v2.<PID>` (`ControlContract.ProcessPipe(pid)`), with optional fallback `\\.\pipe\Moniqi.Client.v2`.
- **Security (`LocalPipeSecurity.cs`)**: `PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance`, DACL denying `NetworkSid` and allowing only current Windows user SID, plus `GetNamedPipeClientComputerNameW` `ERROR_PIPE_LOCAL (229)` and Windows `SessionId` verification.
- **Framing (`ControlFraming.cs`)**: 4-byte little-endian payload length (`1..262,144` bytes) + UTF-8 JSON (`ControlRequest` / `ControlResponse`).
- **At-Most-Once Command Semantics**: Every mutation carries `runtimeId`, `expectedGeneration`, and a command `requestId` GUID. `ControlRuntime` executes commands on the Framework thread and caches up to `4,096` `CommandReceipt`s (`queued` -> `executing` -> `completed` / `rejected` / `failed`). On timeout, `ControlClient` queries `operation = "receipt"` rather than re-submitting.

---

## 4. 21-Job Combat, AI Pipeline & Numerical Settlement Internals

The engine covers 21 manual jobs. Existing AI policies are shared by supported seats. The presence of a policy or numerical profile does not make a job selectable as a teammate or require new player AI support.

### 4.1 Source Job Engine & Bridge (`EmbeddedJobEngine` + `CombatJobModelBridge`)

#### Job definition, level sync and encounter ownership (2026-12-18 JST)

Read these layers in order when tracing a manual or automatic action.

| Question | Owner | Where to start |
| --- | --- | --- |
| Which job is this? | The 21-job CN catalog and the existing job engine | `Core/Combat/CombatJobCatalog.cs`, pinned `xivintheshell`, `Tools/JobEngineBuild/headless/` |
| Which actions, traits and stats are effective? | The selected level and equipment contract | `CombatSyncedJob.Preset90`, `Equipped90` or `Preset100`, then `CombatSyncedJob.Create`. `CombatJobSync` selects the matching transport rules. |
| What changes when the action resolves? | One actor's `CombatJobModelBridge` with `OwnedWorldCombatTransport` | Inspect input acceptance, the source sequence, status grants and the settlement receipt. A manual button and an AI choice use the same actor model. |
| When should the AI act, and can this boss take damage? | The current scenario | Keep phase gates, movement, encounter timing, recorded choices and target admission in `Scenarios/<Duty>/`. |

For a new i735 encounter, implement `ICombatEncounter100` with the available targets and damage admission policy. Its default factory creates `CombatParty100`, which owns actor models and clocks. Both the local and room adapters ask the encounter for `EligibleTargets`. `Game` owns the session lifetime. The Lv.90 runtime retains its own scheduling and uses the same synced job factory.

[REMOVED] Training no longer constructs `FruPartyCombat`. Eden alone supplies that subclass for its AI and phase hooks. `FruPartyProfile` and `FruRecordedParty` describe Eden recordings. The training map still uses shared zone assets. Historical wire identifiers and the `fru100` random seed namespace remain stable for compatibility and do not select a job.


- `Core/Combat/CombatSyncedJob.cs` binds a job from the shared CN 7.x catalog to one effective equipment profile. Dragonsong and selected Lv.90 training use the i605 preset or the per-item synchronized equipment snapshot. Eden and Lv.100 training use the same i735 job data. Both levels build the same job bridge and select versioned rules for the available actions, traits and numerical effects. Preserve actual weapon delay and party composition when comparing results.
- The run supplies its clock, original random streams, actor and target admission. The shared job owns resource changes and effect settlement. A phase transition can change target availability without deleting earned resources. A dummy needs no raid timeline to advance a job. Local gauge publication is separate from remote input ownership.
- **Manual input (2026-12-19 JST).** `CombatJobContracts` binds the selected Lv.90 i605 or Lv.100 i735 rules to the model and transport. `TrainingControlDuty.Start` creates `TrainingScenario` and uses `ClientCombatRuntime` at both levels. [DEPRECATED] Treating a direct `Training100Scenario` test as evidence for this entry. Eden uses `FruPartyCombat`. Both local adapters use `ManualActionSeat`. `PeerCombatInput` handles the host fallback for network and assisted seats. Both routes use `ManualCombatInput` to resolve targets and press the existing model. `ClientCombatStandaloneInput` preserves the separate equipment and legacy selectors. Keep lower levels, actual MNK and mechanics-only sessions independent.
- **Response identity (2026-12-19 JST).** A native sequence can wrap. `ManualActionOrigin` binds the source and target to their current life, native proxy and damage window. A raise refers to the selected death. `PeerCast` also checks the sender, pull, button, target and original point. `ManualCombatInput.ReleaseAction` preserves adjusted Ninja signs and Scholar tactics while the base key owns their cooldown. The first Ley Lines or Retrace request must originate at the caster's feet. Only its validated queue entry may reuse that point after movement. Cursor placements keep their original coordinates. `CombatJobManualInput` commits movement once at release, drops pending actor references and keeps the damage window for delayed hits. Each application has its own `ExecutionId`. Gauge and recast mirrors follow the active model.
- **Lv.100 effects (2026-12-19 JST).** `CombatLevel100Effects` consumes confirmed i735 releases for the registered training player and for `CombatParty100`. Add shared post-release effects here. The component handles the existing potency shields, Divine Caress, Divine Veil, Deployment, enemy debuffs, Passage of Arms and Scholar fairy timing. The active adapter supplies its eligible targets and observes the original settlement. It disposes the component with the model or party. The encounter retains its own AI, clock and phase gates.
- **Manual presentation (2026-12-20 JST).** [REMOVED] Fixed-white direct-hit overlays and immediate endpoint placement for job movement. [DEPRECATED] Delaying the first acknowledgement of a supported manual combo until impact. At levels 90 and 100 the local model publishes pending statuses when the action is released. Supported manual chains and dedicated dual-effect actions send one native acknowledgement at release. Delayed hits still resolve against their targets at impact and use `BattleLog.AddToScreenLogWithLogMessageId` to avoid replay. Other direct attacks can carry their request sequence, amount and hit flags in the native action at damage application. Self-centred attacks animate on the caster and apply damage to enemies. Live hotbar appearance and input timing remain unverified. Issued Ley Lines and Retrace requests capture the local caster position and sequence; cursor actions retain their own coordinates. A unique registered entry Carbuncle may coexist with a practice summon, never act as its emitter. [DEPRECATED] One linear segment for the entire skill (r1). In r2, the native data provider caches the installed `Action.AnimationEnd` TMB per supported action. `ForcedMove.Skill` samples the referenced C117/C177 TMFC distance keys for local and simulated motion; Egress selects the backward track only. Missing or invalid data logs a warning and retains the measured window with linear fallback. Start and length use an unverified 30 Hz clock. Between-key interpolation is piecewise linear; world positions still come from the simulator, not native movement playback. `SkillMoveMessage` carries only the action and landing to the owning seat. Use matching builds. Ordinary teleports, pulls and knockbacks remain distinct.
- **Room feedback, 2026-12-19 JST.** The owner releases the action once on the same model across manual and automatic input. `PeerCombatResultMessage` carries HP changes and the original action receipt. `PeerStatusResultMessage` carries ordinary status changes and barrier deltas. `MultiplayerManager.Shields` binds the encounter's existing absorption ledger, then returns exact balances and confirmed breaks. `MultiplayerManager.CombatFeedback` routes confirmed party actions and incoming hits into the receiving model without repeating HP changes. `DragonsongRoomPlan` and `FruRoomPlan` convey shared timing and assignments. The owning client keeps personal resources and the local summon identity. Host HP and shared status updates preserve the living owner's MP. `MultiplayerManager.Resurrection` validates the offer against the current death. `MultiplayerManager.Protection` returns ordered lethal hits and recovery to the original tank. `MultiplayerManager.Vitals` and `PacketReplay.Vitals` project the accepted modifiers with the existing source planner against each receiver's baseline. Run teardown retires native leases before disposing the models and clears the player proxy cache for the next pull. [REMOVED] The partial Dragonsong guest rotation, guest-to-host controller transfer and second Eden guest party. Use matching builds. See [room ownership](ROOM-LOCAL-OWNERSHIP.md).
- **Encounter playback (2026-12-19 JST).** `PacketRecorder` sends host time and pull identity on the ordered room stream. Declare ground objects under the encounter's `EObjId` class so `SimAssets` can discover them. `PacketReplay` waits for referenced entities separately from model loading. HP, targetability and effects with gameplay entries continue while the mesh loads. Each spawn retains up to 32 presentation cues. Transient visuals expire after five seconds. Visibility and the latest motion survive longer. A cast uses its remaining duration across both waits. A late move resumes at the estimated point along its segment at the original speed. Two stationary readbacks can trigger one endpoint correction. Only authored linked timelines wait as a group. A delayed summon follows the original seat and life. Retirement removes pending references before actor IDs can be reused. `CombatRoomPresentation` reads confirmed guest fields, active summons and pet releases. `MultiplayerManager.SeatPresentation` validates the job and revision before recording their display on the host and other clients. `ShownBy` excludes the original owner. Only the owner supplies the job result.
- **Periodic effects (2026-12-17 JST).** A regeneration without an initial heal acknowledges the selected target at release. Only timed applications may change HP. The owned Lv.90/100 adapter starts Wheel of Fortune for the nearby party. Machinist Flamethrower samples its cone on the job clock and retires the channel on movement, turning or another action. The seat feed carries the same cancellation so a pending delayed application cannot reopen it.
- **State ownership (2026-12-17 JST).** [DEPRECATED] The previous description assigned all equipped Lv.100 Dragoon inputs to `PlayerActionServer`. `Core/UserActions/UserActions.cs` suppresses legacy job writers and kit ticks while `DirectResponseResolver.OwnsJobState` is true. Manual Lv.100 Dragoon used the shared model by 0.8.49. The player AI stopped using a separate kit settlement and weapon clock in 0.8.52. Timing metadata can still be read from the kit. Preserve the original ownership of standalone lower-level and mechanic-only sessions.
- **Player feedback (2026-12-17 JST).** A confirmed model event establishes settlement only. Verify the original button, replacement, accepted input, published status, combo highlight, gauge and client feedback separately. For a direct hit whose release has already played, preserve the action, recipient, amount and critical/direct flags without replaying the action. A periodic health tick cannot convey that information. A fake-client assertion cannot establish the rendered typeface, position or timing.

- `Tools/JobEngineBuild/build.cjs` bundles pinned `Sources/Combat/External/xivintheshell` (`a880ff87...`) plus TypeScript CN/level adapters (`Tools/JobEngineBuild/headless/*.ts`) into `Native/JobEngine/Generated/job-engine.js`.
- `EmbeddedJobEngine` hosts `Moniqi.JobEngine.dll` (Jint) in a collectible `AssemblyLoadContext` (192 MB memory cap, 4M statement cap, 5s timeout).
- `CombatJobModelBridge` wraps one actor's job session (one session ID per actor), advancing its logical clock (`Advance`), querying legal actions (`Actions`, `ActionsForPriority`), pressing actions (`Press`), routing 8-man raid buffs (`CombatPartyResourceRouter`), and emitting confirmed damage, heals, DoTs/HoTs, shields, ground fields, and pet commands through `OwnedWorldCombatTransport`.

### 4.2 Unified DSR (Lv.90) & Eden (Lv.100) AI Output Pipeline
Both duties share the core rotation and movement-casting layer in `Core/Combat/` rather than maintaining divergent job logic:
1. **Global AI Caster Mobile Cast (`Plugin.Config.CasterAiMobileCast`, default `true`)**:
   - `CombatCastMovement.CanWalkDuringCast(actor)` returns `true` for AI-controlled casters (`25 BLM`, `27 SMN`, `35 RDM`, `42 PCT` — both `SimPartyNpc` and bot-steered `SimPlayer`).
   - When enabled, AI casters continue hardcasting high-potency spells (`Fire IV`, `Despair`, `Flare Star`, `Veraero/Verthunder III`, `Ruby Rite`, `Rainbow Drip`, motifs) while steering to mechanic positions instead of aborting casts or spamming low-potency movement fillers. Toggled live via `command.setCasterMobileCast` (`desktopCasterMobileCast.v1`).
2. **Shared Action Selection (`CombatJobActionPolicy`, `CombatRedMageActionPolicy`, `CombatDragonsong90ActionPolicy`, `CombatDragonsongP1Offense`)**:
   - **Lv.90 vs Lv.100 Differentiation**: Controlled strictly by `model.Snapshot.level` (`90` vs `100`) and versioned profile IDs (`CombatJobActionPolicy.Level100Rotation(jobKey)` vs `CombatDragonsong90ActionPolicy` / `CombatBossModBlm90.Profile90`).
   - **Red Mage Combo Integrity (`CombatRedMageActionPolicy`)**: Protects `Dualcast` / `Swiftcast` / `Acceleration` from being overwritten by `7527 Enchanted Riposte`, gates `7527` on `<= 3y` reach and departure horizon, locks target & melee range (`<= 5.5y`) once `RDM_MELEE_COUNTER` is active (`7527 -> 7528 -> 7529 -> Verflare/Verholy -> Scorch -> Resolution`), and projects Lv.100 `3876 Vice of Thorns` / `3878 Prefulgence`.
   - **Two-Minute Raid-Buff & Burst Alignment (`CombatRaidBurstPlanner.ReserveForWindow` + Live Active-Buff Detection)**: All Lv.100 120s team-buff rotation profiles (`Pictomancer100` `STARRY_MUSE`, `Summoner100` `SEARING_LIGHT`, `Monk100` `BROTHERHOOD`, `Astrologian100` `DIVINATION`, `Dragoon100` `BATTLE_LITANY`, `CombatBardSongPolicy`, `CombatRedMageActionPolicy`) reserve their team buff for `partyBurst` windows and hold opening multi-target bursts until `secondTargetIn` closes (`<= 30s`), while `FruPlayerCombat` also observes live active 2-minute raid buffs (`1822 Technical Finish`, `2599 Arcane Circle`, `1221 Chain Stratagem`, `3849 Dokumori`) so drifted 4-minute windows trigger team buffs immediately, and schedules autonomous pre-burst Grade 4 Gemdraughts (`SeatBurstWindowOpen`) across `VPR`, `MCH`, `SAM`, `SMN`, and `MNK`.
   - **Summoner 6-Impulse Demi Cadence & `Ruin IV` Spend Discipline**: `CombatGear100.For(27)` uses the Patch 7.1 `2.44s` GCD BiS tier (`880 SpS`, `1990 Det`, `2.450s` post-60-FPS-tax recast) paired with `1e-4` float-frame boundary tolerances in `CombatInputDecisionClock.Due` and `CombatJobActionPolicy.GcdRecoveredSinceUpdate`, final-window single-weave protection (`activeDemiLeft <= 2.7s`), non-clipping alternate mitigation weaves (`7560/7549/7535` wait for `WeaveFits` during `ACTIVE_DEMI`), and `Ruin IV` (`490p`) raid-buff/expiry/enrage promotion (`urgentRuinIv` + blocking `< 4.2s`-to-enrage `0`-potency Primal pet summons), ensuring every 15s Demi window (`Solar Bahamut`, `Bahamut`, `Phoenix`) reliably lands all `6` Impulses even under live client `ActionManager` frame latency and zero `Further Ruin` grants expire unused.
   - **Weave Discipline**: GCD-first weave fitting (`WeaveFits` / `OriginalAbilityFits`) ensures oGCDs never clip GCDs and `SelectUtility` (`LUCID_DREAMING`) never clobbers an already-selected offensive oGCD weave.
   - **Exact GCD Wakeup (`CombatAutomaticInput.ObserveRecovery`)**: Used across `ClientCombatPlayerAi`, `ClientCombatEdenDragoon`, and `FruPlayerCombat` (`CombatRotationInput`) so player/bot GCDs fire on the exact recovery frame with zero 100ms polling drift.
   - **Multi-Stack Grant Preservation & Pictomancer Cast-Completion Sync (`native-grants.ts` & `CombatJobModelBridge`)**: `captureGrants` updates a resource's originating `grant` sequence only when stacks increase, `gainStatus` is explicitly invoked, or its expiry timer is created/extended — never when a spender decrements stacks (`SUBTRACTIVE_PALETTE`, `HAMMER_TIME`, `HYPERPHANTASIA`, `TRIPLECAST`, `MEIKYO_SHISUI`, `SOUL_REAVER`, etc.), preventing native statuses from flickering off during projectile `applicationDelay` or vanishing permanently if an enemy goes untargetable mid-flight. In addition, `Pictomancer100` hard-cast spells (`34650..34661`, `34664..34669`, `34688`) defer `params.onConfirm` until `CompleteInput` (`settlePainterCast`) and confirm self-statuses (`AETHERHUES` `3675/3676`, `RAINBOW_BRIGHT` `3679`) at cast completion while discarding unsettled effects on `CancelInput`, keeping native `ActionManager.GetActionStatus` and `PCTState` 100% synchronized across phase transitions and `Inspiration` `1.87s` fast GCDs.

### 4.3 Native Client Synchronization (`SourceJobGaugeMirror` & `PracticeJobOverride`)
- **`SourceJobGaugeMirror`** (`Core/Native/Implementations/SourceJobGaugeMirror.cs`):
  - Writes the model's exact gauge bytes into `JobGaugeManager.Instance()` every frame (`PresentJobGauge`) and restores the pre-session `ActorGaugePacket` on exit.
  - **Summoner Demi-Summon & Arena Pet Native `Buddy.PetInfo` Sync**: FFXIV's native `ActionManager.CheckSecondaryResources` checks `UIState.Instance()->Buddy.PetInfo.Pet->DataId` (`SecondaryCostType 66/92/116/143` -> `23` Carbuncle, `65` -> `10` Bahamut, `93` -> `14` Phoenix, `144` -> `46` Solar Bahamut). `GameRuntimeControlAdapter` automatically summons Carbuncle in the inn before entering any duty as Summoner, and `SourceJobGaugeMirror` also adopts owned in-arena Summoner pets (`ModelCharaId` `411/1930/2620/3122/3123/3124/4038`) when no inn pet was registered — dynamically mirroring `EntityId`, vitals, and `DataId` (`23 / 10 / 14 / 46`) across Carbuncle, Solar Bahamut, Bahamut, Three Primals, and Phoenix while preventing `OwnedWorldCombatTransport` self-adoption (`MirroredArenaBuddy`) and restoring the exact pre-lease `Buddy.PetInfo` baseline byte-for-byte on owner death/clear, practice-job restore, scenario restart, and session teardown.
- **`PracticeJobOverride`** (`Core/Native/Implementations/PracticeJobOverride.cs`):
  - Overrides the local player's in-arena `ClassJob`, `Level`, and synced `MaxHealth` (`FedPartyMaxHealth` in DSR Lv.90; `CombatGear100.Stats.Hp` in Eden Lv.100) while contained, and restores original character values on `Leave()`.
  - **2026-12-20 JST · DSR medicine expiry with current equipment.** The session guard runs before `Game.Tick`. [DEPRECATED] Requiring every native status 49 sample to have strictly positive time could trigger a safety stop when the client reached zero before the simulated character tick. `PracticeJobOverride.ActualDsr.cs` now checks continuity against the preceding observation and the frame duration. A zero or negative sample requires the same native slot and active local medicine grant, revision, source and parameter. A missing native row, failed consumable check or successful restore clears the observation. The job model and character tick still own effect duration and removal.
  - The guard reports identity, job, level sync, vital maxima and consumable failures separately. `[DsrMedicine]` records a native timer crossing zero while the grant is still active. The original stop reports grouped these fields together. Simulated expiry tests cover the ordering, but the failing field in those reports remains unconfirmed on a live client.

### 4.4 All-21-Job BiS Numerical Calibration Standard
Every duty uses integer FFXIV combat formulas (`CombatHitSettlement`, `CombatHealingSettlement`, `CombatPeriodicSettlement`, `CombatAutoSettlement`, `CombatPetSettlement`) calibrated to **synced Item Level + HQ Raid Food + Full Materia Melds + 5% Full-Party Bonus + Raid Medicine**:
- **UWU Lv.70 (`i375`)**: `Sources/Encounters/Uwu/stat-frames-70-v1.json` + `UwuJobStats.cs` (`1.2x` Maim & Mend / Increased Action Damage trait across `BRD`, `MCH`, `DNC`; `1.3x` across healers/casters).
- **DSR Lv.90 (`i605`)**: `NpcCombatPresets.cs` + `CombatConfiguredPartyAttributes.FedPartyMaxHealth` (full 21–22x Grade X `+36` materia melds + HQ Raid Food Crit/DH/VIT + 5% party main stat/VIT + Grade 6 Tincture `+189` cap; in-duty HUD MaxHP `62,077` Casters/Healers, `68,225..69,011` Melee/PhysRanged, `98,274..98,424` Tanks).
- **Shared Lv.100 (`i735`)** uses `Sources/Combat/Rules/cn-2026.10.06/equipment-100-i735-v1.json` and `Core/Combat/CombatGear100.cs` (WD `146`, fed i735/i740 BiS main stat `5116..5194` with 5% party bonus, full Grade XII `+54` materia budgets, Grade 4 Gemdraughts `49234/49235/49237/49238` `+541` cap; in-duty HUD MaxHP `149,131..149,191` Casters/Healers, `161,601..164,391` Melee/PhysRanged, `234,145..236,252` Tanks).
- Complete 21-job numerical tables are maintained in §2 of [DEVELOPMENT-HANDOFF.md](DEVELOPMENT-HANDOFF.md).

---

## 5. Developer Cookbook: Common Engineering Tasks

Follow the [workspace cache rules](../AGENTS.md) before invoking build tools. 2026-12-17 JST · For manual defects select the affected [owner map](CHANGE-MAP.md) row and trace §3.3. Use the [runtime reference](RUNTIME-GUIDE.md) for detailed local conventions. Only change rotation policy when the defect concerns automatic decisions.

### 5.1 Modifying a Job Rotation or Level Rule
1. **Shared C# Rotation Policy**: Edit `Native/Runtime/AnoMech/Core/Combat/CombatJobActionPolicy.cs` (Lv.100 & shared helpers), `CombatRedMageActionPolicy.cs`, `CombatDragonsong90ActionPolicy.cs`, or `CombatDragonsongP1Offense.cs` (Lv.90 DSR).
2. **Underlying Skill Mechanics / Status Grants**:
   - Check `Sources/Combat/Rules/cn-2026.10.06/*.json` (embedded resources in `AnoMech.csproj`) for status/barrier/pet/ground-field mappings.
   - If modifying TypeScript adapters in `Tools/JobEngineBuild/headless/*.ts`, **never** edit `Sources/Combat/External/xivintheshell/` directly; run `node Tools/JobEngineBuild/build.cjs` and `node Tools/JobEngineBuild/verify-additive-rules.cjs` to regenerate `Native/JobEngine/Generated/job-engine.js`.
3. Run focused NUnit tests in `Native/Runtime/tests/AnoMech.Tests/Core/Combat/`. Use the [verification stages](ACTIVE-DEVELOPMENT-PLAN.md) for shared integration and final regression.

### 5.2 Adding or Modifying an Encounter Mechanic
1. Place fight timeline, spawns, and boss `EnemyAction`s in `Scenarios/<Duty>/*Scenario.cs` using ascending `world.Events.Add(t, ...)` timestamps and `world.Rng` in `*State.cs`.
2. Place AI party positioning exclusively in `*Ai.cs` (**zero comments** in `*Ai.cs`).
3. Keep incoming damage profiles and boss HP floors in `<Duty>Numbers.cs` (`IDutyNumbers`).
4. Add a deterministic headless scenario test under `Native/Runtime/tests/AnoMech.Tests/Scenarios/<Duty>/`.

### 5.3 Adding a New IPC Command or Console UI Toggle
1. Add the capability constant (`public const string MyFeature = "desktopMyFeature.v1";`), `ControlCommand` field, and `RuntimeSnapshot` field in `Native/Shared/ControlProtocol/ControlContract.cs`.
2. **Important**: Copy the new `RuntimeSnapshot` field inside `ControlClient.CopySnapshot` (and `ControlCommand` field inside `ControlClient.Submit` if applicable) in `Native/Shared/ControlProtocol/ControlClient.cs`!
3. Advertise `"command.<action>"` + the feature flag in `GameRuntimeControlAdapter.cs`, implement the command handler on the Framework thread, and populate the snapshot field.
4. Bind the control in `Tools/PracticeConsole/ConsoleWindow.xaml` and `ConsoleWindow.xaml.cs`, gated on `view.Can("<action>")` so older plugin builds degrade gracefully.
5. Add round-trip coverage in `Tools/ControlBridgeTests/Tests.cs` and run `dotnet test Tools/ControlBridgeTests/ControlBridgeTests.csproj`.

---

## 6. Deprecated & Removed Legacy Subsystems Reference

To prevent confusion when reading older historical notes or commit messages, the following subsystems are **explicitly retired**:

| Legacy Subsystem / Path | Status | Date Retired | Replacement |
|---|---|---|---|
| Unity Desktop Console & Editor (`Assets/`, `Packages/`, `ProjectSettings/`, `Tools/build-workbench.ps1`) | **`[REMOVED]`** | `2026-11-28` (purged `2026-12-11`) | WPF `.NET 4.8` `Tools/PracticeConsole` (`MoniqiConsole.exe`) built by `Tools/build-practice-console.ps1`. Shared IPC files were rehomed to `Native/Shared/ControlProtocol/`. |
| Pre-v0.8 Native Prototypes (`Native/LocalRuntime`, `PracticeHost`, `PracticePlugin`, `WorkbenchPlugin`, `ClientProbe`, `TracePlugin`, etc.) & ~38 `Tools/*Audit` harnesses | **`[REMOVED]`** | `2026-10-25` (purged `2026-12-11`) | Unified `Native/Runtime/AnoMech` (`Moniqi.Practice.dll`) + `Moniqi.Client.v2.<PID>` Named Pipe. |
| Pre-`CombatJobModelBridge` Fallbacks (`HealerManaRules`, `PlayerManaSettlement`, `CombatAdloquiumService`, `NpcManaRecoveryController`, non-model `ClientCombatRuntime` branches) | **`[REMOVED]`** | `2026-12-11` | `EmbeddedJobEngine` + `CombatJobModelBridge` + `OwnedWorldCombatTransport` across all 21 jobs. |
| `CombatBlmLogScript` (`BlmLogScriptData.cs`) & vestigial Lv.90 BLM branch in `CombatJobActionPolicy` | **`[REMOVED]`** | `2026-11-15` (purged `2026-12-11`) | `Native/BossModAdapter` (`CombatBossModBlm90`) for Lv.90 DSR; `CombatJobActionPolicy.BlackMage100` for Lv.100 Eden. |
| Historical Rollback & Candidate Directories under `Builds/*` (~210 dated folders) & `Backups/` | **`[REMOVED]`** | `2026-12-11` | Clean `Builds/PracticeConsole`, `Builds/practice-updates`, `Builds/NativePractice`, and `Builds/Moniqi-Practice-Windows.zip`. |
| `Native/Runtime/AnoMech/Scenarios/Dsr/` (Oct 2026 checkpoint-polled DSR prototype) | **`[DEPRECATED — Test Fixture Only]`** | `2026-11-04` | **Unregistered** in `Plugin.cs` and `ScenarioCatalog.cs`. Live DSR runs exclusively on `Scenarios/Dragonsong/`. `Scenarios/Dsr` is retained solely because `IDsrNpcCombatResolver`, `DsrActorSources`, and headless `DsrZone` unit-test fixtures reference its types. |
| `Core/UserActions/Jobs/*StateHandler.cs` & `Core/UserActions/docs/*.md` | **`[DEPRECATED for Owned Combat Duties]`** | `2026-10-27` / `2026-12-11` | Bypassed whenever `IPlayerActionResponseResolver.OwnsJobState == true` (`Dragonsong`, `Eden/FRU` non-DRG, numerical `Training`). Active only for unowned `/anomech` mechanic slices (`TOP`, `UCOB`, `UMAD`) and UWU Lv.70 local player state. |
