# Client control CLI

`--validate-practice-adlo` is a bounded development probe for owned running SCH90 practice. It permits at most two actual native Adloquium inputs on the owned WAR and exposes no arbitrary action/target/HP parameters. `Verify-DsrNativeFlow.ps1 -VerifyPracticeAdlo` selects the explicit SCH benchmark, validates cast completion, exact900-MP debit, paired sourced barrier and HUD, continuation of the shielded NPC's attack loop, and a second existing-barrier refusal with no new heal/debit/refresh. It leaves and restores the original job/state and controls. This is ordinary noncritical NPC-target coverage; retail reapplication, self targets, Recitation and ET remain unsupported. Evidence is indexed by `Evidence/native-online/player-adloquium-followup-20261026.json`.

This client connects to the actual `Moniqi.Client.v2` plugin pipe. Its default operation only reads status; explicit flags submit the requested runtime operation. All output lines are the actual JSON responses. Commands are submitted once; a timeout reports an unknown outcome and prints the command ID for an explicit receipt query.

Build with the pinned SDK and an isolated artifacts directory:

```powershell
& Tools/vendor/dotnet-sdk10/dotnet.exe build Tools/ControlBridgeCli/ControlBridgeCli.csproj --artifacts-path Builds/ControlBridgeValidation/cli
```

Run `ControlBridgeCli.dll` from the resulting `bin/ControlBridgeCli/debug/` folder:

```powershell
& Tools/vendor/dotnet-sdk10/dotnet.exe Builds/ControlBridgeValidation/cli/bin/ControlBridgeCli/debug/ControlBridgeCli.dll status
& Tools/vendor/dotnet-sdk10/dotnet.exe Builds/ControlBridgeValidation/cli/bin/ControlBridgeCli/debug/ControlBridgeCli.dll --set-speed 1
& Tools/vendor/dotnet-sdk10/dotnet.exe Builds/ControlBridgeValidation/cli/bin/ControlBridgeCli/debug/ControlBridgeCli.dll --set-invincible false
& Tools/vendor/dotnet-sdk10/dotnet.exe Builds/ControlBridgeValidation/cli/bin/ControlBridgeCli/debug/ControlBridgeCli.dll --receipt COMMAND-GUID
```

Read the original snapshot values before any setting round trip and restore them with separate commands. Disconnecting only closes this control connection. Exit codes: 0 successful response or completed command, 1 pre-submit failure, 2 rejected/failed command or query, 3 unknown command outcome. `--pipe NAME` supports an isolated loopback test server; it does not enable a second runtime.

`--validate-npc-healing` submits the fixed `validateNpcHealing` reference-validation command. It accepts no damage, HP or target parameter. The plugin only advertises `command.validateNpcHealing` while its controlled local P1 fixture is available; execution rechecks the runtime guard. The terminal receipt message preserves the plugin's structured source/prediction/confirmation result. This synthetic validation is separate from calibrated DSR attack damage. A timeout remains unknown and must be queried by command ID, never resubmitted.

`--validate-npc-defense` similarly submits the fixed `validateNpcDefense` development command only while `command.validateNpcDefense` is available. It accepts no shield, damage, HP or target parameter. Its structured terminal receipt describes the controlled shield/Rampart components and synthetic pulses; it does not claim complete skill behavior or calibrated DSR damage. Healing and defense fixtures share the runtime's one-shot guard. Unknown outcomes require receipt lookup, never replay.

`Verify-DsrNativeFlow.ps1 -VerifyHealingCombat` runs the bounded native healing check from an idle client: capture the current inn pose/HP, select unprotected practice at0.5 speed, enter/start earlyP1, apply that fixed nonlethal WAR fixture once, then independently require positive CureII and Regen HP deltas plus native status158 with the exact WHM source. The one-shot capability must disappear after submission. Finally it leaves, restores the original speed/invincibility, and captures restored native state. No player seat or NPC preset is changed. The test requires the existing default party to contain one WAR and one WHM NPC. It proves shared synthetic injury/healing settlement, not original DSR damage, complete job rotations, LOS or visible pixels.

Control-only validation (the script defaults to the FinalControlCli build):

```powershell
./Tools/ControlBridgeCli/Verify-DsrNativeFlow.ps1 -VerifyControlsOnly
```

This mode pins the expected process and runtime, enters Ready, reads and temporarily changes/restores the player seat and a same-family role-0 NPC preset before starting. It observes seven spawned NPCs, then verifies jump/restart using phase, elapsed clock, command generation and full enemy HP readback. A 0.1 clock scale preserves a fresh-spawn observation window; failed readback is a failure, not assumed success. It does not claim MP/recast fields absent from snapshots. Finally it leaves and restores speed/invincibility. Configuration restoration failures get one additional Ready-state recovery attempt, except uncertain identical mutations are never resubmitted. Unknown command results are queried only by the same command ID.

`--practice-job 0|24|28` selects original/WHM90/SCH90 in an owned contained Ready session. The initial source scope is WHM/SCH effective90; availability comes from the actual runtime. Pending native input blocks manual changes, including restoration. This does not modify account unlocks or establish complete skill/hotbar/appearance support.

`--validate-practice-action` submits the fixed once-per-run native self-heal request only when advertised by the runtime. It accepts no action or target parameter, reads original GetActionStatus, then invokes original UseAction. Sequence/cast and independently observed shared responses are distinct evidence. Unknown outcomes require receipt lookup, never replay.

`Verify-DsrNativeFlow.ps1 -VerifyPracticeJob` runs the bounded practice-job integration from idle: captures current inn state, enters Ready, selects WHM90, confirms native identity/profile, starts local practice and requests the fixed CureII135 self-heal. It independently observes the player response, leaves and verifies original job/level/experience/vitals/pose/settings restoration. It is mutually exclusive with other verification modes. A full-health target proves no positive healing delta; the mode does not establish quest-locked jobs or complete WHM behavior.

Pure mocks, with no game commands:

```powershell
./Tools/ControlBridgeCli/Test-DsrControlVerification.ps1
./Tools/ControlBridgeCli/Test-DsrNativeFlowDriver.ps1
./Tools/ControlBridgeCli/Test-PracticeCureDriver.ps1
```

`--validate-practice-cure` is a fixed development probe in owned running WHM90 practice. The fixed sequence requests Cure120 until actual native Freecure155 appears, one free CureII135, then one normal CureII135 after consumption. The same run permits at most24 Cure requests plus one proc-gated CureII and one normal CureII after consumption; request failures consume their reservation. It captures raw native gate, baseline/contextual cost queries, MP and native Freecure before/immediately after input. It accepts no arbitrary action/target/MP/proc values and never forces a random result.

`Verify-DsrNativeFlow.ps1 -VerifyPracticeCure -MaxDurationSeconds 180` uses the same Ready override/restoration path as `-VerifyPracticeJob`, then waits for actual owned responses and sequence-matched native MP/status settlement telemetry after each input. It requires native costs400/400 for Cure,1000/0 for free CureII, and1000/1000 for the final normal CureII, with status155 consumed. Each request also requires one matching applied `PlayerManaSettlement`, exact pre/post-handler MP delta equal to the contextual cost, and no MP write for cost0. Regeneration outside this frame remains separate. A missing natural proc stays inconclusive; a refused or unresolved input stops without replay. This proves only reviewed component settlement, not the complete skill. This dedicated mode requires the new runtime and is mutually exclusive with other validation modes.

Later all-job source integration supports `--practice-job 0|JOB_ID` for all21 standard jobs at90, excluding Blue Mage. `Verify-AllPracticeJobs.ps1` validates their native identities and original typed-field restoration; `Verify-AllJobModels.ps1` observes ordinary NPC source execution. These scopes are distinct from the older healer-ledger component drivers above, which require their original settlement telemetry and do not certify the source-owned player path.

`--validate-practice-job-input` is a once-per-run native direct-damage probe selected from the active player's source-ready legal hotbar entries. It accepts no action or target override, preserves native targeting/unlock gates and records sequence admission independently of native response confirmation. `Verify-PlayerJobInputs.ps1` requires explicit process ID/start ticks, saves all receipts/readbacks, and verifies matching source/native confirmations. A refused request may leave safely only after a Framework snapshot proves unchanged used/handled sequences and no queued/casting/targeting work. An uncertain command or input stops further mutation; it is never automatically resubmitted. `Test-PlayerJobInputDriver.ps1` checks the refusal policy without accessing a process.
