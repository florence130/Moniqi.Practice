using System;
using System.Linq;
using AnoMech.Core.Combat;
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
    internal ScenarioSession? Session { get; init; }
    internal bool PlayerModelReady { get; set; }
    private double pendingSeconds;

    // Match the active party cadence. Input, queued releases and the pull must
    // see the exact time since the previous dispatch, including a partial batch.
    internal double TakePlayerTime(CombatJobModelBridge model, float delta, bool queued)
    {
        pendingSeconds += delta;
        if (delta > 0 && !queued && pendingSeconds < CombatAutomaticInput.ModelBatchSeconds - 1e-6 &&
            !model.EventDue(pendingSeconds)) return 0;
        var seconds = pendingSeconds;
        pendingSeconds = 0;
        return seconds;
    }
}

public sealed partial class Game
{
    // Enabled by the interactive runtime. Scripted StartScenario and training retain
    // their immediate semantics, including headless playback of historical captures.
    internal bool ManualPulls { get; init; }
    internal Func<bool>? PreparingCombatEngine { get; init; }
    internal PracticeOpening? Opening { get; private set; }
    // Only the combat owner can see the seated session. The encounter, results and
    // AI still begin at StartScenarioNow, even after a long wait in the arena.
    internal ScenarioSession? CombatSession => run ?? Opening?.Session;
    internal event Action<float>? PreparingPlayer;
    internal bool OpeningEnginePending => Opening is { PlayerModelReady: false } && PreparingCombatEngine?.Invoke() == true;
    internal event Action? OpeningPrepared;
    internal event Action? OwnerReset;

    internal void PreparePartyCombat()
    {
        if (Mode is SessionMode.Local or SessionMode.Host &&
            Opening?.Session is { Scenario: ICombatEncounter100 encounter } session)
            PartyCombat ??= encounter.CreateCombat(World, () => ReferenceEquals(CombatSession, session) && !session.Ended);
    }

    private void TickPreparation(PracticeOpening opening, float delta)
    {
        if (!OpeningEnginePending) PreparingPlayer?.Invoke(delta);
        if (opening.PlayerModelReady) Events.TickPreparation(delta);
    }

    internal void PreparePlayerInput()
    {
        // An issued input can reach us before the first ready framework tick.
        if (Opening != null) PreparingPlayer?.Invoke(0);
    }

    private Func<RunScenarioParams>? localEntry;
    private int? retrySeed;
    internal bool RerollOnRetry { get; private set; }
    internal bool CanSetRetrySeed => Mode == SessionMode.Local && ZoneReady && localEntry != null &&
        (Zone == DragonsongZone.Instance || Zone == Scenarios.Fru.FruZone.Instance || Zone == Scenarios.Umad.UmadZone.Instance ||
            Zone == Scenarios.Top.TopZone.Instance || Zone == Scenarios.Tea.TeaZone.Instance);

    internal static int ResolvePracticeSeed(int seed) => seed == 0 ? Random.Shared.Next(1, int.MaxValue) : seed;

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
    internal bool WaitingForPartySelection => ManualPulls && CombatSession == null &&
        instance is { Mode: SessionMode.Local, ExpectsPlayerJob: true };

    internal void EnterPractice(IPhase preview, Action<string?> resolved, bool expectsPlayerJob = false)
        => ZoneIn(preview.Zone, SessionMode.Local, error =>
        {
            if (error == null && ManualPulls && instance is { } stay)
            {
                stay.ExpectsPlayerJob = expectsPlayerJob;
                World.Waymarks.Prepare(preview);
            }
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
        RetirePreparation();
        World.Reseed(updated.Seed!.Value);
        var roster = updated.Party.Roster(Natives.BattleCharas.LocalPlayer.ClassJob);
        World.Party.ActionLevelCap = updated.Party.ActionLevelCap;
        try
        {
            World.SeatParty(roster);
            Opening = new(updated) { Ready = true, Session = new(World, instance!, updated, roster) };
        }
        catch
        {
            World.Party.ActionLevelCap = null;
            throw;
        }
        World.Party.DancePartnerSeat = updated.Party.DancePartnerSeat;
        PrepareOpeningMediaAndActions(updated.Scenario);
    }

    private static void PrepareOpeningMediaAndActions(IScenario scenario)
    {
        Natives.UserActions.PrepareScenarioStart();
        if (!Plugin.Config.SuppressBgm) scenario.PrepareMusic(Natives.Bgm);
    }

    private void RetirePreparation()
    {
        if (Opening?.Session is not { } session) return;
        var cleanup = new CleanupSteps();
        cleanup.Run(Natives.Bgm.CancelPreparation);
        cleanup.Run(() => Natives.UserActions.CancelPendingForPracticeJob());
        cleanup.Run(() => RetireCombat(session));
        cleanup.Run(Events.Clear);
        World.Party.ActionLevelCap = null;
        World.Party.DancePartnerSeat = -1;
        if (Opening.PlayerModelReady)
            foreach (var member in World.Party.AllMembers()) cleanup.Run(member.ClearRunState);
        cleanup.ThrowIfFailed();
    }

    private void ClearOpening()
    {
        var cleanup = new CleanupSteps();
        cleanup.Run(RetirePreparation);
        Opening = null;
        cleanup.Run(World.ClearStagedEnemies);
        cleanup.ThrowIfFailed();
    }

    internal Action? RequestAttackPull { get; set; }
    internal bool PullingByAttack { get; private set; }

    // Called only for accepted hostile player inputs, before the combat owner binds
    // the action to a life and a damage context. No synthetic hit or clock advance.
    internal bool PullOnAttack(ulong targetId)
    {
        if (!ManualPulls || Mode is not (SessionMode.Local or SessionMode.Host) ||
            Opening == null && run?.AttackPull == null || !ZoneReady || Paused ||
            EncounterScenePlaying?.Invoke() == true || OpeningEnginePending ||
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
        else if (!OpeningEnginePending) LaunchOpening(opening);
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
            if (!OpeningEnginePending) LaunchOpening(queued);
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
