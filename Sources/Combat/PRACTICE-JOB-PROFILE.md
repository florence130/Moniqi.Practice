# Local WHM90 / SCH90 practice job profile

`PracticeJobProfile.TryGet(job, level, out profile)` supports only WHM24 and SCH28 at level90. It reuses the explicit CN i605 NPC benchmark equipment profile, not the player's actual server equipment. Numeric stats, speeds, piety, vitality, maximum HP and10000 maximum MP are labelled practice inputs. Tooltip globals are immutable and explicit (`68=job`, `72=90`). `NativeValidated` and `FullJobImplemented` remain false. This does not implement every action or bypass missing effect definitions, buffs, costs or target validation.

## Existing native input path

Local code reviewed:

- `Core/Native/Implementations/LocalPlayerInputHooks.cs`: UseAction/UseActionLocation invoke the original client function; ActionExecuted is emitted only when it succeeds. There is currently no GetActionStatus/IsActionUnlocked override in this path. Changing a numeric profile cannot make a rejected native button execute.
- `Core/UserActions/UserActions.cs`: accepted input is deduplicated by ActionManager.LastUsedActionSequence; real CastInfo controls delayed resolution. Reuse this path rather than generating unsolicited action effects.
- `Core/UserActions/JobId.cs`: job selection reads Plugin.PlayerState.ClassJob. Changing only BattleChara.ClassJob would leave inconsistent readers.
- `Core/UserActions/ResetHandler.cs`: scenario start clears recasts, clears the gauge and applies starting resources. `UserActions.OnSessionStart/End` already snapshots/restores the original gauge. A practice switch must not overwrite the true pre-session snapshot with the practice gauge.
- `Core/Native/Implementations/LevelSync.cs`: original job, level, XP, stats and HP are captured; restoration checks the captured job. Restore the real job before completing original LevelSync restoration and release of containment. LevelSync's ordinary actual-equipment projection is not a substitute for the explicit practice benchmark.

The native adapter must establish agreement among BattleChara, PlayerState/UI class-level state, job gauge/action replacement and native action availability. It must preserve and restore action/recast/sequence, gauge, level, stats, equipment-related client state and the original job. Native typed handlers and their readback are the separate adapter owner's work; this helper introduces none.

## Client integration boundary

Use the selected practice profile only under explicit override, on the Framework thread, within the owned contained world, after preserving the original restoration state and confirming native job/level/gauge identity. `ActivationRejection` encodes these necessary admission gates; it cannot itself prove callers' native observations. The host must additionally use the exact supported CN build, cancel pending casts/old-generation settlement before switching, and reject state changes during an unsafe lifecycle point.

In override mode, ClientCombatRuntime should select `Profile`, explicit `Globals`, speeds and piety from this object and label provenance as the practice benchmark. It must still validate the actual source identity/job, installed Action membership and required level, source sequence, cast completion, MP/cooldown, complete modifier context, target ownership/relationship/range and supported effect formula. Native success must be observed rather than inferred from configuration. Unknown job resources, fairy behavior, shields/procs and unimplemented actions remain unsupported.

With override absent, preserve the existing captured-profile/globals path unchanged. Do not silently substitute the benchmark when a real captured profile is missing. A failed switch or restoration must retain containment and a concrete restoration error, rather than advertise an available complete job.

No game process was operated or deployment performed by this task. Tests cover profile identity, exact benchmark reuse, explicit globals and admission refusal, not native job-switch compatibility.
