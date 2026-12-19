# 塔塔露帮手 — FFXIV Client-Side Ultimate Raid Simulator & Practice Console

2026-12-19 JST · **[Download 塔塔露帮手 1.0.2 for Windows](https://github.com/florence130/Moniqi.Practice/releases/download/v1.0.2.0/Moniqi-Practice-Windows.zip?rev=890797f9)** · [Release notes](https://github.com/florence130/Moniqi.Practice/releases/tag/v1.0.2.0) · [Player guide](Tools/PracticeConsole/首次使用.txt). This desktop refresh adds a domestic CN launcher download, progress reporting and automatic failover. The plugin display name is `塔塔露帮手`. The assembly and loader ID are `tataruhelper`, and the primary command is `/tataruhelper`. [DEPRECATED] The `Moniqi.Practice` plugin directory is retired during upgrade. The `/moniqi` alias, the repository URL, desktop executable and IPC protocols remain compatible.

塔塔露帮手 pairs a CN Final Fantasy XIV practice plugin (`tataruhelper.dll`, Dalamud API 15) with a Windows desktop console (`MoniqiConsole.exe`, WPF .NET Framework 4.8). It supports local practice in an inn, AI teammates and multiplayer rooms.

2026-12-16 · The [1.0 scope](Sources/PRODUCT-REQUIREMENTS.md) prioritizes manual play for all 21 standard jobs through the same combat system in training, Dragonsong and Eden. Player AI is optional on supported jobs. AI teammates have a narrower roster. See [current state](Sources/CURRENT-STATE.md) for open work and the [evidence ledger](Sources/DEVELOPMENT-HANDOFF.md) for version-specific results.

## 1. Key capabilities

- **Formation.** Start with `推荐` for eligible AI seats in Dragonsong and Eden. Explicit saved choices, the player job and locked seats take precedence.
- **Rooms.** The host selects the duty and phase. Use matching plugin and console builds on each machine. Configure personal controls and local ACT on each client.
- **Presentation.** Keep the Eden ice and fusion transitions, final defeat and victory music. [REMOVED] The Eden post-clear movie no longer plays.
- **Full Continuous & Phase-Select Ultimate Duties (Solo + Multiplayer Co-op with Empty-Seat AI Bots)**:
  - **Dragonsong's Reprise (`dragonsong`, Lv.90 / i605 Sync)**: Continuous `P1 -> P7` (`DragonsongRun`) and individual `P1`–`P7` phase entries with CN Mogu strategy AI, all 21 jobs calibrated to fed + full Grade X materia BiS stats (`~62.1k / ~68.4k / ~98.4k` HP), retail skyward Dragon's Eye `MapEffect`s, P3 tower-impact clone landing & `WarpStart` standing departure, and P6→P7 transformation choreography. Supports multiplayer rooms (`dragonsong.combat90` & `P2–P7`) with automatic AI bot filling for unclaimed seats.
  - **Futures Rewritten (`fru` / Eden, Lv.100 / i735 Sync)**: Continuous `P1 Fatebreaker -> P2 Usurper -> P2.5 Ice -> P3 Oracle -> P4 Joint -> P5 Pandora` (`FruEncounterScenario`) and stage entries, all 21 jobs calibrated to fed + full Grade XII materia BiS stats (`~149.1k / ~164.3k / ~234.1k–236.3k` HP) and Grade 4 Gemdraughts, retail P1 `Utopian Sky` fog concealment (`Weather 4` + `4577` cloud shroud + `Status 1621`), all phase transitions, and calibrated P4→P5 fusion & `20099` BGM drop. Supports multiplayer rooms (`fru.full` & `P2–P5`) with automatic Lv.100 AI bot filling for unclaimed seats.
  - **The Weapon's Refrain (`uwu`, Lv.70 / i375 Sync)** *(User-facing UI entry `[DEPRECATED]` / hidden as of `v0.8.8.0`; internal headless classes & `Lv.70 i375` combat contracts preserved for automated regression)*: Continuous `Garuda -> Ifrit -> Titan -> Predation/Annihilation/Suppression` with fed + melded i375 BiS profiles.
  - **Striking Dummy Training Ground (`training`)**: `1 / 3 / 5` stationary dummies or one moving dummy for rotation, gauge, and numerical verification. As of 2026-12-15 JST, manual practice defaults to the current Lv.100 job at i735 and also supports a selected Lv.90 i605 practice or synced equipment profile.
  - [DEPRECATED] The old standalone menu is no longer the entry point. The compatibility aliases toggle the practice panel.
- **Shared 21-job combat engine and supported AI policies**:
  - Executes pinned `xivintheshell` (`a880ff8721bc1f159bbadb1b8276b428f72a6fd7`) in-process via `Native/JobEngine` (Jint) + pinned BossMod `KageBLM` (`Native/BossModAdapter`) across all 21 standard combat jobs (Tanks: `PLD, WAR, DRK, GNB`; Healers: `WHM, SCH, AST, SGE`; Melee: `MNK, DRG, NIN, SAM, RPR, VPR`; Phys Ranged: `BRD, MCH, DNC`; Casters: `BLM, SMN, RDM, PCT`).
  - Shared rotation/action policy (`CombatJobActionPolicy`, `CombatRedMageActionPolicy`) synchronized between DSR (Lv.90) and Eden (Lv.100), native `JobGaugeManager` & Summoner Demi-Summon `Buddy.PetInfo.Pet->DataId` (`10 / 14 / 46 / 23`) mirroring with retail Small `/petsize` model scaling (`10% / 13% / 25% / 33%`), and global AI **Caster Mobile Cast** (`法系移动施法`, default ON) controllable live from the console.
- **Tataru's Raid Helper Desktop Console (`塔塔露帮手` / `MoniqiConsole.exe`)**:
  - Official unpacked Tataru multi-size application icon (`TataruHelper.ico`) & FFXIV `_hr1` raid banners/system/role icons paired with a frameless custom `WindowChrome` UI, custom vector `CheckBox` / `Expander` / slim `ScrollBar` / flat `ProgressBar` primitives, and 4 high-contrast two-character color themes (`暗金`, `星夜`, `墨玉`, `浅色`).
  - Streamlined newcomer-first layout (`ConsoleSimplify20261212` + `DsrP7AndStageJumpFix20261214-v0812`): direct duty/stage workflow (`副本 → 阶段开场 / 继续上次进度 → 进入场地 → 开始倒计时`), always-visible in-run seed bar (`固定种子 / 换一个 / 锁定本轮`) + one-click **`换点名`** current-stage RNG re-roll, core gameplay switches (`AI 托管`, `移动施法`, `无敌模式`, `场地指引`, `机制简述`), manual **Limit Break (`极限技`)** bar (`清空 / 1格 / 2格 / 3格 / 锁定 / 禁AI`) + `练习倍速` (`0.2x–3.0x`), 1-click 8-man formation presets, live per-bot AI switches, persistent multi-session **Pull History (`战绩历史`)** (`run-history-v1.json`, aggregate KPIs, duty/outcome filters, 8-seat meter & mistake review), FRU & DSR multiplayer room management, ACT / Cactbot / MiniParse overlay sync with 1-click live out-of-combat style preview (`预览测试`: `bars`, `compact`, `MopiMopi2`, `Ikegami`, `kagerou`, `horizoverlay`, `Skyline`, `Ember`, `ZeffUI`, and custom HTTPS), and zero-setup clean-machine deployment.

---

## 2. Quick Start

### 2.1 End-User / Local Practice Launch

**Updates (2026-12-19 JST).** In **消息中心**, choose **检查更新** to see the available version and **立即更新** to install it outside a practice or room. The console restarts itself. Restart the practice client separately to load the new plugin. From 1.0.2 onward, **更新笔记** also shows the current desktop release offline. Earlier announcements are under **历史消息**.

1. Launch `塔塔露帮手.cmd` (or `启动模拟器.cmd`) from the repository root, or extract `Builds/Moniqi-Practice-Windows.zip` and run `MoniqiConsole.exe` (**塔塔露帮手**).
2. Open **环境设置**, confirm or select your CN `ffxiv_dx11.exe` installation (auto-detected on startup when installed in standard paths), and click **一键检查更新** to verify executable compatibility and automatically deploy the selected compatible `tataruhelper` and Dalamud versions, the portable x64 `.NET 10` runtime, and any newer console bundle.
3. Start the client via **练习登录** (pre-configured with `GamePath` and Dalamud `EntryPoint` enabled) or **免登录启动** (local offline practice world with automatic `Dalamud.Injector.exe` entrypoint injection), and enter any inn room (**旅馆房间**).
4. Once the console top bar reports **● 已连接**:
   - Select a duty (`龙诗绝境战`, `伊甸绝境战`, or `木人练习场`) and click **进入场地** (or open **联机房间** to host/join a FRU or DSR co-op room with AI bots filling any unclaimed seats).
   - Configure your practice job, mechanic seat (`MT/ST/H1/H2/D1–D4`), 7 AI teammates, Dancer partner, and core switches (`AI 托管`, `移动施法`, `无敌模式`, `场地指引`).
   - Choose the opening in the game panel or use **开始练习** on the desktop. Open the panel with `/tataruhelper` and press **开始倒计时**. Duties wait for a 15-second pull. After a wipe they return to the chosen opening and wait for another click. In a room, only the host can pull after all clients enter. Training starts immediately.
   - Use **返回所选开场** to repeat the entry, **返回准备** to change the setup, or **返回旅馆** to end the run. Confirm restoration of the original job, gauge and maximum HP.
   - Upgrade from 0.x using **一键检查更新**. Run it again after the desktop restarts or extract a new Windows bundle. Restart the practice client for the new loader identity. Existing settings and Dragonsong progress are copied only when their new destinations are absent.

> **Summoner (2026-12-17 JST)**: Distinguish an existing inn Carbuncle, a practice pet and the actor emitting a timed summon hit. Verify the selected job, level and session; the pet icon alone does not prove a successful attack. [DEPRECATED] Assuming automatic pre-summoning and identical pet behavior in every mode.

---

## 3. Repository directory structure

```text
E:\moniqi
├── AGENTS.md / CLAUDE.md              # Contributor & AI engineering rules
├── README.md                          # Project overview & quick start (this file)
├── 塔塔露帮手.cmd / 启动模拟器.cmd        # Launches Builds\PracticeConsole\MoniqiConsole.exe (塔塔露帮手)
│
├── Native/                            # Core in-client C# plugin, engines, and shared IPC protocol
│   ├── build.ps1                      # Single-path tataruhelper.dll builder entry
│   ├── start-online-cn.ps1            # CN Dalamud profile & loader guard script
│   ├── Shared/ControlProtocol/        # Shared Named Pipe v2 IPC contract & transport (net48 + net10.0)
│   │   ├── ControlContract.cs         # Moniqi.Client.v2 DTOs, capabilities, and pipe naming
│   │   ├── ControlClient.cs           # Async polling & at-most-once command client
│   │   ├── ControlFraming.cs          # 4-byte LE length-prefixed UTF-8 framing (<= 256 KB)
│   │   ├── GameConnectionDiagnostics.cs
│   │   └── LocalPipeSecurity.cs       # CurrentUserOnly + NetworkSid-deny DACL & ERROR_PIPE_LOCAL peer check
│   ├── JobEngine/                     # Moniqi.JobEngine.dll (Jint wrapper + Generated/job-engine.js)
│   ├── BossModAdapter/                # Moniqi.BossModAdapter.dll (pinned BossMod KageBLM Lv.90 adapter)
│   └── Runtime/                       # Main AnoMech CN solution (AnoMech.sln)
│       ├── AGENTS.md                  # Sim vs Native boundary & scenario authoring conventions
│       ├── AnoMech/                   # Compiles to tataruhelper.dll
│       │   ├── Cn/                    # CN client version/hash binding (cn-client-build.json)
│       │   ├── Control/               # ControlPipeServer, ControlRuntime, ClientCombatRuntime, Player/NPC AI
│       │   ├── Core/                  # Pure simulation & combat core + Native boundary
│       │   │   ├── Combat/            # 21-job model bridge, action policies, damage/heal/shield/pet settlement
│       │   │   ├── EnemyActions/      # Boss cast/omen/damage resolution & IDutyNumbers
│       │   │   ├── Game/              # Game loop, EventScheduler, Movement, Party, MechanicTeaching
│       │   │   ├── Map/               # Arena bounds, Deathwall, Weather, Waymarks
│       │   │   ├── SimObjects/        # SimWorld, SimPlayer, SimPartyNpc, SimEnemy, SimCast, SimStatus, SimTether
│       │   │   ├── UserActions/       # Native UseAction hooks (yields state when OwnsJobState == true)
│       │   │   └── Native/            # Interfaces/ (Sim boundary) vs Implementations/ (FFXIVClientStructs/hooks)
│       │   ├── Multiplayer/           # Room synchronization and per-client routing
│       │   ├── Scenarios/             # Dragonsong (90), Fru (100), Uwu (70), Training, Top, Ucob, Umad, Dsr (legacy)
│       │   └── Windows/               # ImGui overlays (teaching and debug UI)
│       ├── AnoMech.Relay/             # Multiplayer relay protocol & room server library
│       ├── AnoMech.Relay.Host/        # Standalone relay server executable + Dockerfile
│       └── tests/                     # AnoMech.Tests (headless FakeGame NUnit suite) & AnoMech.Relay.Tests
│
├── Sources/                           # Architecture docs, embedded combat/duty JSON specs, & pinned upstream
│   ├── CURRENT-STATE.md               # Current work, open issues and last recorded freeze
│   ├── PRODUCT-REQUIREMENTS.md        # 1.0 scope and control modes
│   ├── ENCOUNTER-ACCEPTANCE.md        # Formal evidence procedure
│   ├── DEVELOPMENT.md                 # Architecture, module/interface boundaries & developer onboarding guide
│   ├── DEVELOPMENT-HANDOFF.md         # Candidate receipts, 21-job BiS tables and historical notes
│   ├── ACTIVE-DEVELOPMENT-PLAN.md     # Priorities, shared combat rules and verification stages
│   ├── Combat/
│   │   ├── Rules/cn-2026.10.06/       # Versioned JSON combat rules embedded into tataruhelper.dll
│   │   ├── External/xivintheshell/    # Pinned upstream 21-job simulation source (a880ff87...)
│   │   ├── all-jobs-npc605-profiles-v4.json
│   │   └── cn-action-catalog.json
│   └── Encounters/
│       ├── Fru/                       # party-100-v1.json, party-inputs-100-v1.json.gz, retail-evidence-v1.json
│       ├── Uwu/                       # stat-frames-70-v1.json, weapon-reference-375-v1.json, party-70-v1.json
│       └── DSR/                       # DSR timing & environment reference data
│
├── Tools/                             # Desktop UI, CLI, engine bundler, and regression/field harnesses
│   ├── PracticeConsole/               # WPF .NET 4.8 desktop application (MoniqiConsole.exe)
│   ├── ControlBridgeCli/              # .NET 10 CLI for Moniqi.Client.v2 + Verify-EncounterFieldRun.ps1
│   ├── ControlBridgeTests/            # Named Pipe & ControlContract NUnit suite
│   ├── ControlClientTests/            # ControlClient transport & reconnection tests
│   ├── encounter-validation/          # test-encounter-core.ps1 & continuous pull auditors
│   ├── JobEngineBuild/                # Node/esbuild bundler compiling xivintheshell -> job-engine.js
│   ├── AnoMechReuse/                  # SinglePath.targets & Build-SinglePathCandidate.ps1
│   ├── LoaderChecks/                  # 14 read-only Dalamud profile & loader safety checks
│   ├── FruCheckpoint/                 # Deterministic 40ms offline save/resume runner for Eden FRU
│   ├── dsr-timeline/                  # FFLogs DSR party-plan & timeline tools
│   ├── NativeHostCN/                  # Pinned CN Dalamud SDK binaries for offline compilation
│   ├── build-practice-console.ps1     # Master packaging script -> Moniqi-Practice-Windows.zip
│   └── Use-ProjectCache.ps1           # Redirects TEMP/NuGet/dotnet/npm caches to data drive (F:\MoniqiCache)
│
└── Builds/                            # Local builds, review candidates and packaged outputs
    ├── Moniqi-Practice-Windows.zip    # Complete Windows player distribution archive
    ├── PracticeConsole/               # MoniqiConsole.exe + tataruhelper.zip
    ├── practice-updates/              # Local/GitHub update feed descriptors & hashed plugin packages
    └── NativePractice/                # Single-path dev plugin staging directory
```

---

## 4. Build, Test & Packaging Quick Reference

Always initialize the non-OS-drive cache first in every PowerShell session:

```powershell
. E:\moniqi\Tools\Use-ProjectCache.ps1
```

### 4.1 Build & Package Full Windows Release (`tataruhelper.dll` + `MoniqiConsole.exe`)

2026-12-18 JST · From the repository root, point the builder at a local copy of the matching CN framework. Use PowerShell 7 with the .NET 10 SDK on PATH. Set `MONIQI_CACHE_ROOT` to a data drive when needed.

```powershell
. ./Tools/Use-ProjectCache.ps1
$framework = Join-Path $env:LOCALAPPDATA 'Moniqi/Console/PracticeClient/moniqi-framework/15.0.4.2'
& ./Tools/build-practice-console.ps1 -FrameworkDirectory $framework
```

Publish `Moniqi-Practice-Windows.zip` and `tataruhelper.zip` under the release tag. After both assets are available, publish the generated plugin index, immutable package directories and per-game feed together on the `updates` branch. Keep previous packages available. The official feed preserves the two 0.x plugin descriptions for old readers. The newer 0.x self-updater receives the 1.0 Windows bundle. Current clients select `tataruHelperRelease`. A standalone custom feed can provide the current descriptor directly. [DEPRECATED] Diagnostic builds cannot qualify for a playable release.

### 4.2 Run Named Pipe & Control Protocol Suite (development build)
```powershell
dotnet test E:\moniqi\Tools\ControlBridgeTests\ControlBridgeTests.csproj -c Release
```

### 4.3 Run Shared Encounter Core Regression (Frozen Candidate)

For formal verification follow the [stage rules](Sources/ACTIVE-DEVELOPMENT-PLAN.md#verification-by-change-and-stage). Use the frozen script, test assemblies and matching plugin, not the rebuilding command in §4.2. Substitute the actual installed game path and frozen paths.
```powershell
$env:MONIQI_INSTALLED_CN_SQPACK = '<installed-game>\game\sqpack'
dotnet vstest '<frozen-build-dir>\bridge\ControlBridgeTests.dll' -- NUnit.NumberOfTestWorkers=0
& '<frozen-build-dir>\src\Tools\encounter-validation\test-encounter-core.ps1' `
  -TestAssembly '<frozen-build-dir>\runtime\AnoMech.Tests.dll' `
  -ResultsDirectory '<frozen-build-dir>\results-core'
```

### 4.4 Rebuild Embedded 21-Job JavaScript Bundle (Only After `Tools/JobEngineBuild` Changes)
```powershell
node E:\moniqi\Tools\JobEngineBuild\build.cjs
node E:\moniqi\Tools\JobEngineBuild\verify-additive-rules.cjs
```

---

## 5. Documentation index

Start with [workspace instructions](AGENTS.md). See the [owner map](Sources/CHANGE-MAP.md) for symptom-specific source and test entry points. Use the following references as needed.

| Document | Purpose |
| --- | --- |
| [Product requirements](Sources/PRODUCT-REQUIREMENTS.md) | Release priorities, manual jobs, AI scope and multiplayer behavior |
| [Active plan](Sources/ACTIVE-DEVELOPMENT-PLAN.md) | Work order, shared encounter rules and verification stages |
| [Architecture](Sources/DEVELOPMENT.md) | Ownership, module boundaries, IPC and developer guidance |
| [Runtime rules](Native/Runtime/AGENTS.md) | Simulation, scenario authoring and tests |
| [Encounter acceptance](Sources/ENCOUNTER-ACCEPTANCE.md) | Formal offline and field verification procedures |
| [Engineering evidence](Sources/DEVELOPMENT-HANDOFF.md) | Frozen versions, test receipts, numerical tables and history |
