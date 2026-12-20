using System;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios;

namespace AnoMech.Core.Game;

// A seated party is not a run. The command which selected the entry can finish while
// the player waits indefinitely. Only the local owner or host may cross the pull boundary.
internal sealed class PracticeOpening(RunScenarioParams parameters)
{
    internal RunScenarioParams Parameters { get; } = parameters;
    internal bool Ready { get; set; }
    internal bool Requested { get; set; }
    internal float? Remaining { get; set; }
    internal Action<string?>? Resolved { get; set; }
}

public sealed partial class Game
{
    // Enabled by the interactive runtime. Scripted StartScenario and training retain
    // their immediate semantics, including headless playback of historical captures.
    internal bool ManualPulls { get; init; }
    internal PracticeOpening? Opening { get; private set; }
    internal event Action? OpeningPrepared;
    internal event Action? OwnerReset;
    private Func<RunScenarioParams>? localEntry;
    internal bool RerollOnRetry { get; private set; }
    internal bool ReturnDue => run is { ReturnToOpening: true } && !GodMode;
    internal bool CountingDown => Opening?.Requested == true ||
        run is { Ended: false, OpeningCountdownDue: float due } && due > Events.Elapsed;
    // Practice speed belongs to mechanics. A countdown second is a wall-clock
    // second on both sides of a scripted or pre-run opening.
    internal float ClockRate => CountingDown || Mode is SessionMode.Host or SessionMode.Peer ? 1f : EventTimeScale;
    internal bool CanPull => Opening is { Ready: true, Requested: false } && NativePetRetirementState.Capture().Clear &&
        Mode is SessionMode.Local or SessionMode.Host && ZoneReady && EncounterScenePlaying?.Invoke() != true;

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
        ResetForPreparation();
        PrepareRunNow(next, manual: true);
        return true;
    }

    internal void RefreshPreparedParty()
    {
        if (Mode != SessionMode.Local || Opening is not { Requested: false } || localEntry == null) return;
        var updated = localEntry();
        if (RerollOnRetry) updated = updated with { Seed = Opening.Parameters.Seed };
        World.Reseed(updated.Seed!.Value);
        World.SeatParty(updated.Party.Roster(Natives.BattleCharas.LocalPlayer.ClassJob));
        Opening = new(updated) { Ready = true };
    }

    private void ClearOpening() => Opening = null;

    private void ForgetOpening()
    {
        localEntry = null;
        RerollOnRetry = false;
        ClearOpening();
    }

    internal bool BeginCountdown(Action<string?> resolved)
    {
        if (!CanPull || Opening is not { } opening) return false;
        opening.Requested = true;
        opening.Resolved = resolved;
        if (opening.Parameters.Scenario.IncludesPullCountdown)
            LaunchOpening(opening);
        else
            opening.Remaining = PullCountdown.Seconds;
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
            !float.IsFinite(seconds) || seconds is <= 0 or > PullCountdown.Seconds) return;
        opening.Requested = true;
        opening.Remaining = Math.Min(opening.Remaining ?? seconds, seconds);
    }

    private void TickOpening(float delta)
    {
        if (Opening is not { Remaining: float remaining } opening) return;
        opening.Remaining = remaining - delta;
        if (opening.Remaining <= 0 && Mode != SessionMode.Peer) LaunchOpening(opening);
    }
}
