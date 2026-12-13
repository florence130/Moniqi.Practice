# Moniqi — FFXIV Client-Side Ultimate Raid Simulator & Practice Console

Moniqi is an in-client Final Fantasy XIV ultimate-raid practice simulator (`Moniqi.Practice.dll`, Dalamud API 15, CN client `2026.11.25.0000.0000`) paired with a lightweight FFXIV-themed Windows desktop cockpit (`MoniqiConsole.exe`, WPF `.NET Framework 4.8`). It spawns client-contained boss, helper, and party `BattleChara` / `EventObj` actors inside a local inn container while blocking outbound duty traffic, allowing solo players (with 7 AI teammates and optional full Player AI) or host-authoritative multiplayer rooms to practice complete ultimate encounters with retail-calibrated mechanics, VFX/BGM/timelines, and 21-job source-engine combat.

---

## 1. Key Capabilities (As of `2026-12-14`, `v0.8.7.0`)

- **Full Continuous & Phase-Select Ultimate Duties**:
  - **Dragonsong's Reprise (`dragonsong`, Lv.90 / i605 Sync)**: Continuous `P1 -> P7` (`DragonsongRun`) and individual `P1`–`P7` phase entries with CN Mogu strategy AI, all 21 jobs calibrated to fed + full Grade X materia BiS stats (`~62.1k / ~68.4k / ~98.4k` HP).
  - **Futures Rewritten (`fru` / Eden, Lv.100 / i735 Sync)**: Continuous `P1 Fatebreaker -> P2 Usurper -> P2.5 Ice -> P3 Oracle -> P4 Joint -> P5 Pandora` (`FruEncounterScenario`) and stage/slice entries, all 21 jobs calibrated to fed + full Grade XII materia BiS stats (`~149.1k / ~164.3k / ~234.1k–236.3k` HP) and Grade 4 Gemdraughts.
  - **The Weapon's Refrain (`uwu`, Lv.70 / i375 Sync)**: Continuous `Garuda -> Ifrit -> Titan -> Predation/Annihilation/Suppression` with fed + melded i375 BiS profiles.
  - **Striking Dummy Training Ground (`training`)**: `1 / 3 / 5` striking dummies for rotation, gauge, and numerical verification.
  - **Standalone Mechanic Slices (`/anomech`)**: Upstream `TOP`, `UCOB`, `UMAD`, and isolated `FRU` / `UWU` mechanic drills.
- **Unified 21-Job Combat Engine & Synchronized Lv.90 / Lv.100 AI**:
  - Executes pinned `xivintheshell` (`a880ff8721bc1f159bbadb1b8276b428f72a6fd7`) in-process via `Native/JobEngine` (Jint) + pinned BossMod `KageBLM` (`Native/BossModAdapter`) across all 21 standard combat jobs (Tanks: `PLD, WAR, DRK, GNB`; Healers: `WHM, SCH, AST, SGE`; Melee: `MNK, DRG, NIN, SAM, RPR, VPR`; Phys Ranged: `BRD, MCH, DNC`; Casters: `BLM, SMN, RDM, PCT`).
  - Shared rotation/action policy (`CombatJobActionPolicy`, `CombatRedMageActionPolicy`) synchronized between DSR (Lv.90) and Eden (Lv.100), full native `JobGaugeManager` & Summoner Demi-Summon `Buddy.PetInfo.Pet->DataId` (`10 / 14 / 46 / 23`) mirroring, and global AI **Caster Mobile Cast** (`法系移动施法`, default ON) controllable live from the console.
- **Tataru's Raid Helper Desktop Console (`塔塔露帮手` / `MoniqiConsole.exe`)**:
  - Official unpacked Tataru multi-size application icon (`TataruHelper.ico`) & FFXIV `_hr1` raid banners/system/role icons paired with a frameless custom `WindowChrome` UI, custom vector `CheckBox` / `Expander` / slim `ScrollBar` / flat `ProgressBar` primitives, and 4 high-contrast two-character color themes (`暗金`, `星夜`, `墨玉`, `浅色`).
  - Streamlined newcomer-first layout (`ConsoleSimplify20261212` + `ZeroSetupRelease20261214-v0870`): direct duty/stage workflow (`副本 -> 阶段开场 / 继续上次进度 -> 进入场地 -> ▶ 开始`), core gameplay switches (`AI 托管`, `移动施法`, `无敌模式`, `场地指引`, `机制简述`) + `练习倍速` (`0.2x–3.0x`), 1-click 8-man formation presets, live per-bot AI switches, 8-seat run history & mistake review, ACT / Cactbot / MiniParse overlay sync (`bars`, `compact`, `kagerou`, `horizoverlay`, `Skyline`, `Ember`, `ZeffUI`, and custom HTTPS), and zero-setup clean-machine deployment (single-drive `C:` cache fallback, automatic CN client path detection, portable x64 `.NET 10` runtime & Dalamud `15.0.4.2` provisioning, `launcherConfigV3.json` auto-seeding, HTTPS GitHub mirror fallbacks, in-place console self-update, and automatic Dalamud entrypoint injection in `免登录启动` local practice mode).

---

## 2. Quick Start

### 2.1 End-User / Local Practice Launch
1. Launch `塔塔露帮手.cmd` (or `启动模拟器.cmd`) from the repository root, or extract `Builds/Moniqi-Practice-Windows.zip` and run `MoniqiConsole.exe` (**塔塔露帮手**).
2. Open **环境设置**, confirm or select your CN `ffxiv_dx11.exe` installation (auto-detected on startup when installed in standard paths), and click **一键检查更新** to verify executable compatibility and automatically deploy `Moniqi.Practice` (`0.8.7.0`), Dalamud (`15.0.4.2`), the portable x64 `.NET 10` runtime, and any newer console bundle.
3. Start the client via **练习登录** (pre-configured with `GamePath` and Dalamud `EntryPoint` enabled) or **免登录启动** (local offline practice world with automatic `Dalamud.Injector.exe` entrypoint injection), and enter any inn room (**旅馆房间**).
4. Once the console top bar reports **● 已连接**:
   - Select a duty (`龙诗绝境战`, `伊甸绝境战`, `神兵绝境战`, or `木人练习场`) and click **进入场地**.
   - Configure your practice job, mechanic seat (`MT/ST/H1/H2/D1–D4`), 7 AI teammates, Dancer partner, and core switches (`AI 托管`, `移动施法`, `无敌模式`, `场地指引`).
   - Click **▶ 开始** (or `切阶段` / `重开` / `返回准备` at any time). Clicking **退出** restores your original inn state, job, gauge, and MaxHP cleanly.

> **Summoner Note (Lv.70 / Lv.90 / Lv.100)**: Entering any duty from the inn while equipped as Summoner automatically pre-summons Carbuncle (`25798`) before containment. Even if entering without an inn pet (or switching to `PracticeJob` Summoner 90 in-arena), casting `Summon Carbuncle` inside the arena automatically mirrors the owned pet (`EntityId`, vitals, and `DataId` `23 / 10 / 14 / 46`) into `UIState.Buddy.PetInfo` across Carbuncle, Solar Bahamut, Bahamut, Three Primals, and Phoenix, and restores the exact pre-session `PetInfo` baseline on exit.

---

## 3. Repository Directory Structure (Cleaned `2026-12-11`)

```text
E:\moniqi
├── AGENTS.md / CLAUDE.md              # Contributor & AI engineering rules
├── README.md                          # Project overview & quick start (this file)
├── 塔塔露帮手.cmd / 启动模拟器.cmd        # Launches Builds\PracticeConsole\MoniqiConsole.exe (塔塔露帮手)
│
├── Native/                            # Core in-client C# plugin, engines, and shared IPC protocol
│   ├── build.ps1                      # Single-path Moniqi.Practice.dll builder entry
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
│       ├── AnoMech/                   # Compiles to Moniqi.Practice.dll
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
│       │   ├── Multiplayer/           # Host-authoritative room sync client/host
│       │   ├── Scenarios/             # Dragonsong (90), Fru (100), Uwu (70), Training, Top, Ucob, Umad, Dsr (legacy)
│       │   └── Windows/               # ImGui overlays (teaching, Eden 3560 cutscene player, debug UI)
│       ├── AnoMech.Relay/             # Multiplayer relay protocol & room server library
│       ├── AnoMech.Relay.Host/        # Standalone relay server executable + Dockerfile
│       └── tests/                     # AnoMech.Tests (headless FakeGame NUnit suite) & AnoMech.Relay.Tests
│
├── Sources/                           # Architecture docs, embedded combat/duty JSON specs, & pinned upstream
│   ├── DEVELOPMENT.md                 # Architecture, module/interface boundaries & developer onboarding guide
│   ├── DEVELOPMENT-HANDOFF.md         # Current release hashes, 21-job BiS tables, dated changelog & deprecations
│   ├── ACTIVE-DEVELOPMENT-PLAN.md     # Permanent shared encounter acceptance spec & active verification gates
│   ├── Combat/
│   │   ├── Rules/cn-2026.10.06/       # Versioned JSON combat rules embedded into Moniqi.Practice.dll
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
│   ├── ControlBridgeTests/            # 118-case Named Pipe & ControlContract NUnit suite
│   ├── ControlClientTests/            # ControlClient transport & reconnection tests
│   ├── encounter-validation/          # test-encounter-core.ps1 (516-case core gate) & continuous pull auditors
│   ├── JobEngineBuild/                # Node/esbuild bundler compiling xivintheshell -> job-engine.js
│   ├── AnoMechReuse/                  # SinglePath.targets & Build-SinglePathCandidate.ps1
│   ├── LoaderChecks/                  # 14 read-only Dalamud profile & loader safety checks
│   ├── FruCheckpoint/                 # Deterministic 40ms offline save/resume runner for Eden FRU
│   ├── dsr-timeline/                  # FFLogs DSR party-plan & timeline tools
│   ├── NativeHostCN/                  # Pinned CN Dalamud SDK binaries for offline compilation
│   ├── build-practice-console.ps1     # Master packaging script -> Moniqi-Practice-Windows.zip
│   └── Use-ProjectCache.ps1           # Redirects TEMP/NuGet/dotnet/npm caches to data drive (F:\MoniqiCache)
│
└── Builds/                            # Active packaged outputs only (historical candidates purged 2026-12-11)
    ├── Moniqi-Practice-Windows.zip    # Complete Windows player distribution archive
    ├── PracticeConsole/               # MoniqiConsole.exe + Moniqi.Practice.zip
    ├── practice-updates/              # Local/GitHub update feed descriptors & hashed plugin packages
    └── NativePractice/                # Single-path dev plugin staging directory
```

---

## 4. Build, Test & Packaging Quick Reference

Always initialize the non-OS-drive cache first in every PowerShell session:

```powershell
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass
. E:\moniqi\Tools\Use-ProjectCache.ps1
```

### 4.1 Build & Package Full Windows Release (`Moniqi.Practice.dll` + `MoniqiConsole.exe`)
```powershell
& E:\moniqi\Tools\build-practice-console.ps1 `
  -FrameworkDirectory 'C:\Users\17408\AppData\Local\Moniqi\Console\PracticeClient\moniqi-framework\15.0.4.2' `
  -DiagnosticBuild
```
*(Omit `-DiagnosticBuild` when `cn-client-build.json` `ExecutableSha256` equals `KeepaliveReference.ExecutableSha256` for public release distribution.)*

### 4.2 Run Named Pipe & Control Protocol Suite (`118` Tests)
```powershell
dotnet test E:\moniqi\Tools\ControlBridgeTests\ControlBridgeTests.csproj -c Release
```

### 4.3 Run Shared Encounter Core Regression (`516` Tests, Zero Skips)
```powershell
$env:MONIQI_INSTALLED_CN_SQPACK = 'D:\ffxivsd\ff14_sd\game\sqpack'
& E:\moniqi\Tools\encounter-validation\test-encounter-core.ps1 `
  -TestAssembly '<frozen-build-dir>\AnoMech.Tests.dll' `
  -ResultsDirectory '<frozen-build-dir>\results-core'
```

### 4.4 Rebuild Embedded 21-Job JavaScript Bundle (Only After `Tools/JobEngineBuild` Changes)
```powershell
node E:\moniqi\Tools\JobEngineBuild\build.cjs
node E:\moniqi\Tools\JobEngineBuild\verify-additive-rules.cjs
```

---

## 5. Documentation Index

| Document | Audience & Purpose |
|---|---|
| [Sources/DEVELOPMENT.md](Sources/DEVELOPMENT.md) | **Human Developer Onboarding & Architecture Guide**: System topology, frame loop, strict `Sim` vs `Native` module/interface boundaries, 21-job AI & numerical settlement internals, Named Pipe v2 spec, step-by-step developer cookbook, and deprecated subsystem index. |
| [Sources/DEVELOPMENT-HANDOFF.md](Sources/DEVELOPMENT-HANDOFF.md) | **Engineering State, BiS Stat Ledger & Dated Changelog (`2026-10-22` → `2026-12-11`)**: Current verified SHA-256 build receipts, complete 21-job BiS tables (`Lv.70 i375`, `Lv.90 i605`, `Lv.100 i735`), chronological changelog with dates and modifications, and explicit `[DEPRECATED]` / `[REMOVED]` ledger. |
| [Sources/ACTIVE-DEVELOPMENT-PLAN.md](Sources/ACTIVE-DEVELOPMENT-PLAN.md) | **Shared Acceptance Contract & Verification Roadmap**: Permanent 10-point encounter acceptance rules (§1), active in-game verification checklist (§2), and archived milestone summary (§3). |
| [Native/Runtime/AGENTS.md](Native/Runtime/AGENTS.md) | **Simulation & Scenario Authoring Rules**: `ISimObject` lifecycle, `EventScheduler` timeline conventions, `*Ai.cs` zero-comment rule, and headless `FakeGame` testing patterns. |
