# NPC Lucid Dreaming reference model

This is a source-backed candidate, not native-calibrated MP recovery. Scope is level90 WHM24/SCH28 only. No infinite MP or automatic cap refill is implemented.

Installed CN client rows were read with `Tools/vendor/ZoneFbx/ZoneFbxCLI/ReadGameSheet.dll`: Action7562, ActionTransient7562, Status1204. Raw exports are `cn-lucid-action.json`, `cn-lucid-description.json`, and `cn-lucid-status.json`. The description gives potency55 and duration21s; this alone does not prove 550MP. Status1204 is Lucid Dreaming.

Primary independent simulator reference: MIT xivintheshell commit `52d8a66e74cec15ed60137d8bfb41909cc516add`. Snapshots and license are retained in `lucid-reference/`.

- https://github.com/xivintheshell/xivintheshell/blob/52d8a66e74cec15ed60137d8bfb41909cc516add/src/Game/Jobs/RoleActions.ts : cooldown60s, application delay0.623s, resource duration21s.
- https://github.com/xivintheshell/xivintheshell/blob/52d8a66e74cec15ed60137d8bfb41909cc516add/src/Game/GameState.ts : recurring Lucid tick every3s, explicitly `mana.gain(550)`, independent tick offset. BLM Astral Fire exception exists upstream; BLM is excluded here.
- https://github.com/xivintheshell/xivintheshell/blob/52d8a66e74cec15ed60137d8bfb41909cc516add/src/Game/Skills.ts lines784–792: resource duration starts on application, not button release.

API: call `TryConfirmRelease` only after owned successful action release, with a unique execution ID and an explicitly chosen/logged independent tick phase origin. It reserves cooldown and a finite seven-tick schedule. `DrainDue` consumes each due change exactly once before caller applies it; failed application is not retried. Caller must cap recovery to actual maximum MP, check ownership/alive/current run, and report actual readback. Status display/application is the caller's responsibility. Keep the helper instance across natural phases. Restart/leave/reset must call Reset; cancelling before successful release never calls TryConfirmRelease. Dispel/death cancellation requires caller call CancelPending, which preserves cooldown and execution-ID replay protection; do not apply backlog to a resurrected or replaced actor.

Tick-at-exact-application is conservatively scheduled on the next grid point; exact boundary event ordering and the reference0.623s delay remain unvalidated on CN native. The helper does not merge Lucid's independent phase with baseline MP ticks. The caller chooses an AI activation threshold; threshold is product policy, not a native numeric fact.

