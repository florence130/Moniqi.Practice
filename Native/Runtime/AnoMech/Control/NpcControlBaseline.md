# NPC control baseline and opening presets

The pinned upstream baseline is commit `5d5dce2309efafae0338099e17f0fd5007eddf04`.

| Surface | Existing capability | Product boundary |
| --- | --- | --- |
| `Windows/PartyPanelWindow.cs` | Multiplayer seat claim/release, host seat assignment/unseat, kick/ban/unban, debug AI driving the player's seat | Lobby controls; not a general NPC editor |
| `Windows/MainWindow.cs` | Local player role override, selected scenario/strategy/waymarks/seed/speed, debug AI driving the player | Player role override is distinct from selecting an NPC's job |
| `Windows/DebugMenu.cs` | BNpc/EObj spawn, action/timeline/lockon/model-state/status probes and client-field dumps | Developer inspection; arbitrary functions do not establish supported user commands |
| `Core/Game/Party/PartyPresets.cs` | Eight job presets with AF1 armor item rows | Supported source for opening roster presets |
| `Core/Game/Party/PartyCreator.cs` and `Core/Native/Implementations/BattleCharas.cs` | Duty-level spawn through `SpawnDoppel`, Tataru customization for AI seats, five job artifact armor pieces selected by duty tier and resolved via the Item sheet | Native recreation; no raw ClassJob mutation, arbitrary model selection, or inferred weapon appearance |

`NpcControlService.For(game)` retains local preferences for the lifetime of that Game. The DSR party provider is decorated with `Wrap`; both Start and Restart therefore use the selected presets. It preserves player, empty, and network seats. Presets can only replace bot seats in the same tank/healer/melee/ranged/caster family. A changed player role never converts the player into a bot.

`setNpc` operations `preset` and `job` share this service. The preset operation uses `role` (0–7) and `presetId`; the job operation can select a supported standard `classJob`. An optional actor id must still resolve to a current bot in the requested seat. The control runtime checks runtime id and generation before dispatch; the adapter increments its revision before configuration, including a possible partial regeneration failure.

Configuration requires the Framework thread, a ready local owned duty, and no active scenario. Before any party exists, completion means the opening configuration was saved, and the receipt explicitly says native creation occurs at Start. After a reset leaves a prepared party, the service rebuilds the changed seat through `World.SeatParty` and waits for the expected wrapper, packet-spawn completion, class/job/name, and visible DrawObject. Existing bot poses and the selected bot's AI setting are preserved. This is model readiness readback, not an audit of every rendered equipment field.

An active scenario keeps references to its existing actors, so changing its roster is rejected instead of silently replacing actors under mechanics or restarting the run. GUI movement, rotation, and AI controls retain their existing runtime paths. Arbitrary model ids, HP editing, arbitrary action dispatch and general appearance customization are not advertised. Numeric combat support remains the combat service's responsibility and is not inferred from a model or job change.

The separate `setPlayerRole` command saves automatic selection (-1) or one of eight seats while the owned local duty is ready and no scenario is active. The current player remains untouched; the next Start/Restart uses the existing `LocalPartyProvider.RoleOverride` path. The snapshot reports the saved preference. NPC configuration protects both the present and pending player seat. The Unity control is capability-gated and retains the same one-command/receipt semantics as other settings.

Offline validation: `Control/NpcControlServiceTests.cs` covers saved preferences, roster identity, player/empty-seat preservation, family/conflict rejection, real spawn-path replacement using the native fake, retained poses/AI, delayed model readiness, old-world rejection, and Framework/local ownership gates. No client calls, hooks, live package changes, or online deployment are part of this validation.
