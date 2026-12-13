using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Implementations.Pointers;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.UserActions.Jobs;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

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
    private (uint Owner, byte Haste)? personalHaste;

    private void RestoreFuka()
    {
        if (personalHaste is not { } active) return;
        if (Plugin.ObjectTable.LocalPlayer?.EntityId == active.Owner && ZoneControl.Current?.IsContained == true &&
            LevelSync.TryChangeHaste(active.Haste, 100))
            DiagnosticLog.Info($"[PracticeHaste] Restored personal haste from {active.Haste} to 100.");
        personalHaste = null;
    }

    private byte DesiredPersonalHaste(uint owner)
    {
        if (Plugin.Game.LastRun is not { Ended: false } || !Enabled || DirectResponseResolver?.OwnsJobState != true ||
            Plugin.Game.Player is not { Dead: false, Proxy: { Exists: true, Level: 90 or 100 } proxy } player ||
            player.EntityId != owner) return 100;
        return proxy.ClassJob switch
        {
            34 when player.FindStatus(1299, player.GameObjectId) is { RemainingTime: > 0 } => 87,
            41 when player.FindStatus(3669, player.GameObjectId) is { RemainingTime: > 0 } => 85,
            25 when player.FindStatus(738) is { RemainingTime: > 0 } => 85,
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

    public void PresentJobGauge(Combat.CombatJobModelBridge model)
    {
        if (!Enabled || !SimActive || Plugin.Game.Paused || Plugin.Game.Mode != Game.SessionMode.Local || gaugeSnapshot is not { } original || model.LocalGaugeProfile == null) return;
        byte? returnPet = null;
        bool hasOwnedSummon = original.ClassJobId == 27 && model.Summons is [{ State: "pending" or "ready" }];
        if (original.ClassJobId == 27 && (hasOwnedSummon || model.Summons is [{ State: "registered" }] ||
            Natives.BattleCharas is ICombatPetCommandContext pets &&
            pets.ReadPetCommandContext(model.SourceActor.EntityId).LocalSummonerBuddyListed == true))
            returnPet = model.Summons is [{ State: "ready", Pawn: not null, PetRow: 10 or 14 or 30 or 31 or 32 or 46 }] ? (byte)23 : (byte)0;
        if (SourceJobGaugeMirror.TryApply(model.SourceActor.EntityId, original.ClassJobId, model.Snapshot, out var reason, returnPet: returnPet, localGaugeProfile: model.LocalGaugeProfile, hasOwnedArenaSummon: hasOwnedSummon))
        {
            gaugeIssue = null;
            SyncPersonalHaste(model.SourceActor.EntityId);
        }
        else if (gaugeIssue != reason)
        {
            gaugeIssue = reason;
            DiagnosticLog.Warn($"[JobGauge] {reason}");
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

    public UserActions(ILocalPlayerInput hooks)
    {
        this.hooks = hooks;
        hooks.ActionExecuted += OnActionExecuted;
        // The server shows a swing to the party as it would any action.
        var autoAttacks = new AutoAttackHandler(kitServer.WeaponBonuses);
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
        Enabled = false;
    }

    // Called by Game at scenario start.
    public void OnScenarioStart()
    {
        RestoreFuka();
        SourceJobGaugeMirror.RestoreSummonerBuddyPet();
        castMovement.End();
        pendingResolve = false;
        pendingGroundPosition = null;
        inputSettlement.Clear();
        kitServer.Reset();
        if (!SimActive) return;
        foreach (var handler in handlers) if (Runs(handler)) handler.OnScenarioStart();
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
        CancelPendingForPracticeJob();
        PracticeJobOverride.Current?.Restore();
        if (gaugeSnapshot is { } snapshot) JobGaugeEdit.Restore(snapshot);
        gaugeSnapshot = null;
        gaugeIssue = null;
    }

    internal void CancelPendingForPracticeJob()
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
        var sourceOwnsState = Enabled && DirectResponseResolver?.OwnsJobState == true;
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
        processedSeq = seq;
        var inputAction = actionId;
        var adjusted = actionType == ActionType.Action ? am->GetAdjustedActionId(actionId) : actionId;
        if (actionType == ActionType.Action && Plugin.Game?.World.Party is { ActionLevelCap: not null } syncedParty)
        {
            if (!syncedParty.AllowsActionLevel(adjusted)) return;
            actionId = adjusted;
        }
        CaptureInputSettlement("accepted", actionId, seq);
        System.Numerics.Vector3? groundPosition = hooks is IPlayerGroundActionReadback ground &&
            ground.TryGetGroundAction(seq, actionId, out var capturedGround) ? capturedGround : null;

        // Effects resolve when the cast finishes. Instant (or made instant) → now; a real cast bar
        // this action started → deferred to completion (see ResolvePendingCast). The ActionId match
        // keeps oGCDs woven during another cast from being mistaken for a hard cast.
        var bc = (BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
        bool hardCast = bc != null && bc->CastInfo.IsCasting && bc->CastInfo.TotalCastTime > 0.1f
                        && (bc->CastInfo.ActionId == actionId || bc->CastInfo.ActionId == inputAction);
        if (UseKitOwner(Enabled, hardCast, kitServer.Owns(actionType, adjusted), DirectResponseResolver?.OwnsJobState == true))
        {
            DispatchKit(new PlayerAction(PlayerActionStep.Resolved, actionType, adjusted, targetId, SourceSequence: seq, GroundPosition: groundPosition));
            return;
        }
        if (Enabled && DirectResponseResolver != null)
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
            Acted?.Invoke(new PlayerAction(PlayerActionStep.CastStarted, actionType, actionId, targetId, pendingTotal, seq, groundPosition));
            var sourceOwnsAction = Enabled && DirectResponseResolver?.OwnsAction(new(PlayerActionStep.CastStarted, actionType, actionId, targetId, pendingTotal, seq, groundPosition)) == true;
            foreach (var handler in handlers)
                if (Runs(handler) && (!sourceOwnsAction || !WritesJobState(handler))) handler.OnCastStart(actionType, actionId);
        }
        else
        {
            DispatchResolved(new PlayerAction(PlayerActionStep.Resolved, actionType, actionId, targetId, SourceSequence: seq, GroundPosition: groundPosition));
        }
    }

    // Fires the deferred hard-cast effects once the cast completes; drops them if it was interrupted.
    private void ResolvePendingCast()
    {
        if (!pendingResolve) return;
        var bc = (BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
        if (bc == null) { castMovement.End(); pendingResolve = false; pendingGroundPosition = null; return; }

        if (bc->CastInfo.IsCasting && bc->CastInfo.ActionId == pendingNativeCast)
        {
            if (bc->CastInfo.CurrentCastTime > pendingMax) pendingMax = bc->CastInfo.CurrentCastTime;
            return;
        }

        // Cast ended: apply only if it reached the slidecast window, which an interrupt never does.
        if (!castMovement.Interrupted && pendingMax >= pendingTotal - Plugin.Config.CastInterruptThreshold)
        {
            var am = ActionManager.Instance();
            if (am != null) processedSeq = am->LastUsedActionSequence; // dedup any re-entrant combo fire during dispatch
            DispatchResolved(new PlayerAction(PlayerActionStep.Resolved, pendingType, pendingAction, pendingTarget, SourceSequence: pendingSourceSequence, GroundPosition: pendingGroundPosition));
        }
        else
        {
            CaptureInputSettlement("interrupted", pendingAction, pendingSourceSequence);
            var interrupted = new PlayerAction(PlayerActionStep.Interrupted, pendingType, pendingAction, pendingTarget, SourceSequence: pendingSourceSequence, GroundPosition: pendingGroundPosition);
            DirectResponseResolver?.ObserveInterrupted(interrupted);
            Acted?.Invoke(interrupted);
            var sourceOwnsAction = Enabled && DirectResponseResolver?.OwnsAction(interrupted) == true;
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
            if (disposition == PlayerActionResponseDisposition.Fallback)
                uncertain(new InvalidOperationException("A source-owned action has no confirmed prepared response; legacy execution is suppressed."));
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
