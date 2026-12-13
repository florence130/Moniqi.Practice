# AnoMech intact CN build candidate

Current runtime result (2026-10-25): the0.8 fork is deployed at the original `Builds/NativePractice` path. PID52172 entered UCOB733 from inn990, ran Exaflares twice with a same-stay reset, and returned to990 in the same process. The user confirmed boss/party/effects and normal movement/Physick after return. This is a verified native mechanic slice and restoration, not full encounter or all-job completion. See `Evidence/native-online/anomech-live-v080.json` for exact scope and receipts. Earlier offline-only statements below describe the original build stage.

Upstream: `anomek/AnoMech@5d5dce2309efafae0338099e17f0fd5007eddf04`.

The initial unmodified upstream build compiled the entire native plugin and relay dependency against the existing CN Dalamud and FFXIVClientStructs assemblies. No per-action rewrite or custom actor facade was needed. `upstream.zip` preserves that baseline; `source/AnoMech-<commit>` now contains the CN fork changes described below.

Run `./Build-CnCandidate.ps1 -TestExaflares` from PowerShell. It uses the workspace's .NET 10 SDK, explicitly pins the CN reference directory, and writes only the independent `build` and `test-build` folders. Restore source from the retained `upstream.zip` when needed. The first restore needs NuGet; upstream tests download 13 pinned English datamining sheets on first execution and cache them under their `obj` directory.

## Actual results

- Full plugin build: 0 errors, 1 upstream nullable warning at `UltimateSuppressionScenario.cs:424`; 18.27 seconds after restore.
- Exaflares scenario tests: 12 passed, 0 failed, 0 skipped; 838 ms test execution. Includes wall deaths, first and rolling eruption deaths, snapshot timing and safe burned lanes.
- Complete catalog AI smoke test: 33 scenario/strategy cases passed, 0 failed; one random seed per case, 7 seconds. This is not exhaustive seed coverage.
- Logs and TRX files are retained beside this document and in `test-results`.

This is a compile/headless candidate, not a deployed plugin. Headless scenarios use fake native services and upstream pinned datamining. They do not prove CN effects, actor pool, native hooks, maps, network isolation or teardown. No game calls, deployment, firewall changes or existing Native project edits were made here.

## Shortest integration route

Keep upstream Core, SimObjects, Scenarios, AI and UserActions together. Adapt actual CN native differences in its existing Native implementation boundary. Validate a complete existing scenario (UCOB P5 Exaflares) before expanding encounters or numerical combat. Retain the user's original single loader path at the later packaging stage rather than requiring a second plugin path. Do not insert the old type2 actor allocator between upstream CharacterManager actors and upstream confirmation.

Native entry/layout comparison is maintained separately in `Tools/NativeActionBridgeCandidateTests/cn-migration-inventory.json`; successful compilation does not substitute for that evidence or runtime validation.

`Build-SinglePathCandidate.ps1` builds a separate 0.8.0 `single-path-candidate/Moniqi.Practice.dll` package. `SinglePath.targets` conditions assembly identity/version on the plugin project only, so the relay retains `AnoMech.Relay.dll`. The manifest retains Anomek's authorship and upstream URL. The fork adds exact process/build binding, CN transport/restore changes and local Framework control. This candidate has not replaced the existing loader files and is not runtime approved.

Before any native construction, the plugin checks the exact game executable SHA256, adjacent `ffxivgame.ver`, loaded FFCS assembly SHA256 and assembly version, and the loaded Dalamud assembly SHA256. The old automatic foreign opcode download is disabled.

The existing bounded local command schema and filenames are reused in the plugin configuration directory: `practice-control-command.json`, receipt, and append-only ledger. Actions are now `observe`, `enter`, `run`, `reset`, `leave`; old `prepare/capture/reload/stop` requests are rejected. Requests require the current PID/start timestamp, fresh UTC validity and a unique nonce. Consumption is durable before execution. Only the Framework update polls the inbox. `enter` zones into UCOB for Exaflares without starting; `run` requires that zone already entered and routes the existing RunController with AI strategy 0 and seed 1; reset/leave also use that controller. Submitted asynchronous requests are not reported as confirmed final state: use `observe` for current session state. Chat commands remain `/ano` and `/anomech` and are scheduled on Framework.

`control-tests/CnControlTests.csproj` exercises build-binding rejection and local command validation/consumption without native calls. This does not test native entry or restoration.

The CN fork's combined regression ran 64 tests successfully (`test-results/cn-integrated.trx`): catalog strategy cases, Exaflares, instance lifecycle and frozen keepalive policy. The separate build/control suite passed 24 checks. `clientstate-field.json` records the pinned Dalamud metadata: the plugin-scoped service has a read-only TerritoryType property and a `clientStateService` field pointing to the underlying writable service.

## License and provenance

Upstream declares **AGPL-3.0-or-later** in its project and includes `LICENSE.md`; both are preserved, as are authorship and source. The candidate has not been redistributed or published. Future distribution must preserve applicable notices and corresponding source obligations. `manifest.json` records the archive, reference and artifact hashes. No claim of clean-room authorship is made.
