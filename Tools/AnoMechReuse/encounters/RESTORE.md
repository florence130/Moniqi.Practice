# Restoration checkpoint

2026-10-25, fixed upstream 5d5dce plus local CN candidate edits. No deployment or live game operation.

## Same-stay iteration

Game.Reset ends only ScenarioSession: events are cleared and scenario objects despawn. InstanceSession, its original gauge snapshot and native zone remain. StartScenario creates the next run in that same stay. No Zone.Revert or logout exists on this path. Leave ends the run, despawns party, settles any pending fall, restores the session gauge, despawns the entrance barrier, reverts the zone, unloads map state and clears scenario origin.

New InstanceSessionTests.TwoRunsResetInsideOneStayAndLeaveRestoresTheOriginalPose exercises two real managed run starts/resets, verifies no session end or instance exit during reset, and verifies one leave restores the fake original pose, clears map state and ends the session once. A second leave is harmless. FakeUserActions now counts session/scenario callbacks; no gameplay implementation is replaced by this test.

## Native return path reviewed

ZoneControl.Revert retains the packet containment during original-territory reload and delayed pose restoration. Guard checks logged-in state, no transition/logout, original Dalamud and native territory, completed reload, original pose and hook/containment state before restoring action counters and releasing containment. RestoreClientCounters rewinds LastUsed/LastHandled, clears queued actions, and restores 80 recast groups advanced by the real elapsed stay duration. UserActions.OnSessionEnd restores the captured job gauge before this.

The parent's sender hook is now intended to remain installed as a baseline observer outside containment. Guard was updated to require firewallContained as well as enabled hooks in arm, tick and lift checks; its diagnostic snapshot includes containment separately. The lift also refuses missing original counter snapshots or missing ActionManager, rather than releasing after the existing restore helper's no-op return. No unsupported claim of a CN ABI mismatch was made; compilation alone cannot verify native memory restoration.

## Remaining actual-client acceptance

Enter from a supported inn, run/reset/start twice without leaving or logging out, then leave. Read back the original territory, pose, gauge, action sequences/recasts, cleared synthetic party and containment state. Verify normal server-backed input after return. These are not proven by fakes. Interrupted loads/unload/fall paths and upstream fail-stop behavior also require native evidence; the headless test does not execute ZoneControl hooks, native counters, gauge memory or packet flow.

Actual execution passed 4/4 headless tests (the new repeated-stay lifecycle test plus three existing ScenarioSession result-mark tests), with zero compile errors. Evidence: `test-restore.log` and `test-results/restore-lifecycle.trx`. Compiled against the pinned CN Dalamud directory into the isolated `encounters/test-build` directory. No game or deployed plugin was touched.
