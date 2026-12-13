# DNC En Avant movement boundary

En Avant's installed CN Action 16010 describes a quick forward movement of 10 yalms and says it cannot be activated while bound. The same export marks the action as affecting position. The official [Dancer job guide](https://na.finalfantasyxiv.com/jobguide/dancer/) identifies the PvE action and its 10-yalm forward dash. These establish direction, nominal distance, and the bound restriction.

The pinned job model at `a880ff8721bc1f159bbadb1b8276b428f72a6fd7`, `src/Game/Jobs/DNC.ts`, models En Avant's 30-second cooldown, trait-dependent charges, and animation lock. It has no position, movement event, duration, or collision callback. The installed action data likewise has no effect row describing a trajectory or collision response.

The local motion layer can represent scripted pushes, slides, and teleports, but each is a different observed presentation contract. Scripted pushes require a duration and move the full requested distance; the only local distance clamp is a scenario-configured circular stop boundary for NPC knockbacks. It does not model ordinary wall or obstacle collision. Choosing any of these for En Avant would invent duration, movement presentation, and collision behavior. Therefore En Avant currently retains its source cooldown/charge behavior without a simulated forced displacement.

## Evidence and remaining work

- Installed CN export: `Sources/Combat/cn-player-actions.raw.json`, Action 16010, including `AffectsPosition`, 30-second recast, and the 10-yalm/bound description; `Sources/Combat/cn-action-catalog.json` has no effect rows for this action.
- Official guide: https://na.finalfantasyxiv.com/jobguide/dancer/ . The PvE En Avant entry says “Quickly dash 10 yalms forward” and “Cannot be executed while bound.”
- Pinned source: `Sources/Combat/External/xivintheshell/src/Game/Jobs/DNC.ts`, `makeAbility_DNC("EN_AVANT", ...)`; cooldown and charge state only.
- The local forced-movement contracts are in `Native/Runtime/AnoMech/Core/Game/Motion/ForcedMove.cs` and `SimulatedMotion.cs`. They do not provide a general collision-aware dash contract.

An implementation needs evidence for the movement duration/presentation and stopping behavior against walls, arena boundaries, and intervening actors, plus the appropriate player/bot/NPC delivery. No movement adapter or movement-specific test is added until those semantics are established.

## Empirical measurement checklist

Use an idle client on a flat, open surface with a visible ground grid or fixed landmarks. Record the actor's facing and position at the action request, first displacement, and settled position. Repeat with at least four headings and both near-zero and ordinary running speed. This separates a fixed 10-yalm forward vector from facing, input-motion, and animation timing effects.

Repeat with the same starting pose facing a wall at several known clearances, then with a narrow obstacle and a nearby arena boundary. Record whether movement stops at contact, shortens by actor radius, passes through, or is rejected. Do not infer wall behavior from the local scenario-radius knockback clamp.

Check the bound restriction with a known movement-locking status and verify that a denied attempt consumes neither a charge nor cooldown. Check the level 50 and level 78 charge counts separately, and record the recast shown after one use and after multiple charges. The guide and source predict two charges upgraded to three, but a probe should confirm the installed CN build.

For each accepted use, capture video with frame timestamps and a local position readback if available. Measure displacement over time, not only the final position; retain raw clips and position samples. A movement adapter should be considered only after repeated trials agree on start/stop timing, settled distance, obstacle/boundary response, and how player, bot, and NPC actors are presented. If those actor classes differ, keep the resulting contracts separate.
