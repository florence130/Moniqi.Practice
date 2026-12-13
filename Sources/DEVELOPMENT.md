# Moniqi Architecture, Module Boundaries & Developer Onboarding Guide

*Last Updated: `2026-12-14` — Reflects the `v0.8.7.0` release (`ZeroSetupRelease20261214-v0870`), zero-setup clean-machine bootstrap (`EnvironmentInstaller.Bootstrap.cs`: single-drive `C:` cache fallback, portable x64 `.NET 10` runtime & Dalamud assets provisioning, `launcherConfigV3.json` auto-seeding, HTTPS GitHub & `updates` branch package fallbacks, in-place `MoniqiConsole.exe` self-update, and `LocalPracticeWorld` Dalamud entrypoint injection), 5-job (`VPR`/`RPR`/`BLM`/`PCT`/`SAM`) rotation & encounter hazard fixes, ACT/MiniParse overlay pipeline, unified Lv.90/Lv.100 21-job combat core, and `Native/Shared/ControlProtocol/` relocation.*

This document is designed for human engineers taking over or extending Moniqi. It explains how every process, assembly, interface, and combat/encounter subsystem fits together, where strict architectural boundaries sit, what legacy subsystems have been deprecated or removed, and how to safely modify jobs, encounters, or the desktop console.

---

## 1. System Topology & Frame Execution Lifecycle

### 1.1 Multi-Process Topology

```mermaid
flowchart TB
    subgraph Desktop["Desktop Process: MoniqiConsole.exe (Tools/PracticeConsole, .NET 4.8 WPF)"]
        UI["ConsoleWindow + Formation + Last Run"]
        Installer["EnvironmentInstaller / PracticeUpdates"]
        Act["ActOverlays (ACT / Cactbot WS & Timeline Adapter)"]
        Client["ControlClient + ControlFraming + ControlContract\n(Native/Shared/ControlProtocol)"]
        UI --> Client
        UI --> Installer
        UI --> Act
    end

    subgraph CLI["Automation CLI: ControlBridgeCli (.NET 10)"]
        CliApp["Program.cs / Verify-EncounterFieldRun.ps1"]
    end

    Pipe[["Named Pipe: \\.\pipe\Moniqi.Client.v2.<PID>\n4-byte LE Length + UTF-8 JSON (CurrentUserOnly DACL)"]]
    Client <--> Pipe
    CliApp <--> Pipe

    subgraph Game["FFXIV CN Client Process: ffxiv_dx11.exe (2026.11.25 / Dalamud API 15)"]
        subgraph Plugin["Moniqi.Practice.dll (Native/Runtime/AnoMech)"]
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

### 1.2 Per-Frame Execution Order (`Plugin.OnFrameworkUpdate`)

Everything inside the game client mutates state strictly on the Dalamud `IFramework.Update` thread in the following deterministic order (`Native/Runtime/AnoMech/Plugin.cs`):

1. **`Natives.Tick(deltaSeconds)`** *(runs first, isolated `try/catch` per service so safety guards always run even if a scenario pauses or throws)*:
   - `ICombatPetRetirement.TickPetRetirements()` — Safely retires despawned native pet `BattleChara` slots once pending packets clear.
   - `Natives.Zone.TickGuard()` — Maintains inn containment (`ZoneControl`), outbound packet firewall, and `CnFrozenKeepalive` heartbeat (`cn-zoneup-48-v1`).
   - `Natives.UserActions.Tick(deltaSeconds)` — Resolves deferred player cast completions; **skips** legacy `Jobs/*StateHandler.cs`, `TimedGaugeHandler`, `kitServer.Tick`, and `AutoAttackHandler` whenever `DirectResponseResolver.OwnsJobState == true` (`Dragonsong`, `Eden/FRU` non-DRG models, numerical `Training`).
2. **`runtimeControl.Tick()`** (`ControlRuntime` -> `GameRuntimeControlAdapter`):
   - Dequeues and executes at most one queued IPC `ControlCommand` (`enter`, `start`, `jump`, `restart`, `leave`, `setPracticeJob`, `setPartySetup`, `setPlayerAi`, `setCasterMobileCast`, etc.) and records its terminal `CommandReceipt`.
   - Calls `ClientCombatRuntime.Tick()`:
     - **In `Eden / FRU` (`game.EdenParty != null`)**: Wires `RequestPlayerInput`, `OwnsSteeredRequest`, `ReadPlayerGcdRemaining`, `RequestPlayerField`, and (if Player is Lv.100 DRG) ticks `TickEdenDragoon` with `ObserveRecovery` GCD wakeup.
     - **In `Dragonsong` / `Training`**: Syncs party/player `FedPartyMaxHealth`, initializes `CombatJobModelBridge` instances for all 8 seats, batches model time advancement (`TickModels`), runs `TickPlayerAi`, ticks `CombatPeriodicResolutionService`, and runs 1 budgeted NPC ordinary combat decision per non-batch frame (`DragonsongPartyCombat.Update`).
   - Publishes a throttled (`100 ms`) immutable `RuntimeSnapshot` for `ControlPipeServer` status polls.
3. **`Runs.Tick()` (`RunController` -> `Core/Game/Game.cs`)**:
   - Checks arena fall/deathwall bounds and ticks `InstanceSession`.
   - Unless paused, scales `dt * EventTimeScale` across:
     1. `EventScheduler.Tick` (fires scheduled fight timeline events in chronological order).
     2. `SimWorld.Tick` (map state -> `SimParty` & `PartyHud` -> spawned `SimEnemy` / `SimEventObject` / `SimTether` / `SimTower` children -> `EnemyList`).
     3. `ScenarioSession.Tick` (`IScenario.Tick`) and `game.EdenParty?.Tick()` (advances Eden 8-man `CombatJobModelBridge` clocks, party buff/resource router, Scholar fairy, recorded/alternate AI rotations, and natural 3s HP recovery).
4. **`Multiplayer.Tick()`**:
   - In host-run rooms (`AnoMech.Multiplayer`), broadcasts `Natives` proxy calls to connected peers via `AnoMech.Relay` and applies peer movement poses (`RemoteMotion`).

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
    4. `TrainingControlDuty` (`"training"`, 1 / 3 / 5 striking dummies)
- **`IDutyNumbers`** (`Core/EnemyActions/IncomingDamage.cs`):
  - Attached to `world.Numbers` (`DragonsongNumbers` in DSR; `FruEncounterNumbers` in Eden). Supplies boss `MaxHealth`, phase `HealthFloor`, retail `IncomingHit` profiles, proportional `HpScale`, `PartyDamageReduction`, `EnemyDebuffs`, and `MeleeLimitBreakDamage`.

### 3.3 21-Job Combat Ownership Contract (`IPlayerActionResponseResolver`)
Implemented by `ClientCombatRuntime` and wired to `UserActions.DirectResponseResolver`:
- **`OwnsJobState`**: Returns `true` whenever a `CombatJobModelBridge` owns the local player (`OwnsDsrPlayerModel` in DSR/Training, or `game.EdenParty.OwnsPlayerJobState` for all 20 model-backed jobs in Eden FRU). When `true`:
  - `ResetHandler.OnScenarioStart` skips `JobActions.ApplyStartingResources`.
  - `UserActions.Tick` skips all `WritesJobState` legacy handlers (`BlackMageStateHandler`, `SummonerStateHandler`, `MonkStateHandler`, `TimedGaugeHandler`, etc.) and `kitServer.Tick`, preventing frame-level gauge corruption ("left-brain vs right-brain" conflicts).
  - *(Exception: Equipped Lv.100 Dragoon `ClassJob == 22` in Eden uses `FruDragoonPlayer` + `kitServer` by explicit contract `OwnsKitWeapon(player)`, so `OwnsPlayerJobState` is `false` for Lv.100 Eden DRG.)*
- **`OwnsAction(PlayerAction)` / `Prepare(PlayerAction)` / `ObserveAccepted(PlayerAction)` / `ObserveInterrupted(PlayerAction)`**:
  - Routes accepted native casts/skills directly into `CombatJobModelBridge.Press(..., deferNative: true)` and releases damage/healing/statuses/shields through `OwnedWorldCombatTransport` on `CompleteInput`.
- **`PermitsSteeredCast(uint action, ulong target, ushort sequence)`**:
  - Permits AI-steered player movement (and `CasterAiMobileCast` hardcasts while walking) without `CastInterruptHandler` cancelling the cast, while manual player WASD movement immediately cancels hardcasts as in retail.

### 3.4 IPC Named Pipe Protocol (`Native/Shared/ControlProtocol/`)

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

### 4.1 Source Job Engine & Bridge (`EmbeddedJobEngine` + `CombatJobModelBridge`)
- `Tools/JobEngineBuild/build.cjs` bundles pinned `Sources/Combat/External/xivintheshell` (`a880ff87...`) plus TypeScript CN/level adapters (`Tools/JobEngineBuild/headless/*.ts`) into `Native/JobEngine/Generated/job-engine.js`.
- `EmbeddedJobEngine` hosts `Moniqi.JobEngine.dll` (Jint) in a collectible `AssemblyLoadContext` (192 MB memory cap, 4M statement cap, 5s timeout).
- `CombatJobModelBridge` wraps one actor's job session (`dsr-...` or `fru-...`), advancing its logical clock (`Advance`), querying legal actions (`Actions`, `ActionsForPriority`), pressing actions (`Press`), routing 8-man raid buffs (`CombatPartyResourceRouter`), and emitting confirmed damage, heals, DoTs/HoTs, shields, ground fields, and pet commands through `OwnedWorldCombatTransport`.

### 4.2 Unified DSR (Lv.90) & Eden (Lv.100) AI Output Pipeline
Both duties share the core rotation and movement-casting layer in `Core/Combat/` rather than maintaining divergent job logic:
1. **Global AI Caster Mobile Cast (`Plugin.Config.CasterAiMobileCast`, default `true`)**:
   - `CombatCastMovement.CanWalkDuringCast(actor)` returns `true` for AI-controlled casters (`25 BLM`, `27 SMN`, `35 RDM`, `42 PCT` — both `SimPartyNpc` and bot-steered `SimPlayer`).
   - When enabled, AI casters continue hardcasting high-potency spells (`Fire IV`, `Despair`, `Flare Star`, `Veraero/Verthunder III`, `Ruby Rite`, `Rainbow Drip`, motifs) while steering to mechanic positions instead of aborting casts or spamming low-potency movement fillers. Toggled live via `command.setCasterMobileCast` (`desktopCasterMobileCast.v1`).
2. **Shared Action Selection (`CombatJobActionPolicy`, `CombatRedMageActionPolicy`, `CombatDragonsong90ActionPolicy`, `CombatDragonsongP1Offense`)**:
   - **Lv.90 vs Lv.100 Differentiation**: Controlled strictly by `model.Snapshot.level` (`90` vs `100`) and versioned profile IDs (`CombatJobActionPolicy.Level100Rotation(jobKey)` vs `CombatDragonsong90ActionPolicy` / `CombatBossModBlm90.Profile90`).
   - **Red Mage Combo Integrity (`CombatRedMageActionPolicy`)**: Protects `Dualcast` / `Swiftcast` / `Acceleration` from being overwritten by `7527 Enchanted Riposte`, gates `7527` on `<= 3y` reach and departure horizon, locks target & melee range (`<= 5.5y`) once `RDM_MELEE_COUNTER` is active (`7527 -> 7528 -> 7529 -> Verflare/Verholy -> Scorch -> Resolution`), and projects Lv.100 `3876 Vice of Thorns` / `3878 Prefulgence`.
   - **Two-Minute Raid-Buff & Burst Alignment (`CombatRaidBurstPlanner.ReserveForWindow` + Live Active-Buff Detection)**: All Lv.100 120s team-buff rotation profiles (`Pictomancer100` `STARRY_MUSE`, `Summoner100` `SEARING_LIGHT`, `Monk100` `BROTHERHOOD`, `Astrologian100` `DIVINATION`, `Dragoon100` `BATTLE_LITANY`, `CombatBardSongPolicy`, `CombatRedMageActionPolicy`) reserve their team buff for `partyBurst` windows and hold opening multi-target bursts until `secondTargetIn` closes (`<= 30s`), while `FruPlayerCombat` also observes live active 2-minute raid buffs (`1822 Technical Finish`, `2599 Arcane Circle`, `1221 Chain Stratagem`, `3849 Dokumori`) so drifted 4-minute windows trigger team buffs immediately, and schedules autonomous pre-burst Grade 4 Gemdraughts (`SeatBurstWindowOpen`) across `VPR`, `MCH`, `SAM`, `SMN`, and `MNK`.
   - **Summoner 6-Impulse Demi Cadence & `Ruin IV` Spend Discipline**: `FruPartyProfile.Summoner` uses the Patch 7.1 `2.44s` GCD BiS tier (`880 SpS`, `1990 Det`, `2.450s` post-60-FPS-tax recast) paired with `1e-4` float-frame boundary tolerances in `CombatInputDecisionClock.Due` and `CombatJobActionPolicy.GcdRecoveredSinceUpdate`, final-window single-weave protection (`activeDemiLeft <= 2.7s`), non-clipping alternate mitigation weaves (`7560/7549/7535` wait for `WeaveFits` during `ACTIVE_DEMI`), and `Ruin IV` (`490p`) raid-buff/expiry/enrage promotion (`urgentRuinIv` + blocking `< 4.2s`-to-enrage `0`-potency Primal pet summons), ensuring every 15s Demi window (`Solar Bahamut`, `Bahamut`, `Phoenix`) reliably lands all `6` Impulses even under live client `ActionManager` frame latency and zero `Further Ruin` grants expire unused.
   - **Weave Discipline**: GCD-first weave fitting (`WeaveFits` / `OriginalAbilityFits`) ensures oGCDs never clip GCDs and `SelectUtility` (`LUCID_DREAMING`) never clobbers an already-selected offensive oGCD weave.
   - **Exact GCD Wakeup (`CombatAutomaticInput.ObserveRecovery`)**: Used across `ClientCombatPlayerAi`, `ClientCombatEdenDragoon`, and `FruPlayerCombat` (`CombatRotationInput`) so player/bot GCDs fire on the exact recovery frame with zero 100ms polling drift.
   - **Multi-Stack Grant Preservation & Pictomancer Cast-Completion Sync (`native-grants.ts` & `CombatJobModelBridge`)**: `captureGrants` updates a resource's originating `grant` sequence only when stacks increase, `gainStatus` is explicitly invoked, or its expiry timer is created/extended — never when a spender decrements stacks (`SUBTRACTIVE_PALETTE`, `HAMMER_TIME`, `HYPERPHANTASIA`, `TRIPLECAST`, `MEIKYO_SHISUI`, `SOUL_REAVER`, etc.), preventing native statuses from flickering off during projectile `applicationDelay` or vanishing permanently if an enemy goes untargetable mid-flight. In addition, `Pictomancer100` hard-cast spells (`34650..34661`, `34664..34669`, `34688`) defer `params.onConfirm` until `CompleteInput` (`settlePainterCast`) and confirm self-statuses (`AETHERHUES` `3675/3676`, `RAINBOW_BRIGHT` `3679`) at cast completion while discarding unsettled effects on `CancelInput`, keeping native `ActionManager.GetActionStatus` and `PCTState` 100% synchronized across phase transitions and `Inspiration` `1.87s` fast GCDs.

### 4.3 Native Client Synchronization (`SourceJobGaugeMirror` & `PracticeJobOverride`)
- **`SourceJobGaugeMirror`** (`Core/Native/Implementations/SourceJobGaugeMirror.cs`):
  - Writes the model's exact gauge bytes into `JobGaugeManager.Instance()` every frame (`PresentJobGauge`) and restores the pre-session `ActorGaugePacket` on exit.
  - **Summoner Demi-Summon & Arena Pet Native `Buddy.PetInfo` Sync**: FFXIV's native `ActionManager.CheckSecondaryResources` checks `UIState.Instance()->Buddy.PetInfo.Pet->DataId` (`SecondaryCostType 66/92/116/143` -> `23` Carbuncle, `65` -> `10` Bahamut, `93` -> `14` Phoenix, `144` -> `46` Solar Bahamut). `GameRuntimeControlAdapter` automatically summons Carbuncle in the inn before entering any duty as Summoner, and `SourceJobGaugeMirror` also adopts owned in-arena Summoner pets (`ModelCharaId` `411/1930/2620/3122/3123/3124/4038`) when no inn pet was registered — dynamically mirroring `EntityId`, vitals, and `DataId` (`23 / 10 / 14 / 46`) across Carbuncle, Solar Bahamut, Bahamut, Three Primals, and Phoenix while preventing `OwnedWorldCombatTransport` self-adoption (`MirroredArenaBuddy`) and restoring the exact pre-lease `Buddy.PetInfo` baseline byte-for-byte on owner death/clear, practice-job restore, scenario restart, and session teardown.
- **`PracticeJobOverride`** (`Core/Native/Implementations/PracticeJobOverride.cs`):
  - Overrides the local player's in-arena `ClassJob`, `Level`, and synced `MaxHealth` (`FedPartyMaxHealth` in DSR Lv.90; `FruPartyProfile.Stats.Hp` in Eden Lv.100) while contained, and restores original character values on `Leave()`.

### 4.4 All-21-Job BiS Numerical Calibration Standard
Every duty uses integer FFXIV combat formulas (`CombatHitSettlement`, `CombatHealingSettlement`, `CombatPeriodicSettlement`, `CombatAutoSettlement`, `CombatPetSettlement`) calibrated to **synced Item Level + HQ Raid Food + Full Materia Melds + 5% Full-Party Bonus + Raid Medicine**:
- **UWU Lv.70 (`i375`)**: `Sources/Encounters/Uwu/stat-frames-70-v1.json` + `UwuJobStats.cs` (`1.2x` Maim & Mend / Increased Action Damage trait across `BRD`, `MCH`, `DNC`; `1.3x` across healers/casters).
- **DSR Lv.90 (`i605`)**: `NpcCombatPresets.cs` + `CombatConfiguredPartyAttributes.FedPartyMaxHealth` (full 21–22x Grade X `+36` materia melds + HQ Raid Food Crit/DH/VIT + 5% party main stat/VIT + Grade 6 Tincture `+189` cap; in-duty HUD MaxHP `62,077` Casters/Healers, `68,225..69,011` Melee/PhysRanged, `98,274..98,424` Tanks).
- **Eden FRU Lv.100 (`i735`)**: `Sources/Encounters/Fru/party-100-v1.json` + `FruPartyProfile.cs` + `FruDragoonPlayer.cs` (WD `146`, fed i735/i740 BiS main stat `5116..5194` with 5% party bonus, full Grade XII `+54` materia budgets, Grade 4 Gemdraughts `49234/49235/49237/49238` `+541` cap; in-duty HUD MaxHP `149,131..149,191` Casters/Healers, `161,601..164,391` Melee/PhysRanged, `234,145..236,252` Tanks).
- Complete 21-job numerical tables are maintained in §2 of [DEVELOPMENT-HANDOFF.md](DEVELOPMENT-HANDOFF.md).

---

## 5. Developer Cookbook: Common Engineering Tasks

### 5.1 Modifying a Job Rotation or Level Rule
1. **Shared C# Rotation Policy**: Edit `Native/Runtime/AnoMech/Core/Combat/CombatJobActionPolicy.cs` (Lv.100 & shared helpers), `CombatRedMageActionPolicy.cs`, `CombatDragonsong90ActionPolicy.cs`, or `CombatDragonsongP1Offense.cs` (Lv.90 DSR).
2. **Underlying Skill Mechanics / Status Grants**:
   - Check `Sources/Combat/Rules/cn-2026.10.06/*.json` (embedded resources in `AnoMech.csproj`) for status/barrier/pet/ground-field mappings.
   - If modifying TypeScript adapters in `Tools/JobEngineBuild/headless/*.ts`, **never** edit `Sources/Combat/External/xivintheshell/` directly; run `node Tools/JobEngineBuild/build.cjs` and `node Tools/JobEngineBuild/verify-additive-rules.cjs` to regenerate `Native/JobEngine/Generated/job-engine.js`.
3. **Verify**: Add/run focused NUnit tests in `Native/Runtime/tests/AnoMech.Tests/Core/Combat/`, then run `Tools/encounter-validation/test-encounter-core.ps1`.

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
