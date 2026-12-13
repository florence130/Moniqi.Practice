# AnoMech encounter reuse evidence

Inspected 2026-10-25. Upstream: https://github.com/anomek/AnoMech at commit `5d5dce2309efafae0338099e17f0fd5007eddf04`. Snapshots under `upstream/` are unmodified selected source files, retained with upstream `LICENSE.md` (GNU AGPL version 3). This report is source review, not a successful CN-client run or a claim of binary compatibility.

## Finding

The user's premise is correct: this is an existing native simulator with real scenario implementations, arena effects, party AI, random state, hit/failure checks and session control. Rebuilding these facilities from scratch is unnecessary. Reuse should encompass the engine and its native interface contracts, not isolated snippets of animation calls.

`AnoMech/Scenarios/ScenarioCatalog.cs:72-98` registers 25 scenario entries in five zones: Dancing Mad (9), FRU (8), TOP (5), UWU (2), UCOB (1). These are selected mechanic segments, not proof of five complete start-to-enrage encounters. A catalog entry is also not proof of equal completeness: `Umad/UmadP5ForsakenNull.cs:33` has an empty AI list and a parser-generated timeline, unlike the extensively authored scenarios.

## Concrete reusable paths

* `Core/Game/ScenarioSession.cs`: Start establishes phase/zone state, invokes zone/phase/scenario, activates user actions and music; Tick and failure events maintain status; End handles run termination. This is a stronger foundation than an unrelated one-skill diagnostic harness.
* `Core/Game/EventScheduler.cs`: a shared timed queue, relative event offsets, absolute run-start adapter, clear/reset, and declared-end detection when the queue drains.
* `Core/Game/Ai/AiManager.cs`: schedules role/slot positions, MoveTo, jitter and sprint/arrival deadlines. This is actual bot movement. Scenario AI supplies the strategy-specific placements; it is not an autonomous universal encounter solver.
* `Core/Map/MapController.cs`: native map-effect snapshots and deltas, DirectorUpdate, weather, bounded retry for asynchronous map loading and clearing pending work on unload.
* `Scenarios/Fru/P2DiamondDust/FruP2DiamondDustScenario.cs:40-110`: complete declared sequence from spawn through Diamond Dust map effect, voices, kicks, icicles, baited attacks, holy puddles, gaze/freeze, Twin Stillness/Silence and floor thaw. Its Tick additionally kills characters who enter lingering holy puddles. These are not merely visual playback rows.

## Best first port acceptance candidate

Use UCOB P5 Exaflares as a small already-authored end-to-end native scenario, followed by FRU P2 Diamond Dust to cover richer map effects and conditional mechanics. This is a portability acceptance candidate, not a substitution for the user's final encounter scope.

Important limitation discovered in the complete checkout: `Scenarios/Ucob/UcobZone.cs` explicitly says the zone still uses default P1/P3 arena geometry because switching full native layout layers for the golden P5 floor is not implemented, and records rendering dependence on the inn used to enter. `UcobActions.cs` marks the first eruption's 0.62-second damage delay as unverified. Thus this candidate is appropriate for a mechanism/AI/action pipeline closure, but not for claiming complete P5 visual fidelity or retail-perfect timing.

`UcobP5ExaflaresScenario.cs:14-23` documents the native relationship: each lane's arrow telegraph and first hit share one cast/helper; subsequent eruptions are instant casts from the same helper moved between positions. Helpers are spawned first because native actor creation is asynchronous. `Run` schedules six lanes, bot strategy, optional boss autos and despawn after the last hit. Source contains solo and multiplayer support.

`UcobP5ExaflaresScenarioTests.cs` covers arena-wall death, first and rolling eruptions in multiple orientations, damage occurring after the snapshot even if the player moves away, surviving lingering decorative flames, and surviving already-burned positions. These tests are useful upstream acceptance material; they were inspected, not executed here.

Port the dependency closure: zone/phase and replay initialization, action definitions/constants, scenario state/overrides, ScenarioSession/SimWorld/party, AiManager and native implementations of actor spawn, casts/effects, placement, status, death and map operations. Do not rewrite the Exaflare timeline into a second independent combat engine. First run the upstream scenario tests against native fakes; then validate the same scenario with the CN-native adapter. Actual native-client validation remains necessary.

## Local target mismatch and remaining gaps

The current local native pilot used territory 755 (O8S) and one Kefka actor. Upstream `UmadZone.cs:36-38` is Dancing Mad, territory **1363**, origin (100,0,100), with phase-specific weather, map-effect snapshots and director initialization. Its Kefka-named scenarios cannot be relabeled as O8S just because they share a character. FRU's catalog starts at P2; no FRU P1 or DSR scenario appears in this fixed catalog. Earlier local goals therefore still require their own authored material or another verified source.

The largest adapter issue reported by the native-bridge teammate is actor identity/lifetime: upstream uses CharacterManager-backed battle actors; the current local pilot uses a ClientObjectManager type-2 actor. Reusing the upstream engine should preserve its expected object model or explicitly adapt that boundary. Copying only ReceiveActionEffect while retaining an incompatible actor backend does not reproduce the upstream solution.

The fork still requires verification of CN client data availability, Dalamud/API/native ABI, dependencies and startup/stop ownership. These are shared porting tasks, not separate reinvention for every skill or every encounter. Keep the upstream license and attribution with reused source and preserve the appropriate source-distribution materials in a future release.

## Exact test boundary and execution handoff

`tests/AnoMech.Tests/Support/ScenarioRun.cs` installs `FakeGame`, creates the real managed `Game`, zones in and starts the real scenario with a chosen seed/strategy, then ticks at 1/60 second until completion/failure (600-second timeout). All seats initially follow AI; Takeover stops the player AI and changes position/facing for negative cases. Native rendering, actor memory and network services are fakes. Therefore this exercises actual managed timelines, strategy and hit checks but does not validate CN rendering or binary compatibility.

The test project targets net10.0-windows and references the full plugin. It copies Dalamud dependencies for the test host and downloads 13 real data sheets from pinned xivapi/ffxiv-datamining commit `d9582a624eaec69d45649366dee801c2f3a6e9b3`. The filtered execution entry is `dotnet test tests/AnoMech.Tests --filter FullyQualifiedName~UcobP5ExaflaresScenarioTests -p:DalamudLibPath=E:/moniqi/Tools/NativeHostCN/Dalamud/`. The integration agent executed Exaflares tests (12/12 passed) and ScenarioCatalogTests.SunnyDay (33/33 strategy cases passed, one random seed per case). TRX evidence is under `../integration/test-results/`. These remain headless results, not native-client validation.
