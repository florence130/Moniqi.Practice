using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using System;
using System.Collections.Generic;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using Dalamud.Game.Text;
using Moniqi.Control.Protocol;

namespace AnoMech.Core.Game;

// High-level orchestrator: owns the World, holds the scenario catalog, and routes UI calls to
// the current InstanceSession (the zone stay) and ScenarioSession (the run inside it).
public sealed partial class Game : IDisposable
{
    public EventScheduler Events { get; } = new();
    public SimWorld World { get; }  
    public ScenarioCatalog Catalog { get; } = ScenarioCatalog.Create();
    public float EventTimeScale { get; set; } = 1f;
    private bool godMode;
    public bool GodMode
    {
        get => Mode is SessionMode.Peer or SessionMode.Host && Plugin.Multiplayer is { InSession: true } room
            ? room.Session.Invincible : godMode;
        set
        {
            godMode = value;
            if (value) ApplyPracticeProtection();
        }
    }

    internal void ApplyPracticeProtection()
    {
        foreach (var member in World.Party.AllMembers())
            if (member.PracticeProtected) member.ReleasePracticeControl();
        run?.ResumeProtectedPractice();
    }
    
    public SimPlayer? Player => World.Party.Player;
    public IZone? Zone => instance?.Zone;
    public SessionMode? Mode => instance?.Mode;
    public IScenario? ActiveScenario => run?.Scenario;
    public bool Paused => RoomClockHeld || run?.Paused == true;
    public SessionStatus Status => run?.Status ?? (instance is null ? SessionStatus.Offline : SessionStatus.InZone);
    // The current run, else the one that ended last, so its result outlives a Stop.
    public ScenarioSession? LastRun => run ?? endedRun;
    private readonly LastRunHistory history = new();
    internal LastRunSnapshot? CaptureLastRun() => history.Capture();
    internal void AcceptLastRun(LastRunSnapshot snapshot) => history.Store(snapshot);
    internal event Action<LastRunSnapshot>? LastRunReady;

    private void PublishLastRun(LastRunSnapshot snapshot)
    {
        history.Store(snapshot);
        try { LastRunReady?.Invoke(snapshot); }
        catch (Exception e) { DiagnosticLog.Warn($"[Game] Last run notification failed: {e}"); }
    }
    
    // bool: a local run, not a multiplayer one.
    public event Action<RunScenarioParams, bool>? RunStarting;
    public event Action<RunScenarioParams, bool>? RunStarted;
    internal event Action<ScenarioSession>? RunEnding;
    // Temporary native attributes can only be restored once the run's actors
    // and their vital/effect leases have been cleared by ScenarioSession.End.
    internal event Action<ScenarioSession>? RunRetired;
    public event Action<bool>? RunFinished;
    public event Action<string>? MechanicFailed;
    // statusId names the status that killed, for a death no action dealt (DieOfStatus).
    public event Action<PartyRole, string, uint?, ushort?>? PartyMemberKilled;
    internal event Action? UnplannedPartyDeath;
    // Back in the inn: a Leave, or the native zone going away under the stay.
    public event Action? InstanceExited;
    internal event Action<IZone, SessionMode>? InstanceEntered;
    internal event Action? ResetRequested;
    internal Func<bool>? EncounterScenePlaying;


    private InstanceSession? instance;
    private Action<string?>? entryResolved;
    private float zoneLoadSeconds;
    private const float ZoneLoadTimeoutSeconds = 15f;
    private (RunScenarioParams Run, Action<string?>? Resolved)? stagedStart;
    private float stageSecondsRemaining;
    private bool resetDuringEntry;
    private bool disposed;
    internal bool ZoneReady => instance is { IsInitialized: true } stay && Natives.Zone.IsReady(stay.Zone.TerritoryId);
    internal CombatParty100? PartyCombat { get; private set; }
    internal bool AttachPeerPartyCombat(CombatParty100 party)
    {
        if (instance?.Mode != SessionMode.Peer || CombatSession is not { Ended: false } || PartyCombat != null) return false;
        PartyCombat = party;
        return true;
    }

    private ScenarioSession? run;
    private ScenarioSession? endedRun;
    internal bool RoomClockHeld { get; set; }
    internal float PeerClockDelay { get; set; }
    private readonly IUserActions userActionSource;
    private readonly Queue<(ScenarioSession Run, PlayerAction Action, SimPlayer? Player, long? Life)> playerActions = new();
    private readonly object playerActionGate = new();

    public Game()
    {
        World = new SimWorld(Events);
        userActionSource = Natives.UserActions;
        userActionSource.Acted += QueuePlayerAction;
    }

    private void QueuePlayerAction(PlayerAction action)
    {
        var owner = run;
        if (owner == null || owner.Paused || owner.Ended) return;
        lock (playerActionGate)
        {
            if (playerActions.Count >= 128)
            {
                DiagnosticLog.Warn("[Game] Player action queue capacity exceeded; action was not delivered to the scenario.");
                return;
            }
            var player = World.Party.Player;
            playerActions.Enqueue((owner, action, player, player?.LifeRevision));
        }
    }

    private void DispatchPlayerActions()
    {
        for (int delivered = 0; delivered < 128; delivered++)
        {
            (ScenarioSession Run, PlayerAction Action, SimPlayer? Player, long? Life) next;
            lock (playerActionGate)
            {
                if (!playerActions.TryDequeue(out next)) return;
            }
            if (run == next.Run && !next.Run.Ended && !Paused &&
                ReferenceEquals(next.Player, World.Party.Player) && next.Player?.LifeRevision == next.Life &&
                next.Player?.Dead != true)
            {
                next.Run.Scenario.OnPlayerAction(next.Action);
                World.Numbers?.OnPlayerAction(next.Action, World);
            }
        }
    }


    public void ZoneIn(IZone zone, SessionMode mode, Action<string?>? resolved = null)
        => Deferred(() => ZoneInNow(zone, mode), refusal =>
        {
            if (refusal != null) { resolved?.Invoke(refusal); return; }
            entryResolved = resolved;
            zoneLoadSeconds = 0;
            resetDuringEntry = false;
            AdvanceZoneEntry(0);
        });

    public void StartScenario(RunScenarioParams p, Action<string?>? resolved = null)
        => DeferredForStay(() => StartScenarioNow(p), resolved);

    internal void StartRoomScenario(RunScenarioParams p, Func<bool> current, Action<string?> resolved)
        => DeferredForStay(() => current() ? StartScenarioNow(p) : "the original room pull ended",
            error => { if (current()) resolved(error); });

    private const float PartySettleSeconds = 2f;

    // Zones in first unless already staying in the run's zone in `mode`; a stay entered in another
    // mode refuses the run rather than playing it there. A fresh stay seats the party on the loaded map
    // and gives the spawned actors two seconds before starting the timeline.
    public void EnterAndStart(RunScenarioParams p, SessionMode mode, Action<string?>? resolved = null)
    {
        var zone = p.Scenario.Phase.Zone;
        if (Zone == zone && Mode == mode)
        {
            StartScenario(p, resolved);
            return;
        }
        p = p with { Seed = p.Seed ?? Random.Shared.Next() };
        ZoneIn(zone, mode, refusal =>
        {
            if (refusal != null)
            {
                resolved?.Invoke(refusal);
                return;
            }
            if (resetDuringEntry) { resolved?.Invoke("the requested run was cancelled"); return; }
            try { PrepareRunNow(p); }
            catch (Exception error)
            {
                resolved?.Invoke($"could not prepare the party: {error.Message}");
                throw;
            }
            stagedStart = (p, resolved);
            stageSecondsRemaining = PartySettleSeconds;
        });
    }

    // The stage a run starts on, set before it: the phase applied and the party seated, so the
    // doppels are standing by the time the run talks to them. p.Seed must be set, and passed to
    // the StartScenario that follows: the run reseeds to the stream the party was seated from, and
    // its bots keep their ring spots.
    public void PrepareRun(RunScenarioParams p, Action<string?>? resolved = null, Func<bool>? current = null,
        bool hostSuppliesOpening = false)
        => DeferredForStay(() =>
        {
            if (current?.Invoke() == false) return "the original room pull ended";
            if (instance is null || instance.Zone != p.Scenario.Phase.Zone) return $"not in {p.Scenario.Phase.Zone.Name}";
            if (!ZoneReady) return $"{instance.Zone.Name} is still loading";
            PrepareRunNow(p, manual: ManualPulls && Mode is SessionMode.Host or SessionMode.Peer,
                hostSuppliesOpening: hostSuppliesOpening && Mode == SessionMode.Peer);
            return null;
        }, resolved);

    private void PrepareRunNow(RunScenarioParams p, bool manual = false, bool hostSuppliesOpening = false)
    {
        var player = Natives.BattleCharas.LocalPlayer;
        if (!player.Exists) throw new InvalidOperationException("No local player for party preparation.");
        if (!manual) instance?.ApplyPhase(p.Scenario.Phase);
        World.Reseed(p.Seed!.Value);
        var roster = p.Party.Roster(player.ClassJob);
        var previousCap = World.Party.ActionLevelCap;
        try
        {
            // Apply records the cap used to spawn each actor. Adoption at pull must
            // see the same contract or it replaces the entire prepared party.
            if (manual) World.Party.ActionLevelCap = p.Party.ActionLevelCap;
            if (Mode is SessionMode.Host or SessionMode.Peer && Plugin.Multiplayer is { IsLan: true } room)
            {
                World.Party.Apply(roster, World, roomEntrance: manual ? instance!.PlayerSpawnLocal : null);
                World.Party.PrepareRoomSeats(room.Session.PullId);
            }
            else World.SeatParty(roster);
            if (!manual) return;
            Events.Clear();
            World.ClearStagedEnemies();
            instance!.PrepareOpening(p.Scenario.PreparationPhase);
            foreach (var config in hostSuppliesOpening ? Array.Empty<EnemySpawnConfig>() : p.Scenario.OpeningEnemies(World))
            {
                if (instance.EntranceEnemy?.BNpcBaseId == config.BNpcBaseId) continue;
                if (Mode == SessionMode.Peer) Multiplayer.PeerNatives.StageOpening(World, config);
                else World.StageEnemy(config);
            }
            World.Waymarks.Prepare(p.Scenario.PreparationPhase, p.SelectedWaymark);
        }
        catch
        {
            World.Party.ActionLevelCap = previousCap;
            if (manual) World.ClearStagedEnemies();
            throw;
        }
        Opening = new(p) { Ready = Mode == SessionMode.Local, Session = new(World, instance, p, roster) };
        World.Party.DancePartnerSeat = p.Party.DancePartnerSeat;
        PrepareOpeningMediaAndActions(p.Scenario);
        OpeningPrepared?.Invoke();
    }

    public void Reset() => Plugin.Framework.Run(() =>
    {
        if (run == null) World.Party.ClearPreparedMarks();
        OwnerReset?.Invoke();
        ForgetOpening();
        ResetRequested?.Invoke();
        if (instance is { IsInitialized: false }) resetDuringEntry = true;
        CancelStagedStart();
        if (ActiveScenario is not null)
            instance?.ReturnPlayerIfOutsideArena();
        EndRun();
        if (instance is { IsInitialized: true }) instance.ShowEntranceEnemy();
    });

    public void Leave()
    {
        // Leaving always finalizes its own log segment.
        DiagnosticLog.RotateNow();
        Plugin.Framework.Run(() =>
        {
            // A requested exit depends on successful retirement of the party's native state.
            EndRun(exited: true);
            ExitInstance();
        });
    }


    // Admits the request. AdvanceZoneEntry resolves it after the target map is usable.
    private string? ZoneInNow(IZone zone, SessionMode mode)
    {
        if (instance is not null)
        {
            Plugin.Log.Warning($"Game: refusing to enter {zone.Name} -- already in {instance.Zone.Name}.");
            return instance.IsInitialized ? $"already in {instance.Zone.Name}" : $"{instance.Zone.Name} is still loading";
        }
        instance = InstanceSession.Enter(World, zone, mode, out var refusal);
        if (refusal is not null) Plugin.Log.Warning($"InstanceSession: not entering {zone.Name} -- {refusal}.");
        return refusal;
    }

    // Null once the run is up, else why it was refused.
    private string? StartScenarioNow(RunScenarioParams p)
    {
        if (instance is null)
        {
            Plugin.Log.Warning($"Game: refusing to start {p.Scenario.Name} -- not in a zone.");
            return "not in a zone";
        }
        if (!ZoneReady) return $"{instance.Zone.Name} is still loading";
        if (ScenarioSession.Create(World, instance, p, out var refusal, Opening?.Session) is not { } next) return refusal;

        next.Interactive = Opening?.Parameters.Scenario == p.Scenario;
        if (next.Interactive) next.OpeningSeconds = Opening!.Seconds;
        if (next.Interactive)
        {
            if (Opening!.PlayerModelReady) PreparePlayerInput();
            Opening = null;
            // A peer now receives the host's original lives through the replay registry.
            if (Mode == SessionMode.Peer) World.ClearStagedEnemies();
        }
        else ForgetOpening();
        CancelStagedStart();
        EndRun();
        run = next;
        run.Settled += PublishLastRun;
        run.Finished += OnRunFinished;
        run.MechanicFailed += OnMechanicFailed;
        try
        {
            RunStarting?.Invoke(p, instance.Mode == SessionMode.Local);
            run.Start();
            if (instance.Mode is SessionMode.Local or SessionMode.Host && run.Scenario is ICombatEncounter100 encounter)
            {
                var active = run;
                PartyCombat ??= encounter.CreateCombat(World, () => ReferenceEquals(run, active) && !active.Ended);
            }
            if (next.Interactive) PartyCombat?.StartPreparedEncounter();
            RunStarted?.Invoke(p, instance.Mode == SessionMode.Local);
        }
        catch when (next.Interactive)
        {
            // Never leave an empty timeline attached to an interactive session.
            EndRun();
            if (instance.Mode == SessionMode.Local) ReturnToLocalOpening();
            throw;
        }
        return null;
    }
    
    private void EndRun(bool exited = false)
    {
        RoomClockHeld = false;
        PeerClockDelay = 0;
        if (run is not { } ending) return;

        var cleanup = new CleanupSteps();
        cleanup.Run(Natives.Bgm.CancelPreparation);
        cleanup.Run(() => ending.Settle(exited));
        ending.Settled -= PublishLastRun;
        RetireCombat(ending);
        run = null;
        lock (playerActionGate) playerActions.Clear();
        endedRun = ending;
        ending.Finished -= OnRunFinished;
        ending.MechanicFailed -= OnMechanicFailed;
        // Unload retires the scenario now. SimWorld.Dispose will clear and despawn its actors in one pass.
        cleanup.Run(disposed ? ending.RetireForUnload : ending.End);
        var notifications = new CleanupSteps();
        notifications.Notify(RunRetired, ending);
        notifications.ReportFailures(LogRetirementFailure);
        cleanup.ThrowIfFailed();
    }

    // A paused result may resume. Only the actual teardown releases the job
    // and restores the player's temporary vitals while the instance is valid.
    private void RetireCombat(ScenarioSession? ending)
    {
        var cleanup = new CleanupSteps();
        cleanup.Release(PartyCombat);
        PartyCombat = null;
        if (ending != null) cleanup.Notify(RunEnding, ending);
        cleanup.ReportFailures(LogRetirementFailure);
    }

    private static void LogRetirementFailure(Exception error) => DiagnosticLog.Warn($"[Game] Retirement failed. {error}");

    private void CancelStagedStart()
    {
        var cancelled = stagedStart;
        stagedStart = null;
        cancelled?.Resolved?.Invoke("the requested run was cancelled");
    }

    private void ExitInstance(string reason = "left the zone before it finished loading")
    {
        var cleanup = new CleanupSteps();
        cleanup.Run(ForgetOpening);
        if (instance is { } stay)
        {
            var resolved = entryResolved;
            entryResolved = null;
            var cancelled = stagedStart;
            stagedStart = null;
            cleanup.Run(stay.Exit);
            instance = null;
            cleanup.Notify(InstanceExited);
            cleanup.Notify(resolved, reason);
            cleanup.Notify(cancelled?.Resolved, reason);
        }
        cleanup.ThrowIfFailed();
    }

    private void AdvanceZoneEntry(float deltaSeconds)
    {
        if (instance is not { IsInitialized: false } stay) return;
        bool ready;
        try { ready = stay.TryFinishEntry(); }
        catch (Exception error)
        {
            ExitInstance($"could not initialize {stay.Zone.Name}: {error.Message}");
            throw;
        }
        if (ready)
        {
            var resolved = entryResolved;
            entryResolved = null;
            InstanceEntered?.Invoke(stay.Zone, stay.Mode);
            resolved?.Invoke(null);
        }
        else if ((zoneLoadSeconds += deltaSeconds) >= ZoneLoadTimeoutSeconds)
            ExitInstance($"{stay.Zone.Name} did not finish loading within {ZoneLoadTimeoutSeconds} seconds");
    }

    public void Tick(float deltaSeconds)
    {
        if (disposed) return;
        if (instance is { IsLoaded: false })
        {
            Plugin.Log.Warning($"Game: {instance.Zone.Name} is no longer loaded; ending the stay.");
            // The native zone has already gone. Every remaining owner must receive its exit.
            var cleanup = new CleanupSteps();
            cleanup.Run(() => EndRun(exited: true));
            cleanup.Run(() => ExitInstance("the native zone closed before it finished loading"));
            cleanup.ThrowIfFailed();
        }
        if (instance is { IsInitialized: false })
        {
            AdvanceZoneEntry(deltaSeconds);
            return;
        }
        // A console start or an automatic repeat can arm a pull during a movie.
        // Keep its countdown and combat clock still until the movie ends or is skipped.
        if (EncounterScenePlaying?.Invoke() == true) return;
        if (stagedStart is { } staged && (stageSecondsRemaining -= deltaSeconds) <= 0f)
        {
            stagedStart = null;
            Resolve(() => StartScenarioNow(staged.Run), staged.Resolved);
        }
        instance?.Tick(deltaSeconds);
        if (Mode == SessionMode.Host && run != null && Plugin.Multiplayer?.HostSeatsReady(deltaSeconds) == false)
            return;
        if (instance?.CatchFall() == true && run is not null && World.Party.Player is { } fallen)
        {
            if (Mode == SessionMode.Peer && Plugin.Multiplayer is { InSession: true } room)
                room.ReportPlatformFall(fallen);
            else ResolvePlatformFall(fallen);
        }
        if (Opening is { } opening)
        {
            TickPreparation(opening, deltaSeconds);
            World.Tick(deltaSeconds);
            TickOpening(deltaSeconds);
            return;
        }
        if (Paused || run is { Mode: SessionMode.Local, Scenario.HoldCombatClock: true })
        {
            if (ReturnDue && Mode == SessionMode.Local) ReturnToLocalOpening();
            lock (playerActionGate) playerActions.Clear();
            return;
        }
        if (instance is { IsLoaded: true }) DispatchPlayerActions();
        var step = deltaSeconds * ClockRate;
        // Recover a lead gradually. The event clock, action timers and world must
        // advance together, and an already settled callback must never run twice.
        if (run is { Mode: SessionMode.Peer } && PeerClockDelay > 0 && step > 0)
        {
            var hold = Math.Min(PeerClockDelay, step * .2f);
            step -= hold;
            PeerClockDelay -= hold;
        }
        Events.Tick(step);
        if (Status is SessionStatus.Running or SessionStatus.RunningWithMistake) PartyCombat?.Tick();
        World.Tick(step);
        run?.Tick(step);
        if (World.SimEvents.Meter.Finished) run?.Settle();
        if (ReturnDue && Mode == SessionMode.Local) ReturnToLocalOpening();
    }

    private enum DeathCause
    {
        Hit,
        PlatformFall,
        PiercingHit,
        RequiredSacrifice,
        ConfirmedByHost,
        ResurrectionBypass
    }

    public bool Kill(ISimPartyMember target, string cause, uint? actionId = null, ushort? statusId = null, bool requiredSacrifice = false)
        => ResolveDeath(target, requiredSacrifice ? DeathCause.RequiredSacrifice : DeathCause.Hit, cause, actionId, statusId);

    internal bool ResolvePlatformFall(ISimPartyMember member) =>
        ResolveDeath(member, DeathCause.PlatformFall, "跌落场外", SimCharacterDeathExtensions.Environment);

    internal bool KillPiercing(ISimPartyMember target, uint actionId, string cause) =>
        ResolveDeath(target, DeathCause.PiercingHit, cause, actionId);

    internal bool ApplyRoomDeath(ISimPartyMember target, string cause) =>
        Mode == SessionMode.Peer && ResolveDeath(target, DeathCause.ConfirmedByHost, cause);

    internal bool KillFromResurrectionBypass(ISimPartyMember target, uint actionId) =>
        target is SimCharacter { Health: 0 } &&
        ResolveDeath(target, DeathCause.ResurrectionBypass, Natives.Data.ActionName(actionId), actionId);

    private bool PreventDeath(ISimPartyMember target, DeathCause kind, string cause)
    {
        // A peer cannot reverse the host's decision using its current local statuses.
        if (kind == DeathCause.ConfirmedByHost || target is not SimCharacter actor) return false;
        if (actor.ResurrectionActionLocked && kind is not (DeathCause.RequiredSacrifice or DeathCause.ResurrectionBypass))
            return true;
        // Numerical hits have already settled the HP floor. Only guard scripted deaths while alive.
        if (kind is (DeathCause.Hit or DeathCause.PlatformFall) && actor.Health > 0 && IncomingDamage.HasSelfProtection(actor))
            return true;
        if (!actor.PracticeProtected || kind == DeathCause.PlatformFall) return false;
        if (kind != DeathCause.RequiredSacrifice) run?.RecordDeath(target.Role, cause, true);
        DiagnosticLog.Info($"[Game] Practice protection prevented a lethal hit from {cause}.");
        return true;
    }

    private bool ResolveDeath(ISimPartyMember target, DeathCause kind, string cause, uint? actionId = null, ushort? statusId = null)
    {
        if (target == null || target.Dead) return false;
        if (PreventDeath(target, kind, cause)) return false;
        var requiredSacrifice = kind == DeathCause.RequiredSacrifice;
        DiagnosticLog.Warn(
            $"[Game] Kill: {target.Role} died at ({(target as IPositioned)?.Position.X:F1},{(target as IPositioned)?.Position.Z:F1}) -- {cause}");
        var deathMessage = $"{DescribeName(target)}因「{cause}」倒下了。";
        Plugin.ChatGui.Print(new XivChatEntry { Type = XivChatType.SystemMessage, Message = $"[副本练习室] {deathMessage}" });
        if (!requiredSacrifice)
        {
            run?.RecordDeath(target.Role, cause, false);
            run?.OnDeathReported(deathMessage);
        }

        if (target is SimCharacter actor) World.Party.CancelAction(actor, CastCancelReason.Interrupted);
        target.OnKilled(byEnvironment: actionId == SimCharacterDeathExtensions.Environment);
        PartyMemberKilled?.Invoke(target.Role, cause, actionId, statusId);
        if (!requiredSacrifice)
        {
            UnplannedPartyDeath?.Invoke();
            run?.OnKilled();
        }
        return true;
    }


    // Synchronous: Plugin.Dispose runs on the framework thread during unload, and a
    // Framework.Run wrapper would never fire.
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        var cleanup = new CleanupSteps();
        cleanup.Run(ForgetOpening);
        var resolved = entryResolved;
        entryResolved = null;
        var cancelled = stagedStart;
        stagedStart = null;
        cleanup.Run(() => userActionSource.Acted -= QueuePlayerAction);
        if (run != null) cleanup.Run(() => EndRun(exited: true));
        else cleanup.Run(() => RetireCombat(null));
        lock (playerActionGate) playerActions.Clear();
        cleanup.Run(Events.Clear);
        if (instance != null) cleanup.Run(instance.Dispose);
        instance = null;
        cleanup.Release(World);
        cleanup.Notify(resolved, "practice was unloaded before the zone finished loading");
        cleanup.Notify(cancelled?.Resolved, "practice was unloaded before the run started");
        cleanup.ThrowIfFailed();
    }

    private void OnRunFinished(bool clean) => RunFinished?.Invoke(clean);
    private void OnMechanicFailed(string reason) => MechanicFailed?.Invoke(reason);
    

    private static string DescribeName(ISimPartyMember target) => target switch
    {
        SimPlayer => "你",
        SimPartyNpc pm => pm.DisplayName,
        SimNetworkPuppet pm => pm.DisplayName,
        _ => "角色",
    };
    
    // `resolved` runs in the same deferred callback, with why it was refused, or null once done;
    // an exception counts as a refusal.
    private void DeferredForStay(Func<string?> action, Action<string?>? resolved)
    {
        var stay = instance;
        Deferred(() => stay != null && stay != instance ? "the original zone session ended" : action(), resolved);
    }

    private void Deferred(Func<string?> action, Action<string?>? resolved)
        => Plugin.Framework.Run(() => Resolve(() => disposed ? "practice was unloaded" : action(), resolved));

    private static void Resolve(Func<string?> action, Action<string?>? resolved)
    {
        string? refusal;
        try { refusal = action(); }
        catch (Exception e)
        {
            resolved?.Invoke($"the scenario threw {e.GetType().Name} while loading");
            throw;
        }
        resolved?.Invoke(refusal);
    }
}

// A null Seed draws a fresh one on every start
// A null SelectedAi runs no strat: solo, or a peer
public sealed record RunScenarioParams(IScenario Scenario, IPartyProvider Party, int? SelectedAi, int SelectedWaymark, int? Seed = null);
