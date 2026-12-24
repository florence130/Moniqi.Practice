using System;
using System.Linq;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Core.Game;

// A seated party is not a run. The command which selected the entry can finish while
// the player waits indefinitely. Only the local owner or host may cross the pull boundary.
internal sealed class PracticeOpening(RunScenarioParams parameters)
{
    internal RunScenarioParams Parameters { get; } = parameters;
    internal bool Ready { get; set; }
    internal bool Requested { get; set; }
    internal int Seconds { get; set; } = PullCountdown.Seconds;
    internal float? Remaining { get; set; }
    internal Action<string?>? Resolved { get; set; }
}

public sealed partial class Game
{
    // Enabled by the interactive runtime. Scripted StartScenario and training retain
    // their immediate semantics, including headless playback of historical captures.
    internal bool ManualPulls { get; init; }
    internal Func<bool>? PreparingCombatEngine { get; init; }
    internal PracticeOpening? Opening { get; private set; }
    internal event Action? OpeningPrepared;
    internal event Action? OwnerReset;
    private Func<RunScenarioParams>? localEntry;
    private int? retrySeed;
    internal bool RerollOnRetry { get; private set; }
    internal bool CanSetRetrySeed => Mode == SessionMode.Local && ZoneReady && localEntry != null &&
        (Zone == DragonsongZone.Instance || Zone == Scenarios.Fru.FruZone.Instance);

    // Change only the next retry. The active pull keeps its RNG and target assignments.
    internal bool SetRetrySeed(int seed)
    {
        if (!CanSetRetrySeed || seed < 0) return false;
        RerollOnRetry = seed == 0;
        retrySeed = seed > 0 ? seed : null;
        return true;
    }
    internal bool ReturnDue => run is { ReturnToOpening: true } && !GodMode;
    internal bool CountingDown => Opening?.Requested == true ||
        run is { Ended: false, OpeningCountdownDue: float due } && due > Events.Elapsed;
    // Practice speed belongs to mechanics. A countdown second is a wall-clock
    // second on both sides of a scripted or pre-run opening.
    internal float ClockRate => CountingDown || Mode is SessionMode.Host or SessionMode.Peer ? 1f : EventTimeScale;
    internal bool CanPull => Opening is { Ready: true, Requested: false } && NativePetRetirementState.Capture().Clear &&
        Mode is SessionMode.Local or SessionMode.Host && ZoneReady && EncounterScenePlaying?.Invoke() != true;
    internal string OpeningNotice => Mode == SessionMode.Peer ? "队伍已就位，等待房主开战。" :
        Natives.UserActions.Enabled && World.Children.OfType<SimEnemy>().Any(e =>
            e.IsOpeningTarget && e.IsActive && e.SpawnConfig is { IsHostile: true, Targetable: true })
            ? "队伍已就位，可开启倒计时或直接攻击首领开战。" : "队伍已就位，可以开始倒计时。";

    // The entrance is already editable, before the player confirms a party or starts a countdown.
    internal void EnterPractice(IPhase preview, Action<string?> resolved)
        => ZoneIn(preview.Zone, SessionMode.Local, error =>
        {
            if (error == null && ManualPulls) World.Waymarks.Prepare(preview);
            resolved(error);
        });

    internal void SelectPractice(Func<RunScenarioParams> create, Action<string?> resolved, bool rerollOnRetry = false)
    {
        var p = create();
        if (!ManualPulls) { StartScenario(p, resolved); return; }
        DeferredForStay(() =>
        {
            if (instance is not { Mode: SessionMode.Local } || !ZoneReady || instance.Zone != p.Scenario.Phase.Zone)
                return "请先进入选择的练习场地。";
            if (ScenarioSession.Create(World, instance, p, out var reason) == null) return reason;
            ResetForPreparation();
            PrepareRunNow(p, manual: true);
            localEntry = create;
            retrySeed = null;
            RerollOnRetry = rerollOnRetry;
            return null;
        }, resolved);
    }

    internal void ResetForPreparation()
    {
        ResetRequested?.Invoke();
        CancelStagedStart();
        if (run == null) World.Party.ClearPreparedMarks();
        ClearOpening();
        EndRun();
        Events.Clear();
        Natives.UserActions.CancelPendingForPracticeJob();
    }

    // Always create a fresh scenario from the original entry, never the current phase of
    // a mutable continuous run. Leave and explicit Stop invalidate the recipe.
    internal bool ReturnToLocalOpening()
    {
        if (Mode != SessionMode.Local || !ZoneReady || localEntry is not { } create) return false;
        var next = create();
        if (RerollOnRetry)
        {
            int seed;
            do seed = Random.Shared.Next(1, int.MaxValue); while (seed == World.Rng.Seed);
            next = next with { Seed = seed };
        }
        else if (retrySeed is { } fixedSeed) next = next with { Seed = fixedSeed };
        ResetForPreparation();
        PrepareRunNow(next, manual: true);
        return true;
    }

    internal void RefreshPreparedParty()
    {
        if (Mode != SessionMode.Local || Opening is not { Requested: false } || localEntry == null) return;
        var updated = localEntry();
        if (RerollOnRetry || retrySeed.HasValue) updated = updated with { Seed = Opening.Parameters.Seed };
        World.Reseed(updated.Seed!.Value);
        World.SeatParty(updated.Party.Roster(Natives.BattleCharas.LocalPlayer.ClassJob));
        Opening = new(updated) { Ready = true };
    }

    private void ClearOpening()
    {
        Opening = null;
        World.ClearStagedEnemies();
    }

    internal Action? RequestAttackPull { get; set; }
    internal bool PullingByAttack { get; private set; }

    // Called only for accepted hostile player inputs, before the combat owner binds
    // the action to a life and a damage context. No synthetic hit or clock advance.
    internal bool PullOnAttack(ulong targetId)
    {
        if (!ManualPulls || Mode is not (SessionMode.Local or SessionMode.Host) ||
            Opening == null && run?.AttackPull == null || !ZoneReady || Paused ||
            EncounterScenePlaying?.Invoke() == true || PreparingCombatEngine?.Invoke() == true ||
            Player is not { Dead: false, ActionsLocked: false } ||
            !World.Children.OfType<SimEnemy>().Any(e => e.IsOpeningTarget && e.IsActive && !e.PacketSpawnPending &&
                !e.Dead && e.Targetable && e.SpawnConfig.IsHostile && (ulong)e.GameObjectId == targetId)) return false;
        PullingByAttack = true;
        try
        {
            if (Opening is { Requested: false })
            {
                if (!CanPull) return false;
                if (RequestAttackPull != null) RequestAttackPull();
                else if (Mode == SessionMode.Local) BeginCountdown(_ => { });
            }
            if (Opening is { Requested: true } opening) LaunchOpening(opening);
            if (run is not { Interactive: true, Ended: false } active) return false;
            active.AttackPull?.Invoke();
            Events.Tick(0);
            return true;
        }
        finally { PullingByAttack = false; }
    }

    private void ForgetOpening()
    {
        localEntry = null;
        retrySeed = null;
        RerollOnRetry = false;
        ClearOpening();
    }

    internal bool BeginCountdown(Action<string?> resolved, int seconds = PullCountdown.Seconds)
    {
        if (!CanPull || Opening is not { } opening) return false;
        opening.Requested = true;
        opening.Seconds = PullCountdown.Clamp(seconds);
        opening.Resolved = resolved;
        if (!opening.Parameters.Scenario.IncludesPullCountdown) opening.Remaining = opening.Seconds;
        else if (PreparingCombatEngine?.Invoke() != true) LaunchOpening(opening);
        return true;
    }

    private void LaunchOpening(PracticeOpening opening)
    {
        var resolved = opening.Resolved;
        opening.Resolved = null;
        Resolve(() =>
        {
            if (!ReferenceEquals(Opening, opening)) return "练习起点已改变。";
            var error = StartScenarioNow(opening.Parameters);
            if (error != null)
            {
                opening.Requested = false;
                opening.Remaining = null;
            }
            return error;
        }, resolved);
    }

    internal void FollowOpeningCountdown(float seconds)
    {
        if (Mode != SessionMode.Peer || Opening is not { } opening || opening.Parameters.Scenario.IncludesPullCountdown ||
            !float.IsFinite(seconds) || seconds is <= 0 or > PullCountdown.Maximum) return;
        opening.Requested = true;
        opening.Remaining = Math.Min(opening.Remaining ?? seconds, seconds);
    }

    private void TickOpening(float delta)
    {
        // The first click can arrive while a cold interpreter is still compiling.
        // Keep rendering the seated party. Start the complete scripted countdown
        // on the framework thread once ready, unless reset replaced this request.
        if (Opening is { Requested: true, Remaining: null } queued && Mode != SessionMode.Peer &&
            queued.Parameters.Scenario.IncludesPullCountdown)
        {
            if (PreparingCombatEngine?.Invoke() != true) LaunchOpening(queued);
            return;
        }
        if (Opening is not { Remaining: float remaining } opening) return;
        if (Mode == SessionMode.Local && opening.Parameters is { SelectedAi: 0, Scenario: DragonsongRun duty } &&
            Plugin.Config?.DragonsongRealDamage == true)
            duty.StageCountdown(World);
        opening.Remaining = remaining - delta;
        if (opening.Remaining <= 0 && Mode != SessionMode.Peer) LaunchOpening(opening);
    }
}
