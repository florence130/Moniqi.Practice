# Unity control client v2 verification

Run with the bundled SDK: `dotnet run --project Tools/ControlClientTests/ControlClientTests.csproj -c Release`.

The production client and production framing connect to a simulated server through actual Windows named pipes. Twenty checks cover capability gating, immutable snapshots, one GUID per command, capturing the latest runtime/generation, timeout ambiguity without resubmission, reconnect receipt lookup, stale-generation suppression, terminal-receipt monotonicity, disconnect without a native stop command, mismatched request/session/version rejection, UTF-8 framing and invalid/truncated frame rejection.

The Unity shell reads the server's directory, state, actors, capabilities and receipts. NPC coordinates are scenario-local; rotation is radians. NPC move/rotate/AI buttons additionally require the matching `npc.*` capability and a bot/enemy actor. Client code neither computes encounters nor emits v1 presentation frames.

`Tools/build-workbench.ps1` produced `Builds/Console/MoniqiConsole.exe`. The actual Unity player subsequently connected to the live FF14 plugin, read the real snapshot and received a completed receipt for setting the existing speed value. Evidence: `Evidence/control-v2/unity-client-link.json`. This was a hidden connectivity run; graphical usability remains unverified. The actual v2 CLI also entered DSR968 and returned to inn990 with native territory/position restoration readback; those records do not establish full-duty combat completion.
