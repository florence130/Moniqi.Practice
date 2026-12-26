using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Implementations.Pointers;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.UserActions.Jobs;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Gauge;

namespace AnoMech.Core.UserActions;

// Optional, self-contained module: resolves the local player's own actions
// client-side, filling in the server responses the sim firewall blocks. Handlers run only
// while Enabled, unless they declare RunsWhenDisabled. Nothing in the engine depends on it.
public sealed unsafe class UserActions : IUserActions
{
    private readonly ILocalPlayerInput hooks;
    private readonly CastInterruptHandler castMovement = new();

    // OnAction is the action's RESOLUTION — immediately for an instant cast, on completion for a hard
    // cast, and not at all if the cast is interrupted (a spell resolves when its cast bar finishes, not
    // when it starts). In order: ResetHandler first so every other handler's OnScenarioStart lands on
    // the reset; CastTimeHandler before JobActionHandler, which clears the statuses it checks; and
    // JobActionHandler and the state handlers before ComboHandler so their combo-gated logic reads the
    // pre-advance combo state.
    private readonly List<IUserActionHandler> handlers =
    [
        new ResetHandler(),
        new SprintHandler(),
        new CastTimeHandler(),
        new JobActionHandler(),
        new LimitBreakHandler(),
        new SamuraiStateHandler(),
        new BlackMageStateHandler(),
        new SummonerStateHandler(),
        new AstrologianStateHandler(),
        new MonkStateHandler(),
        new PictomancerStateHandler(),
        new DancerStateHandler(),
        new ViperStateHandler(),
        new NinjaStateHandler(),
        new ComboHandler(),
        new TimedGaugeHandler(),
    ];

    // A hard cast whose effects are deferred until it completes.
    private bool pendingResolve;
    private ActionType pendingType;
    private uint pendingAction;
    private uint pendingNativeCast;
    private ulong pendingTarget;
    private ushort pendingSourceSequence;
    private System.Numerics.Vector3? pendingGroundPosition;
    private float pendingTotal, pendingMax;

    // Dedup gate: LastUsedActionSequence advances only at an action's actual execution,
    // so this skips both a queued (spammed) press carrying the PRIOR action's sequence
    // and a handler's own re-entrant fire (ActionEffect Receive re-enters the hook).
    private ushort processedSeq;
    private readonly Queue<object> inputSettlement = new();
    public IReadOnlyList<object> InputSettlement => inputSettlement.ToArray();

    // Unlike statuses (cleared on the SimPlayer's Despawn), the job gauge survives a scenario
    // teardown and would leave the player's real gauge in the simulated state after they leave,
    // so the one the sim zone loaded with is sent back when the session ends.
    private ActorGaugePacket? gaugeSnapshot;
    private string? gaugeIssue;
    private string? recastIssue;
    private readonly SourceRecastMirror localRecasts = new();
    private (uint Owner, byte Haste)? personalHaste;

    private void RestoreFuka()
    {
        if (personalHaste is not { } active) return;
        if (Plugin.ObjectTable.LocalPlayer?.EntityId == active.Owner && ZoneControl.Current?.IsContained == true &&
            LevelSync.TryChangeHaste(active.Haste, 100))
            DiagnosticLog.Info($"[PracticeHaste] Restored personal haste from {active.Haste} to 100.");
        personalHaste = null;
    }

    private static unsafe byte DesiredBardHaste(SimObjects.SimPlayer player)
    {
        var gauge = JobGaugeManager.Instance();
        if (gauge != null && gauge->ClassJobId == 23 && gauge->Bard.SongTimer > 0 &&
            (gauge->Bard.SongFlags & (SongFlags.WanderersMinuet | SongFlags.MagesBallad | SongFlags.ArmysPaeon)) == SongFlags.ArmysPaeon)
        {
            return gauge->Bard.Repertoire switch { 1 => 96, 2 => 92, 3 => 88, >= 4 => 84, _ => 100 };
        }
        if (player.FindStatus(1932, player.GameObjectId) is { RemainingTime: > 0 } muse)
            return muse.Stacks switch { 1 => 99, 2 => 98, 3 => 96, >= 4 => 88, _ => 88 };
        return 100;
    }

    private bool PeerOwnsJob => Enabled && Plugin.Multiplayer?.PeerJobActive == true;
    private bool ModelOwnsJob => PeerOwnsJob || Enabled && DirectResponseResolver?.OwnsJobState == true;
    private bool PeerOwnsButton(ActionType type, uint id) => type == ActionType.Action && PeerOwnsJob &&
        Multiplayer.MultiplayerManager.IsJobButton(id);

    internal int AdjustCastMilliseconds(uint action, int native)
    {
        if (!Enabled || !SimActive || Plugin.Game.Paused || Plugin.Game.CombatSession is not { Ended: false } ||
            Plugin.Game.Player is not { Proxy: { ClassJob: 33 } } player ||
            Plugin.ObjectTable.LocalPlayer?.EntityId != player.EntityId) return native;
        var runtime = Plugin.Game.Mode == Game.SessionMode.Peer
            ? Plugin.Multiplayer?.PeerCombatRuntime : DirectResponseResolver as Control.ClientCombatRuntime;
        var model = Plugin.Game.PartyCombat?.ExistingPlayerModel(player) ?? runtime?.RoomPlayerModel;
        return model?.LightspeedCastMilliseconds(player, action, native) ?? native;
    }

    internal bool HasActiveEarthlyStar()
    {
        if (!Enabled || !SimActive || Plugin.Game.Paused || Plugin.Game.CombatSession is not { Ended: false } ||
            Plugin.Game.Player is not { Dead: false, Proxy: { Exists: true, ClassJob: 33 } } player ||
            Plugin.ObjectTable.LocalPlayer?.EntityId != player.EntityId) return false;
        var runtime = Plugin.Game.Mode == Game.SessionMode.Peer
            ? Plugin.Multiplayer?.PeerCombatRuntime : DirectResponseResolver as Control.ClientCombatRuntime;
        return (Plugin.Game.PartyCombat?.ExistingPlayerModel(player) ?? runtime?.RoomPlayerModel)?.CanDetonateStar == true;
    }

    private byte DesiredPersonalHaste(uint owner)
    {
        if (Plugin.Game.CombatSession is not { Ended: false } || !ModelOwnsJob ||
            Plugin.Game.Player is not { Dead: false, Proxy: { Exists: true, Level: 90 or 100 } proxy } player ||
            player.EntityId != owner) return 100;
        return OwnedPersonalHaste(player, proxy.ClassJob);
    }

    internal static byte OwnedPersonalHaste(SimObjects.SimPlayer player, uint job)
    {
        return job switch
        {
            23 => DesiredBardHaste(player),
            24 when player.FindStatus(157, player.GameObjectId) is { RemainingTime: > 0 } => 80,
            34 when player.FindStatus(1299, player.GameObjectId) is { RemainingTime: > 0 } => 87,
            41 when player.FindStatus(3669, player.GameObjectId) is { RemainingTime: > 0 } => 85,
            25 when player.FindStatus(Combat.CombatDsrLeyLinesRules.HasteStatus, player.GameObjectId) is { RemainingTime: > 0 } => 85,
            _ => 100,
        };
    }

    private void SyncPersonalHaste(uint? candidateOwner = null)
    {
        var owner = candidateOwner ?? personalHaste?.Owner ?? Plugin.ObjectTable.LocalPlayer?.EntityId ?? 0;
        if (owner == 0) return;
        var desired = DesiredPersonalHaste(owner);
        if (personalHaste is { } active && (active.Owner != owner || active.Haste != desired))
            RestoreFuka();
        if (personalHaste == null && desired != 100 && ZoneControl.Current?.IsContained == true &&
            LevelSync.TryChangeHaste(100, desired))
        {
            personalHaste = (owner, desired);
            DiagnosticLog.Info($"[PracticeHaste] Applied earned personal haste from 100 to {desired}.");
        }
    }


    public void RestoreSummonerBuddy() => SourceJobGaugeMirror.RestoreSummonerBuddyPet();

    // The zone-entry packet is a restoration snapshot. A practice job can change while staying in the zone.
    internal static Combat.CombatJobIdentity? PresentationJob(uint currentJob, int currentLevel, System.Text.Json.JsonElement snapshot)
    {
        if (currentLevel is not (90 or 100) || Combat.CombatJobCatalog.Find(currentJob) is not { } job ||
            snapshot.ValueKind != System.Text.Json.JsonValueKind.Object || !snapshot.TryGetProperty("job", out var key) ||
            key.ValueKind != System.Text.Json.JsonValueKind.String || !key.ValueEquals(job.Key) ||
            !snapshot.TryGetProperty("level", out var level) || level.ValueKind != System.Text.Json.JsonValueKind.Number ||
            !level.TryGetInt32(out var value) || value != currentLevel) return null;
        return job;
    }

    internal void PresentPeerJob(System.Text.Json.JsonElement snapshot, Func<IReadOnlyList<Combat.CombatJobModelAction>> buttons)
    {
        if (!Enabled || !SimActive || Plugin.Game.Paused || Plugin.Game.Mode != Game.SessionMode.Peer ||
            Plugin.Game.ActiveScenario is not Multiplayer.IRoomCombatScenario || gaugeSnapshot == null ||
            Plugin.Game.Player is not { Proxy: { Exists: true } proxy } player ||
            PresentationJob(proxy.ClassJob, proxy.Level, snapshot) is not { } job) return;
        int level = proxy.Level;
        var profile = level == 100 ? Combat.CombatJobActionPolicy.Level100GaugeProfile(job.Key) : null;
        if (level == 100 && profile == null) return;
        byte? returnPet = null;
        var hasOwnedSummon = false;
        if (job.JobId == 27)
        {
            var pet = Plugin.Game.World.Children.OfType<SimObjects.SimEnemy>().FirstOrDefault(e =>
                e.IsActive && !e.Dead && e.SpawnConfig.PetOwnership?.OwnerEntityId == player.EntityId);
            hasOwnedSummon = pet != null;
            if (pet != null || Natives.BattleCharas is ICombatPetCommandContext context &&
                context.ReadPetCommandContext(player.EntityId).LocalSummonerBuddyListed == true)
                returnPet = pet is { Proxy.Exists: true, SpawnConfig.PetOwnership.PetRowId: 10 or 14 or 30 or 31 or 32 or 46 } ? (byte)23 : (byte)0;
        }
        PresentOwnedJob(player.EntityId, job.JobId, snapshot, profile, returnPet, hasOwnedSummon, buttons,
            dragoon90Profile: level == 90 && job.Key == "DRG" ? Combat.CombatDsrDragoonNativeRules.Profile90 : null,
            samuraiFollowUps: level == 90 && job.Key == "SAM",
            commandPet: job.JobId == 31 && !player.Dead ? PeerQueen(player.EntityId, snapshot,
                Plugin.Game.World.Children.OfType<SimObjects.SimEnemy>()) : null);
    }

    // The private job feed owns the command window. Only the matching local
    // copy from the room's actor stream can supply a native Buddy identity.
    internal static Combat.CombatCommandPet? PeerQueen(uint owner, System.Text.Json.JsonElement snapshot,
        IEnumerable<SimObjects.SimEnemy> actors)
    {
        if (!snapshot.TryGetProperty("queenCanOverdrive", out var command) ||
            command.ValueKind != System.Text.Json.JsonValueKind.True) return null;
        Combat.CombatCommandPet? result = null;
        foreach (var actor in actors)
        {
            var config = actor.SpawnConfig;
            if (!actor.IsActive || actor.Dead || config.PetOwnership is not { PetRowId: 18 } pet ||
                pet.OwnerEntityId != owner) continue;
            if (result != null || actor.PacketSpawnPending || actor.PacketSpawnFailed ||
                actor.Proxy is not { Exists: true, IsModelReady: true } proxy || proxy.EntityId != actor.ExpectedPacketEntityId ||
                !Combat.CombatJobModelBridge.MatchesSummon(pet.PetRowId, config.BNpcBaseId, config.ModelCharaId, config.NameId, 31) ||
                !Multiplayer.PacketActor.OwnsPet(actor)) return null;
            result = new("QUEEN", pet.PetRowId, config.ModelCharaId, proxy.EntityId);
        }
        return result;
    }

    public void PresentJobGauge(Combat.CombatJobModelBridge model)
    {
        if (!Enabled || !SimActive || Plugin.Game.Paused ||
            Plugin.Game.Mode is not (Game.SessionMode.Local or Game.SessionMode.Host) &&
                !(Plugin.Game.Mode == Game.SessionMode.Peer && Plugin.Multiplayer?.PeerOwnsLocalCombat == true) ||
            gaugeSnapshot == null || model.LocalGaugeProfile == null ||
            Plugin.Game.Player?.Proxy is not { Exists: true } proxy || proxy.EntityId != model.SourceActor.EntityId ||
            PresentationJob(proxy.ClassJob, proxy.Level, model.Snapshot) is not { } job) return;
        // The selected solo seat synchronizes its own gauge/recasts and reports startup
        // failures. Only the actual party model may publish through this callback.
        if (Plugin.Game.Player is not { } player ||
            !ReferenceEquals(Plugin.Game.PartyCombat?.ExistingPlayerModel(player), model)) return;
        var (returnPet, hasOwnedSummon) = SourceJobGaugeMirror.SummonerState(model, job.JobId, ownsSummons: true);
        PresentOwnedJob(model.SourceActor.EntityId, job.JobId, model.Snapshot, model.LocalGaugeProfile, returnPet, hasOwnedSummon,
            () => model.Actions(), commandPet: model.LocalCommandPet?.ReadyCommandPet);
    }

    // The owner supplies a local or replayed snapshot. The same mirror writes the gauge, haste and charge timers.
    private void PresentOwnedJob(uint owner, uint job, System.Text.Json.JsonElement snapshot, string? profile,
        byte? returnPet, bool hasOwnedSummon, Func<IReadOnlyList<Combat.CombatJobModelAction>>? buttons,
        string? dragoon90Profile = null, bool samuraiFollowUps = false, Combat.CombatCommandPet? commandPet = null)
    {
        if (SourceJobGaugeMirror.TryApply(owner, job, snapshot, out var reason, dragoon90Profile, samuraiFollowUps,
            returnPet, profile, hasOwnedSummon, commandPet))
        {
            gaugeIssue = null;
            SyncPersonalHaste(owner);
        }
        else if (gaugeIssue != reason)
        {
            gaugeIssue = reason;
            DiagnosticLog.Warn($"[JobGauge] {reason}");
        }
        if (buttons == null) return;
        if (localRecasts.TryApply(owner, job, snapshot, buttons, out var recastReason)) recastIssue = null;
        else if (recastIssue != recastReason)
        {
            recastIssue = recastReason;
            DiagnosticLog.Warn($"[JobRecast] {recastReason}");
        }
    }

    // Answers the actions of jobs that have a kit in place of the handlers that write job state.
    private readonly Combat.Player.PlayerActionServer kitServer = new();

    public bool Enabled { get; private set; }

    public event Action<PlayerAction>? Acted;
    public IPlayerActionResponseResolver? DirectResponseResolver { get; set; }

    // The module only acts while the sim zone is loaded — never in a real duty / open
    // world, where the client is server-connected and our synthetic packets/writes
    // would be harmful.
    private static bool SimActive => Plugin.Game?.World.Map.IsInInstance ?? false;

    internal static bool ResurrectionInputLocked => SimActive && Plugin.Game?.Player?.ResurrectionActionLocked == true;

    public UserActions(ILocalPlayerInput hooks)
    {
        this.hooks = hooks;
        hooks.ActionExecuted += OnActionExecuted;
        // The server shows a swing to the party as it would any action.
        var autoAttacks = new AutoAttackHandler();
        autoAttacks.Swung += (actionId, targetId) => Acted?.Invoke(new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, targetId));
        handlers.Add(castMovement);
        handlers.Add(autoAttacks);
    }

    private bool Runs(IUserActionHandler handler) => Enabled || handler.RunsWhenDisabled;

    public void Enable() => Enabled = true;
    public void Disable()
    {
        RestoreFuka();
        SourceJobGaugeMirror.RestoreSummonerBuddyPet();
        localRecasts.Reset();
        recastIssue = null;
        Enabled = false;
    }

    private void ResetScenarioState()
    {
        RestoreFuka();
        SourceJobGaugeMirror.RestoreSummonerBuddyPet();
        localRecasts.Reset();
        recastIssue = null;
        castMovement.End();
        pendingResolve = false;
        pendingGroundPosition = null;
        inputSettlement.Clear();
        kitServer.Reset();
        if (!SimActive) return;
        foreach (var handler in handlers) if (Runs(handler)) handler.OnScenarioStart();
    }

    // Called before an interactive opening is shown. This is the reset boundary
    // for a pull whose countdown may contain real player preparation actions.
    public void PrepareScenarioStart() => ResetScenarioState();

    // Called by Game at scenario start. Interactive openings have already reset
    // at PrepareScenarioStart, so their pre-pull state survives this boundary.
    public void OnScenarioStart(bool preservePreparationState = false)
    {
        if (!preservePreparationState) ResetScenarioState();
        else
        {
            // Keep the native cast and job state. Only clear stale diagnostics
            // from the prior run.
            recastIssue = null;
            gaugeIssue = null;
        }
    }

    // Called by Game when the sim zone first loads (a true session start, not a restart within
    // an already-loaded zone). Snapshots unconditionally, so the restore stays correct even if the
    // module is enabled/disabled part-way through the session.
    public void OnSessionStart()
    {
        // The lift rewinds the sequence to here, so a number the last session processed comes again.
        var am = ActionManager.Instance();
        if (am != null) processedSeq = am->LastUsedActionSequence;
        gaugeSnapshot = JobGaugeEdit.Capture();
    }

    // Called by Game when the player leaves the sim zone.
    public void OnSessionEnd()
    {
        RestoreFuka();
        SourceJobGaugeMirror.RestoreSummonerBuddyPet();
        localRecasts.Reset();
        recastIssue = null;
        CancelPendingForPracticeJob();
        var practice = PracticeJobOverride.Current;
        var handledGauge = practice?.Active == true;
        practice?.Restore(gaugeSnapshot);
        if (!handledGauge && gaugeSnapshot is { } snapshot) JobGaugeEdit.Restore(snapshot);
        gaugeSnapshot = null;
        gaugeIssue = null;
    }

    public void CancelPendingForPracticeJob()
    {
        castMovement.End();
        pendingResolve = false; pendingGroundPosition = null; pendingMax = 0;
        var manager = ActionManager.Instance();
        if (manager != null) processedSeq = manager->LastUsedActionSequence;
    }

    // Called each frame by Plugin.OnFrameworkUpdate.
    public void Tick(float deltaSeconds)
    {
        if (!SimActive) return;
        SyncPersonalHaste();
        if (Enabled && !pendingResolve) AutoAttackHandler.CheckOpening();
        var sourceOwnsState = ModelOwnsJob;
        var kitOwnsJob = UseKitOwner(Enabled, false, kitServer.OwnsCurrentJob, sourceOwnsState);
        foreach (var handler in handlers)
            if (Runs(handler) && (!sourceOwnsState || !WritesJobState(handler)) && (!kitOwnsJob || !KitReplaces(handler)))
                handler.OnTick(deltaSeconds);
        if (!sourceOwnsState) kitServer.Tick(deltaSeconds);
        ResolvePendingCast();
    }

    private void OnActionExecuted(ActionType actionType, uint actionId, ulong targetId)
    {
        if (!SimActive) return;
        var am = ActionManager.Instance();
        if (am == null) return;
        var seq = am->LastUsedActionSequence;
        if (seq == processedSeq) return; // queued press / re-entrant fire — already handled
        if (ResurrectionInputLocked) { processedSeq = seq; return; }
        if (Enabled && Plugin.Game.Opening is { PlayerModelReady: false }) Plugin.Game.PreparePlayerInput();
        var inputAction = actionId;
        var adjusted = actionType == ActionType.Action
            ? (hooks as LocalPlayerInputHooks)?.IssuedAction(seq, actionId) ?? am->GetAdjustedActionId(actionId) : actionId;
        if (actionType == ActionType.Action && Plugin.Game?.World.Party is { ActionLevelCap: not null } syncedParty)
        {
            if (!syncedParty.AllowsActionLevel(adjusted)) return;
            actionId = adjusted;
        }
        else if (actionType == ActionType.Action && adjusted != 0 && adjusted != actionId &&
            (PeerOwnsButton(actionType, adjusted) || DirectResponseResolver is { OwnsJobState: true } resolver &&
            (Plugin.Game?.ActiveScenario is Scenarios.Training.TrainingScenario ||
             resolver.OwnsAction(new(PlayerActionStep.Resolved, actionType, adjusted, targetId, SourceSequence: seq)))))
            actionId = adjusted;
        processedSeq = seq;
        CaptureInputSettlement("accepted", actionId, seq);
        System.Numerics.Vector3? groundPosition = hooks is IPlayerGroundActionReadback ground &&
            ground.TryGetGroundAction(seq, actionId, out var capturedGround) ? capturedGround : null;

        // Effects resolve when the cast finishes. Instant (or made instant) → now; a real cast bar
        // this action started → deferred to completion (see ResolvePendingCast). The ActionId match
        // keeps oGCDs woven during another cast from being mistaken for a hard cast.
        var bc = (BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
        bool hardCast = bc != null && bc->CastInfo.IsCasting && bc->CastInfo.TotalCastTime > 0.1f
                        && (bc->CastInfo.ActionId == actionId || bc->CastInfo.ActionId == inputAction);
        if (Enabled && actionType == ActionType.Action && actionId is 17215 or 25798 && Plugin.Game?.CombatSession is { Ended: false })
            DiagnosticLog.Info($"[PracticePet] accepted={actionId} sequence={seq} cast={hardCast} opening={Plugin.Game.Opening != null} owned={ModelOwnsJob}");
        if (pendingResolve && pendingSourceSequence != seq) ResolvePendingCast(newCast: hardCast);
        if (Enabled && actionType == ActionType.Action && Plugin.Game is { } game &&
            (game.Opening != null || game.LastRun?.AttackPull != null) &&
            Natives.Data.Action(adjusted) is { CanTargetHostile: true } &&
            !(hardCast && game.ActiveScenario != null && Game.PullCountdown.Remaining(game) is > 0 and var left &&
                bc->CastInfo.TotalCastTime >= left))
        {
            try
            {
                if (game.PullOnAttack(targetId)) actionId = adjusted;
            }
            catch (Exception error) { DiagnosticLog.Warn($"[UserActions] Attack pull failed: {error.Message}"); }
        }
        if (UseKitOwner(Enabled, hardCast, kitServer.Owns(actionType, adjusted), ModelOwnsJob))
        {
            DispatchKit(new PlayerAction(PlayerActionStep.Resolved, actionType, adjusted, targetId, SourceSequence: seq, GroundPosition: groundPosition));
            return;
        }
        if (Enabled && !PeerOwnsButton(actionType, actionId) && DirectResponseResolver != null)
        {
            try { DirectResponseResolver.ObserveAccepted(new(hardCast ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
                actionType, actionId, targetId, hardCast ? bc->CastInfo.TotalCastTime : 0, seq, groundPosition)); }
            catch (Exception error) { DiagnosticLog.Warn("[UserActions] Accepted input observation failed: " + error); }
        }
        if (hardCast)
        {
            pendingResolve = true;
            pendingType = actionType;
            pendingAction = actionId;
            pendingNativeCast = bc->CastInfo.ActionId;
            castMovement.Begin(pendingNativeCast, actionId, targetId, seq);
            pendingTarget = targetId;
            pendingSourceSequence = seq;
            pendingGroundPosition = groundPosition;
            pendingTotal = bc->CastInfo.TotalCastTime;
            pendingMax = bc->CastInfo.CurrentCastTime;
            var start = new PlayerAction(PlayerActionStep.CastStarted, actionType, actionId, targetId, pendingTotal, seq, groundPosition);
            Acted?.Invoke(start);
            if (Enabled && actionType == ActionType.Action && Plugin.Game?.World.Party.LimitBreakEncounter != null &&
                LimitBreakHandler.IsLimitBreak(actionId))
            {
                handlers.OfType<LimitBreakHandler>().Single().OnEncounterCastStart(start);
                return;
            }
            var sourceOwnsAction = PeerOwnsButton(actionType, actionId) || Enabled && DirectResponseResolver?.OwnsAction(start) == true;
            foreach (var handler in handlers)
                if (Runs(handler) && (!sourceOwnsAction || !WritesJobState(handler))) handler.OnCastStart(actionType, actionId);
        }
        else
        {
            DispatchResolved(new PlayerAction(PlayerActionStep.Resolved, actionType, actionId, targetId, SourceSequence: seq, GroundPosition: groundPosition));
        }
    }

    // Fires the deferred hard-cast effects once the cast completes; drops them if it was interrupted.
    private void ResolvePendingCast(bool newCast = false)
    {
        if (!pendingResolve) return;
        var bc = (BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
        if (bc == null) { castMovement.End(); pendingResolve = false; pendingGroundPosition = null; return; }

        var locked = ResurrectionInputLocked;
        if (!locked && !newCast && bc->CastInfo.IsCasting && bc->CastInfo.ActionId == pendingNativeCast)
        {
            if (bc->CastInfo.CurrentCastTime > pendingMax) pendingMax = bc->CastInfo.CurrentCastTime;
            return;
        }

        // Cast ended: apply only if it reached the slidecast window, which an interrupt never does.
        var completed = !locked && !castMovement.Interrupted && pendingMax >= pendingTotal - Plugin.Config.CastInterruptThreshold;
        if (Enabled && pendingType == ActionType.Action && pendingAction is 17215 or 25798 && Plugin.Game?.CombatSession is { Ended: false })
            DiagnosticLog.Info($"[PracticePet] cast={pendingAction} sequence={pendingSourceSequence} completed={completed} " +
                $"elapsed={pendingMax:F3}/{pendingTotal:F3} movement={castMovement.Interrupted} locked={locked}");
        if (completed)
        {
            DispatchResolved(new PlayerAction(PlayerActionStep.Resolved, pendingType, pendingAction, pendingTarget, SourceSequence: pendingSourceSequence, GroundPosition: pendingGroundPosition));
        }
        else
        {
            CaptureInputSettlement("interrupted", pendingAction, pendingSourceSequence);
            var interrupted = new PlayerAction(PlayerActionStep.Interrupted, pendingType, pendingAction, pendingTarget, SourceSequence: pendingSourceSequence, GroundPosition: pendingGroundPosition);
            if (!PeerOwnsButton(pendingType, pendingAction)) DirectResponseResolver?.ObserveInterrupted(interrupted);
            Acted?.Invoke(interrupted);
            var sourceOwnsAction = PeerOwnsButton(pendingType, pendingAction) || Enabled && DirectResponseResolver?.OwnsAction(interrupted) == true;
            foreach (var handler in handlers)
                if (Runs(handler) && (!sourceOwnsAction || !WritesJobState(handler))) handler.OnCastInterrupted(pendingType, pendingAction);
        }
        castMovement.End();
        pendingResolve = false;
        pendingGroundPosition = null;
        pendingMax = 0;
    }

    public void Dispose() => hooks.ActionExecuted -= OnActionExecuted;

    private void DispatchKit(PlayerAction action)
    {
        Acted?.Invoke(action);
        foreach (var handler in handlers)
            if (Runs(handler) && !KitReplaces(handler)) handler.OnAction(action);
        kitServer.Accept(action);
    }

    // The handlers a kit's server takes over: everything that answers with job state, except the
    // auto-attack timer and cast-time statuses, which the kit leaves to them.
    private static bool KitReplaces(IUserActionHandler handler) => handler is
        JobActionHandler or ComboHandler or TimedGaugeHandler or
        SamuraiStateHandler or BlackMageStateHandler or SummonerStateHandler or AstrologianStateHandler or
        MonkStateHandler or PictomancerStateHandler or DancerStateHandler or ViperStateHandler or NinjaStateHandler;

    internal static bool UseKitOwner(bool enabled, bool hardCast, bool kitOwns, bool sourceOwnsState)
        => enabled && !hardCast && kitOwns && !sourceOwnsState;

    private void DispatchResolved(PlayerAction action)
    {
        CaptureInputSettlement("beforeHandlers", action.ActionId, action.SourceSequence);
        Acted?.Invoke(action);
        if (PeerOwnsButton(action.ActionType, action.ActionId)) return;
        if (Enabled && action.ActionType == ActionType.Action && Plugin.Game?.World.Party.LimitBreakEncounter != null &&
            LimitBreakHandler.IsLimitBreak(action.ActionId))
        {
            handlers.OfType<LimitBreakHandler>().Single().OnAction(action);
            CaptureInputSettlement("afterHandlers", action.ActionId, action.SourceSequence);
            return;
        }
        var sourceOwnsAction = Enabled && DirectResponseResolver?.OwnsAction(action) == true;
        IPreparedPlayerActionResponse? prepared = null;
        if (Enabled && DirectResponseResolver != null)
        {
            try { prepared = DirectResponseResolver.Prepare(action); }
            catch (Exception error) { DiagnosticLog.Warn(sourceOwnsAction
                ? "[UserActions] Source-owned planning failed; legacy response remains suppressed: " + error
                : "[UserActions] Direct response planning failed; existing handlers retained: " + error); }
        }
        DispatchResponseHandlers(action, handlers, Runs, prepared,
            (combo, resolved) => combo.OnActionWithSequence(resolved.ActionType, resolved.ActionId, resolved.SourceSequence),
            error => DiagnosticLog.Warn("[UserActions] Direct response commit is uncertain; a second response is suppressed: " + error),
            sourceOwnsAction);
        CaptureInputSettlement("afterHandlers", action.ActionId, action.SourceSequence);
    }

    private void CaptureInputSettlement(string stage, uint actionId, ushort sequence)
    {
        if (!Plugin.Framework.IsInFrameworkUpdateThread || !SimActive) return;
        var player = (BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
        if (player == null) return;
        var freecure = new List<object>();
        foreach (var status in player->StatusManager.Status)
            if (status.StatusId == 155)
                freecure.Add(new { status.StatusId, SourceId = status.SourceObject.ObjectId, status.RemainingTime });
        if (inputSettlement.Count == 192) inputSettlement.Dequeue();
        inputSettlement.Enqueue(new { Stage = stage, ActionId = actionId, SourceSequence = sequence,
            EntityId = player->EntityId, Job = player->ClassJob, Level = player->Level, Mana = player->Mana, MaxMana = player->MaxMana,
            NativeFreecure = freecure.ToArray(), SimulatedFreecure = Plugin.Game?.Player?.HasStatus(155) == true,
            Time = Plugin.Game?.World.Events.Elapsed, Scope = "Read-only action-phase resource/status observations; native MP ownership is not inferred." });
    }

    internal static void DispatchResponseHandlers(PlayerAction action, IEnumerable<IUserActionHandler> handlers, Func<IUserActionHandler, bool> runs,
        IPreparedPlayerActionResponse? prepared, Action<ComboHandler, PlayerAction> fallback, Action<Exception> uncertain,
        bool exclusiveJobState = false)
    {
        if (exclusiveJobState)
        {
            PlayerActionResponseDisposition disposition;
            try
            {
                disposition = prepared?.Commit() ?? PlayerActionResponseDisposition.Fallback;
            }
            catch (Exception error) { uncertain(error); return; }
            if (disposition != PlayerActionResponseDisposition.Owned)
                uncertain(new InvalidOperationException($"Owned action {action.ActionId} input {action.SourceSequence} returned {disposition}. No replay."));
            return;
        }
        foreach (var handler in handlers)
        {
            if (!runs(handler)) continue;
            if (handler is ComboHandler combo)
            {
                var disposition = PlayerActionResponseDisposition.Fallback;
                if (prepared != null)
                {
                    try { disposition = prepared.Commit(); }
                    catch (Exception error)
                    {
                        disposition = PlayerActionResponseDisposition.Uncertain;
                        uncertain(error);
                    }
                }
                if (disposition == PlayerActionResponseDisposition.Fallback) fallback(combo, action);
            }
            else handler.OnAction(action);
        }
    }

    internal static bool WritesJobState(IUserActionHandler handler) => handler is
        JobActionHandler or CastTimeHandler or ComboHandler or TimedGaugeHandler or AutoAttackHandler or
        SamuraiStateHandler or BlackMageStateHandler or SummonerStateHandler or AstrologianStateHandler or
        MonkStateHandler or PictomancerStateHandler or DancerStateHandler or ViperStateHandler or NinjaStateHandler;
}
