using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using Dalamud.Utility.Signatures;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Native.Implementations;

// Hooks the native action and movement input paths to observe the local player's input and
// steer them.
//
// Signatures and detour shapes lifted from FFXIV-RaidsRewritten's PlayerMovementOverride.cs /
// ActionManagerEx.cs (which credit awgil's vnavmesh + bossmod).
public sealed unsafe class LocalPlayerInputHooks : ILocalPlayerInput, IPlayerGroundActionReadback, IPracticeHotbar
{
    public bool CanReadNativeCombo => true;
    public event Action<ActionType, uint, ulong>? ActionExecuted;
    private (uint Entity, ushort Sequence, uint Action, Vector3 Position)? groundAction;

    // The native action manager exposes only the most recent request. Keep
    // caster fields already read back at issuance through the short queue window.
    // A later input can neither change the location nor authorize a new field.
    private readonly record struct IssuedField(uint Entity, long Life, Game.DamageEventContext Context,
        ushort Sequence, uint Action, Vector3 Position, double At, Game.ScenarioSession Session);
    private readonly IssuedField?[] issuedFields = new IssuedField?[8];

    public bool TryGetGroundAction(ushort sourceSequence, uint actionId, out Vector3 worldPosition)
    {
        worldPosition = default;
        if (sourceSequence == 0 || ZoneControl.Current?.IsContained != true ||
            Plugin.ObjectTable.LocalPlayer is not { } player || ActionManager.Instance() == null) return false;
        var game = Plugin.Game;
        var slot = sourceSequence % issuedFields.Length;
        if (ActionManager.Instance()->LastUsedActionSequence == sourceSequence)
        {
            if (groundAction is not { } captured || captured.Entity != player.EntityId ||
                captured.Sequence != sourceSequence || captured.Action != actionId) return false;
            worldPosition = captured.Position;
            if (CasterField(actionId) && player.ClassJob.RowId == 25 && game.Player is { } actor &&
                actor.EntityId == player.EntityId && game.CombatSession is { Ended: false } session)
                issuedFields[slot] = new(player.EntityId, actor.LifeRevision, game.World.DamageContext,
                    sourceSequence, actionId, worldPosition, game.Events.CombatElapsed, session);
            return true;
        }
        if (!CasterField(actionId) || player.ClassJob.RowId != 25 || game.CombatSession is not { Ended: false } currentSession ||
            game.Player is not { Dead: false } current || issuedFields[slot] is not { } issued ||
            !ReferenceEquals(issued.Session, currentSession) ||
            issued.Sequence != sourceSequence || issued.Action != actionId || issued.Entity != player.EntityId ||
            current.EntityId != issued.Entity || current.LifeRevision != issued.Life || game.World.DamageContext != issued.Context ||
            game.Events.CombatElapsed - issued.At is < 0 or > 1) return false;
        worldPosition = issued.Position;
        return true;
    }

    // --- Player activity signals (read by SimPlayer to drive Party.Player.IsMoving/IsActing) ---
    // The engine's own per-frame movement sample (the signal bossmod reads): input intent, not a
    // position delta.
    public bool MovementInputActive { get; private set; }

    public ulong AutoAttackTargetId => IsAutoAttacking ? Plugin.TargetManager.Target?.GameObjectId ?? 0 : 0;
    public void StopAutoAttack(ulong expectedTarget)
    {
        var native = (BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
        if (expectedTarget == 0 || native == null || native->CastInfo.IsCasting || AutoAttackTargetId != expectedTarget) return;
        var ui = UIState.Instance();
        if (ui != null && Hotbar.Addresses.CancelCast.Value != 0) ui->Hotbar.CancelCast();
        if (Plugin.TargetManager.Target?.GameObjectId == expectedTarget) Plugin.TargetManager.Target = null;
    }
    public bool IsAutoAttacking => UIState.Instance()->WeaponState.AutoAttackState.IsAutoAttacking;

    // State poll: a jump is always self-initiated.
    public bool IsJumping => Plugin.Condition[ConditionFlag.Jumping];

    // Latched on a real action press; drained once per frame by SimPlayer.
    private bool actionUsedSincePoll;
    public bool PollActionUsed()
    {
        var used = actionUsedSincePoll;
        actionUsedSincePoll = false;
        return used;
    }

    // Debug aid for pinning down a real action id; DebugMenu shows these.
    private const int RecentActionsCapacity = 50;
    private readonly Queue<(uint ActionId, ActionType Type)> recentActions = new();
    public IReadOnlyCollection<(uint ActionId, ActionType Type)> RecentActions => recentActions;

    private void RecordRecentAction(uint actionId, ActionType type)
    {
        // GeneralAction 1 is the auto-attack engage/re-engage action -- fires constantly, pure noise here.
        if (type == ActionType.GeneralAction && actionId == 1) return;
        ZoneControl.NoteActionPressed(type, actionId);
        recentActions.Enqueue((actionId, type));
        while (recentActions.Count > RecentActionsCapacity) recentActions.Dequeue();
        var jobId = Plugin.ObjectTable.LocalPlayer?.ClassJob.RowId;
        Core.DiagnosticLog.Info($"[LocalPlayerInputHooks] Action pressed: {actionId} ({type}) -- {Natives.Data.ActionName(actionId)} (job={jobId}).");
    }

    // Edge-triggered gain/loss logging; reads the local player directly so it works with no
    // scenario running.
    // Counted, not just present: the same id can be held twice.
    private readonly Dictionary<ushort, int> lastLoggedStatusCounts = new();

    private void ScanAndLogActiveStatuses()
    {
        var localPlayer = Plugin.ObjectTable.LocalPlayer;
        if (localPlayer == null) return;
        var bc = (BattleChara*)localPlayer.Address;
        if (bc == null) return;
        var jobId = localPlayer.ClassJob.RowId;
        var current = new Dictionary<ushort, (int Count, float Remaining)>();
        foreach (var status in bc->StatusManager.Status)
        {
            if (status.StatusId == 0) continue;
            var seen = current.GetValueOrDefault(status.StatusId);
            current[status.StatusId] = (seen.Count + 1, status.RemainingTime);
        }
        foreach (var (gained, (count, remaining)) in current)
            if (count > lastLoggedStatusCounts.GetValueOrDefault(gained))
                Core.DiagnosticLog.Info($"[LocalPlayerInputHooks] Status gained: {gained} -- {Natives.Data.StatusName(gained)} (job={jobId}, duration={remaining:F1}, x{count}).");
        foreach (var lost in lastLoggedStatusCounts.Keys.Except(current.Keys))
            Core.DiagnosticLog.Info($"[LocalPlayerInputHooks] Status lost: {lost} -- {Natives.Data.StatusName(lost)} (job={jobId}).");
        lastLoggedStatusCounts.Clear();
        foreach (var (id, (count, _)) in current) lastLoggedStatusCounts[id] = count;
    }

    // Latched whenever the game calls Hotbar.CancelCast — i.e. the player requested a
    // cast cancel (ESC / the cancel-cast keybind, however it's bound; also cancels
    // auto-attack). This is the outgoing intent the server would act on; the sim
    // firewall eats that round-trip, so UserActions drains this each frame and
    // synthesizes the interrupt itself.
    private bool cancelCastRequested;
    public bool PollCancelCast()
    {
        var requested = cancelCastRequested;
        cancelCastRequested = false;
        return requested;
    }

    private delegate void RMIWalkDelegate(void* self, float* sumLeft, float* sumForward, float* sumTurnLeft, byte* haveBackwardOrStrafe, byte* a6, byte bAdditiveUnk);
    [Signature("E8 ?? ?? ?? ?? 80 7B 3E 00 48 8D 3D")]
    private Hook<RMIWalkDelegate> rmiWalkHook = null!;

    private readonly Hook<ActionManager.Delegates.Update> updateHook;
    private readonly Hook<ActionManager.Delegates.UseAction> useActionHook;
    private readonly Hook<ActionManager.Delegates.UseActionLocation> useActionLocationHook;
    private readonly Hook<ActionManager.Delegates.GetAdjustedCastTime> adjustedCastHook;
    private readonly Hook<Hotbar.Delegates.CancelCast> cancelCastHook;
    private readonly PracticeMarkerInput markers;
    private readonly PracticeActionHotbar practiceHotbar;
    bool IPracticeHotbar.Available => practiceHotbar.Available && markers.HasHotbar;
    void IPracticeHotbar.Release(ILocalActionSet run) => practiceHotbar.Release(run);

    public LocalPlayerInputHooks(IGameInteropProvider hook)
    {
        try
        {
            hook.InitializeFromAttributes(this);

            updateHook = hook.HookFromAddress<ActionManager.Delegates.Update>(
                ActionManager.Addresses.Update.Value, UpdateDetour);
            useActionHook = hook.HookFromAddress<ActionManager.Delegates.UseAction>(
                ActionManager.Addresses.UseAction.Value, UseActionDetour);
            useActionLocationHook = hook.HookFromAddress<ActionManager.Delegates.UseActionLocation>(
                ActionManager.Addresses.UseActionLocation.Value, UseActionLocationDetour);
            adjustedCastHook = hook.HookFromAddress<ActionManager.Delegates.GetAdjustedCastTime>(
                ActionManager.Addresses.GetAdjustedCastTime.Value, GetAdjustedCastTimeDetour);
            cancelCastHook = hook.HookFromAddress<Hotbar.Delegates.CancelCast>(
                Hotbar.Addresses.CancelCast.Value, CancelCastDetour);

            rmiWalkHook.Enable();
            updateHook.Enable();
            useActionHook.Enable();
            useActionLocationHook.Enable();
            adjustedCastHook.Enable();
            cancelCastHook.Enable();
            practiceHotbar = new PracticeActionHotbar(hook);
            markers = new PracticeMarkerInput(hook, practiceHotbar);
        }
        catch (Exception installation)
        {
            // Installation publishes this owner only after construction succeeds.
            try { Dispose(); }
            catch (Exception rollback) { throw new AggregateException(installation, rollback); }
            throw;
        }
    }

    public void Dispose()
    {
        var cleanup = new CleanupSteps();
        cleanup.Release(markers);
        cleanup.Release(practiceHotbar);
        groundAction = null;
        Array.Clear(issuedFields);
        cleanup.Release(rmiWalkHook);
        cleanup.Release(updateHook);
        cleanup.Release(useActionHook);
        cleanup.Release(useActionLocationHook);
        cleanup.Release(adjustedCastHook);
        cleanup.Release(cancelCastHook);
        cleanup.ThrowIfFailed();
    }

    // The client decides whether to begin a cast before publishing the issued
    // sequence. Preserve its proc output, queue, cancellation and completion path.
    private int GetAdjustedCastTimeDetour(ActionType type, uint action, bool applyProcs, ActionManager.CastTimeProc* proc)
    {
        var native = adjustedCastHook.Original(type, action, applyProcs, proc);
        if (!applyProcs || native <= 0 || type != ActionType.Action || ZoneControl.Current?.IsContained != true ||
            !Plugin.Framework.IsInFrameworkUpdateThread || Natives.UserActions is not UserActions.UserActions actions)
            return native;
        return actions.AdjustCastMilliseconds(action, native);
    }

    // The player asked to cancel their cast; latch it and let the original run (its
    // outgoing packet is firewalled in the sim, so it has no visible effect here).
    private void CancelCastDetour(Hotbar* thisPtr)
    {
        cancelCastRequested = true;
        cancelCastHook.Original(thisPtr);
    }

    private Vector2? steerDirection;
    private Vector3? steerDestination;
    private float steerTolerance, steerMaximumSpeed;
    private long lastSteerSampleAt;
    private int steerSampleFrames;
    private float steerSampleSeconds, steerMaximumFrame;

    public void Steer(Vector2? direction, float speed)
    {
        steerDestination = null;
        steerDirection = direction is { } d && d.LengthSquared() > 0f ? Vector2.Normalize(d) : null;
        if (steerDirection == null)
        {
            lastSteerSampleAt = 0;
            steerSampleFrames = 0;
            steerSampleSeconds = steerMaximumFrame = 0;
        }
    }

    public void SteerTo(Vector3 destination, float speed, float tolerance)
    {
        steerDirection = null;
        steerDestination = destination;
        steerTolerance = tolerance;
        steerMaximumSpeed = MathF.Max(8.3f, speed);
    }
    private void RMIWalkDetour(void* self, float* sumLeft, float* sumForward, float* sumTurnLeft, byte* haveBackwardOrStrafe, byte* a6, byte bAdditiveUnk)
    {
        rmiWalkHook.Original(self, sumLeft, sumForward, sumTurnLeft, haveBackwardOrStrafe, a6, bAdditiveUnk);
        // self is a MoveControllerSubMemberForMine*; the sums are its move vector.
        MovementInputActive = *sumLeft != 0 || *sumForward != 0;
        var framework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance();
        var frame = framework == null ? 0f : framework->FrameDeltaTime;
        var steering = steerDirection;
        if (steerDestination is { } goal && Plugin.ObjectTable.LocalPlayer is { } local)
            steering = BoundedSteering.Approach(new(local.Position.X, local.Position.Z), new(goal.X, goal.Z),
                steerTolerance, steerMaximumSpeed, frame);
        // bAdditiveUnk != 0 is the game's second, additive sample; bossmod only steers the first.
        if (steering is { } dir && bAdditiveUnk == 0 && SteerReference() is { } reference)
        {
            var relative = MathF.Atan2(dir.X, dir.Y) - reference;
            var strength = dir.Length();
            var now = Environment.TickCount64;
            steerSampleFrames++;
            steerSampleSeconds += frame;
            steerMaximumFrame = MathF.Max(steerMaximumFrame, frame);
            if (now - lastSteerSampleAt >= 500 && Plugin.ObjectTable.LocalPlayer is { } player)
            {
                var wall = lastSteerSampleAt == 0 ? 0 : now - lastSteerSampleAt;
                lastSteerSampleAt = now;
                var mode = Plugin.GameConfig.UiControl.TryGetUInt("MoveMode", out var configured) ? configured.ToString() : "unknown";
                var control = FFXIVClientStructs.FFXIV.Client.Game.Control.Control.Instance();
                var manager = ActionManager.Instance();
                Core.DiagnosticLog.Info($"[PlayerSteer] mode={mode} pos=({player.Position.X:F2},{player.Position.Z:F2}) rotation={player.Rotation:F3} direction=({dir.X:F3},{dir.Y:F3}) reference={reference:F3} input=({*sumLeft:F3},{*sumForward:F3}) backOrStrafe={*haveBackwardOrStrafe} output=({MathF.Sin(relative) * strength:F3},{MathF.Cos(relative) * strength:F3}) walking={(control != null && control->IsWalking)} lock={(manager == null ? 0 : manager->AnimationLock):F3} frames={steerSampleFrames} gameSeconds={steerSampleSeconds:F3} maxFrame={steerMaximumFrame:F3} wallMs={wall}.");
                steerSampleFrames = 0;
                steerSampleSeconds = steerMaximumFrame = 0;
            }
            *sumLeft = MathF.Sin(relative) * strength;
            *sumForward = MathF.Cos(relative) * strength;
            *haveBackwardOrStrafe = 0;
        }
    }

    // The angle the move vector is relative to (bossmod's MovementOverride): the character's
    // facing in standard mode, the camera's back in legacy mode. Null with no player or camera.
    private static float? SteerReference()
    {
        var player = Plugin.ObjectTable.LocalPlayer;
        if (player == null) return null;
        var legacy = Plugin.GameConfig.UiControl.TryGetUInt("MoveMode", out var mode) && mode == 1;
        if (!legacy) return player.Rotation;
        var camera = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance()->GetActiveCamera();
        var render = camera != null ? camera->SceneCamera.RenderCamera : null;
        if (render == null) return null;
        var view = render->ViewMatrix;
        return MathF.Atan2(view.M13, view.M33) + MathF.PI;
    }

    // Reject before native queue acceptance. Movement sampling and cast cancellation stay live.
    private static bool ResurrectionInputLocked => ZoneControl.Current?.IsContained == true &&
        AnoMech.Core.UserActions.UserActions.ResurrectionInputLocked;

    internal static ILocalActionSet? PracticeActions(ActionType type) =>
        type == ActionType.Action && ZoneControl.Current?.IsContained == true &&
        Plugin.Game is { Mode: Game.SessionMode.Local, ActiveScenario: ILocalActionSet actions }
            ? actions : null;

    private void UpdateDetour(ActionManager* self)
    {
        if (self->ActionQueued && (ResurrectionInputLocked || PracticeActions(self->QueuedActionType) != null))
            self->ActionQueued = false;
        practiceHotbar?.CheckOwner();
        updateHook.Original(self);
        if (placingFairy != null && (ZoneControl.Current?.IsContained != true ||
            self->AreaTargetingActionType != ActionType.PetAction || self->AreaTargetingActionId != (uint)Combat.FairyOrder.Place))
            placingFairy = null;
        ScanAndLogActiveStatuses();
    }

    // Keep the button and its pre-execution replacement together for this callback.
    // A nested location request can finish before the outer action returns.
    private (ushort Sequence, uint Button, uint Action)? issuedAction;
    private (uint Button, uint Adjusted, ulong Target)? admittedButton;
    internal uint? IssuedAction(ushort sequence, uint button) =>
        issuedAction is { } entry && entry.Sequence == sequence && entry.Button == button ? entry.Action : null;

    private static uint CaptureAction(ActionManager* self, ActionType type, uint button) =>
        type == ActionType.Action && ZoneControl.Current?.IsContained == true ? self->GetAdjustedActionId(button) : 0;

    // Zero-range fields are issued both as ordinary hotbar actions and nested location
    // actions. Normalize only an issued sequence, never a queued button or a cursor spell.
    internal static bool CasterField(uint action) => action is Combat.CombatDsrLeyLinesRules.Action or Combat.CombatDsrLeyLinesRules.Retrace;

    private void PublishAction(ActionManager* self, ActionType type, uint button, uint adjusted, ulong target)
    {
        if (type == ActionType.Action && ZoneControl.Current?.IsContained == true &&
            CasterField(adjusted != 0 ? adjusted : button) && Plugin.ObjectTable.LocalPlayer is { } caster)
        {
            var field = adjusted != 0 ? adjusted : button;
            groundAction = (caster.EntityId, self->LastUsedActionSequence, field, caster.Position);
            target = Combat.CombatDsrLeyLinesRules.GroundTarget;
        }
        var previous = issuedAction;
        issuedAction = adjusted != 0 ? (self->LastUsedActionSequence, button, adjusted) : null;
        try { ActionExecuted?.Invoke(type, button, target); }
        finally { issuedAction = previous; }
    }

    private long nextPracticeNotice;
    private Combat.CombatActorToken? placingFairy;
    private bool? PracticeCommand(ActionType type, uint action, ref ulong targetId, Vector3? point = null)
    {
        if (type is not (ActionType.PetAction or ActionType.Action) || ZoneControl.Current?.IsContained != true ||
            !Plugin.Framework.IsInFrameworkUpdateThread || !Natives.UserActions.Enabled ||
            Plugin.Game is not { ZoneReady: true } game) return null;
        try { return RoutePracticeCommand(game, type, action, ref targetId, point); }
        catch (Exception error)
        {
            Core.DiagnosticLog.Warn($"[PracticeButton] action={action} admission failed. {error.Message}");
            return DeclinePracticeCommand("练习技能暂时无法执行，请稍后再试。");
        }
    }

    private bool? RoutePracticeCommand(AnoMech.Core.Game.Game game, ActionType type, uint action, ref ulong targetId, Vector3? point)
    {
        var runtime = (Natives.UserActions as UserActions.UserActions)?.DirectResponseResolver as AnoMech.Control.ClientCombatRuntime
            ?? Plugin.Multiplayer?.PeerCombatRuntime;
        // UseAction and non-nested UseActionLocation share this decision. Only the
        // initial placement goes to the client. A follow-up retains the placed center.
        if (type == ActionType.Action && action is 7439 or 8324 && game.World.Map.IsInInstance &&
            game.Player is { Proxy.ClassJob: 33 } astrologian && Plugin.ObjectTable.LocalPlayer?.EntityId == astrologian.EntityId &&
            runtime != null && (runtime.CurrentPlayerModel ?? runtime.RoomPlayerModel) is { SharedLocalInput: true } starModel &&
            (action == 8324 || starModel.CanDetonateStar))
        {
            var failure = runtime.PrepareNativeButton(8324) ?? starModel.DetonatePracticeStar(game);
            if (failure == null) return true;
            Core.DiagnosticLog.Info($"[PracticeStar] button={action} declined: {failure}");
            return DeclinePracticeCommand(failure);
        }
        if (type == ActionType.PetAction || Multiplayer.MultiplayerManager.IsJobButton(action))
        {
            if (game.WaitingForPartySelection)
                return DeclinePracticeCommand("请先确认练习队伍。队伍就位后，无需倒计时即可使用技能。");
            if ((game.Opening != null || game.CombatSession == null) && Plugin.Multiplayer?.WaitingForCombatSeat == true)
                return DeclinePracticeCommand("正在同步练习队伍，请稍后再试。");
            if (game.Opening != null && runtime?.WaitingForPreparedPlayer() == true)
                return DeclinePracticeCommand("职业技能正在准备，请稍后再试。");
            if (type == ActionType.Action && runtime?.PrepareNativeButton(action) is { } reason)
                return DeclinePracticeCommand(reason);
            if (type == ActionType.Action && Combat.Player.PlayerTargeting.MissingSelection(targetId) &&
                runtime?.CurrentPlayerModel is { } current)
            {
                // The hotbar may supply a sentinel even when the client has a
                // selection. Freeze it before the native call consumes a soft target.
                if (current.RequiresManualTarget(action))
                {
                    // Preserve the original sentinel for UseAction. The client owns
                    // automatic enemy selection and its camera/nearest preference.
                    targetId = (Plugin.TargetManager.SoftTarget ?? Plugin.TargetManager.Target)?.GameObjectId ?? targetId;
                    if (Combat.Player.PlayerTargeting.MissingSelection(targetId) && !current.AllowsNativeEnemySelection(action))
                        return DeclinePracticeCommand("请先选择技能目标。");
                }
                else if (current.AcceptsSelectedPartyMember(action) &&
                    (Plugin.TargetManager.SoftTarget ?? Plugin.TargetManager.Target) is { } selected &&
                    Combat.Player.PlayerTargeting.FindSelected(game.World.Party.AllMembers(), selected.GameObjectId) != null)
                    targetId = selected.GameObjectId;
            }
            if (type == ActionType.Action && action == 7437 && game.Player is { Proxy.ClassJob: 28 } scholar &&
                runtime?.CurrentPlayerModel?.AcceptsSelectedPartyMember(action) == true &&
                Combat.Player.PlayerTargeting.FindSelected(game.World.Children.OfType<SimObjects.SimEnemy>(), targetId)
                    is SimObjects.SimEnemy { SpawnConfig.IsHostile: true, IsActive: true, Dead: false, Proxy: { Exists: true, Health: > 0 } })
                targetId = scholar.GameObjectId.Id;
            if (type == ActionType.Action && point == null && runtime?.AlreadyQueued(action, targetId) == true)
                return true;
        }
        if (game.Player is not { Proxy: { Exists: true, ClassJob: 28 } } player ||
            runtime?.CurrentPlayerModel is not { } model) return null;
        if (type == ActionType.Action)
        {
            if (!model.MissingFairyFor(action)) return null;
            var pet = model.Summons.FirstOrDefault();
            if (Environment.TickCount64 >= nextPracticeNotice)
                Core.DiagnosticLog.Info($"[ScholarCommand] blocked before recast button={action} state={pet?.State ?? "absent"} reason={pet?.Reason ?? model.SummonReason}");
            return DeclinePracticeCommand(pet?.State switch
            {
                "pending" => "召唤兽正在就位，请稍后再试。",
                "ready" => "当前召唤兽无法执行此指令。",
                "unsupported" => "小仙女未能就位，请重新使用朝日召唤。",
                _ => model.Resource("DISSIPATION") > 0 ? "转化期间无法指挥小仙女。" : "请先使用朝日召唤。"
            });
        }
        if (action is < 1 or > 6) return null;
        if (game.Paused || player.Dead || player.ActionsLocked || model.FairyBar is not { } bar) return false;
        var order = (Combat.FairyOrder)action;
        if (order == Combat.FairyOrder.Place)
        {
            if (point == null)
            {
                // Let UseAction open the native placement cursor. Only its location
                // callback may commit a move, and only to the original practice pet.
                placingFairy = bar.Pet;
                return null;
            }
            var original = placingFairy;
            placingFairy = null;
            if (original != bar.Pet) return false;
        }
        else placingFairy = null;
        return model.OrderFairy(bar.Pet, order, point);
    }

    private bool DeclinePracticeCommand(string reason)
    {
        if (Environment.TickCount64 >= nextPracticeNotice)
        {
            Plugin.ToastGui.ShowError(reason);
            nextPracticeNotice = Environment.TickCount64 + 1200;
        }
        return false;
    }

    // Repair starts a real inventory transaction. Reject it before the client
    // enters item processing, without changing inventory or clearing native flags.
    // The entrance and the gap between pulls can have no live combat session.
    internal static bool IsPracticeRepair(ActionType type, uint action, bool contained, bool running, bool inInstance) =>
        contained && (running || inInstance) && type == ActionType.GeneralAction && action == 6; // CN GeneralAction 6, Repair

    private static bool PracticeRepair(ActionType type, uint action)
    {
        if (type != ActionType.GeneralAction || !IsPracticeRepair(type, action, ZoneControl.Current?.IsContained == true,
            Plugin.Game?.CombatSession is { Ended: false }, Plugin.Game?.World.Map.IsInInstance == true)) return false;
        Plugin.ChatGui.Print("练习期间无法修理装备，请退出练习后回旅馆修理。");
        return true;
    }

    private bool UseActionDetour(ActionManager* self, ActionType actionType, uint actionId, ulong targetId, uint extraParam, ActionManager.UseActionMode mode, uint comboRouteId, bool* outOptAreaTargeted)
    {
        if (ResurrectionInputLocked || PracticeRepair(actionType, actionId))
        {
            if (outOptAreaTargeted != null) *outOptAreaTargeted = false;
            return false;
        }
        if (PracticeActions(actionType) is { } actionsForRun)
        {
            if (outOptAreaTargeted != null) *outOptAreaTargeted = false;
            return Plugin.Framework.IsInFrameworkUpdateThread && actionsForRun.OfferAction(actionId);
        }
        RecordRecentAction(actionId, actionType);
        var before = self->LastUsedActionSequence;
        var adjusted = CaptureAction(self, actionType, actionId);
        var issuedTarget = targetId;
        if (PracticeCommand(actionType, adjusted == 0 ? actionId : adjusted, ref issuedTarget) is { } handled)
        {
            if (outOptAreaTargeted != null) *outOptAreaTargeted = false;
            return handled;
        }
        // UseAction can call UseActionLocation synchronously. Only the outer
        // button checks readiness in that case. A later cursor click checks again.
        var previous = admittedButton;
        admittedButton = actionType == ActionType.Action ? (actionId, adjusted, issuedTarget) : null;
        bool result;
        try { result = useActionHook.Original(self, actionType, actionId, issuedTarget, extraParam, mode, comboRouteId, outOptAreaTargeted); }
        finally { admittedButton = previous; }
        if (result)
        {
            actionUsedSincePoll = true;
            // Queue acceptance can return true before the client issues a new request.
            if (actionType != ActionType.Action || self->LastUsedActionSequence != before)
                PublishAction(self, actionType, actionId, adjusted, issuedTarget);
        }
        if (actionType == ActionType.Action && ZoneControl.Current?.IsContained == true &&
            Plugin.Game?.CombatSession is { Ended: false } && (TrackedButton(actionId) || TrackedButton(adjusted)))
        {
            // Distinguish a client refusal, a queued button and an issued request in playtest logs.
            var state = !result ? "declined" : self->LastUsedActionSequence == before ? "queued" : "issued";
            var gauge = JobGaugeManager.Instance();
            var route = gauge == null ? 0 : gauge->ClassJobId switch
            {
                19 => gauge->Paladin.ConfiteorComboStep,
                32 => gauge->DarkKnight.DeliriumStep,
                _ => 0
            };
            Core.DiagnosticLog.Info($"[PracticeButton] button={actionId} adjusted={adjusted} state={state} sequence={self->LastUsedActionSequence} route={route}");
            if (!result && adjusted == 16502 && Plugin.Framework.IsInFrameworkUpdateThread &&
                Plugin.Game.Player is { } machinist && Natives.BattleCharas is ICombatPetCommandContext queenReader)
            {
                var pet = queenReader.ReadPetCommandContext(machinist.EntityId);
                Core.DiagnosticLog.Info($"[QueenCommand] model={pet.LookupPet?.ModelCharaId} row={pet.BuddyPetRow} " +
                    $"matches={pet.LookupPet != null && pet.BuddyEntityId == pet.LookupPet.EntityId} " +
                    $"mirrored={pet.MirroredArenaBuddy} timer={(gauge == null ? 0 : gauge->Machinist.SummonTimeRemaining)}");
            }
            if ((!result || actionId == 167) && actionId is 167 or 16537 or 16538 or 16543 or 7437 or 7869 or 16545 or 16546 &&
                Plugin.Framework.IsInFrameworkUpdateThread && Plugin.Game.Player is { Proxy.ClassJob: 28 } owner &&
                Natives.BattleCharas is ICombatPetCommandContext reader)
            {
                var pet = reader.ReadPetCommandContext(owner.EntityId);
                var model = ((Natives.UserActions as UserActions.UserActions)?.DirectResponseResolver as AnoMech.Control.ClientCombatRuntime
                    ?? Plugin.Multiplayer?.PeerCombatRuntime)?.CurrentPlayerModel;
                Core.DiagnosticLog.Info($"[ScholarCommand] button={actionId} model={pet.LookupPet?.ModelCharaId} " +
                    $"row={pet.BuddyPetRow} matches={pet.LookupPet != null && pet.BuddyEntityId == pet.LookupPet.EntityId} " +
                    $"order={pet.Order} stance={pet.Stance} gauge={(gauge == null ? 0 : gauge->Scholar.FairyGauge)} " +
                    $"sourceGauge={model?.Resource("FAERIE_GAUGE")} dissipation={model?.Resource("DISSIPATION")}");
            }
        }
        return result;
    }

    private static bool TrackedButton(uint action) => action is 16459 or 25748 or 25749 or 25750 or 36921 or 36922
        or 7390 or 7392 or 36928 or 36929 or 36930 or 3606 or 25871 or 7439 or 8324 or 17215 or 25798 or 16537 or 16538 or 16545 or 16546
        or 167 or 16543 or 7437 or 7869 or 3585 or 3586 or 37037 or 16501 or 16502
        or 7537 or 28 or 48 or 3629 or 16142 or 32065 or 32066 or 32067 or 32068;

    private bool UseActionLocationDetour(ActionManager* self, ActionType actionType, uint actionId, ulong targetId, Vector3* location, uint extraParam, byte a7)
    {
        if (actionType == ActionType.PetAction && actionId == (uint)Combat.FairyOrder.Place &&
            (placingFairy != null || ZoneControl.Current?.IsContained == true && Plugin.Game?.Player?.Proxy?.ClassJob == 28))
        {
            if (location == null || ResurrectionInputLocked) { placingFairy = null; return false; }
            var accepted = PracticeCommand(actionType, actionId, ref targetId, *location);
            placingFairy = null;
            return accepted == true;
        }
        if (ResurrectionInputLocked || PracticeRepair(actionType, actionId) || PracticeActions(actionType) != null) return false;
        var before = self->LastUsedActionSequence;
        var adjusted = CaptureAction(self, actionType, actionId);
        var nested = actionType == ActionType.Action && admittedButton is { } parent &&
            (actionId == parent.Button || actionId == parent.Adjusted);
        var issuedTarget = nested && Combat.Player.PlayerTargeting.MissingSelection(targetId)
            ? admittedButton!.Value.Target : targetId;
        if (!nested && PracticeCommand(actionType, adjusted == 0 ? actionId : adjusted, ref issuedTarget, location == null ? null : *location) is { } handled)
            return handled;
        // The nested callback publishes first. Keep the admitted friendly target
        // when native targeting substitutes the caster for a practice party NPC.
        if (nested && actionId is 189 or 7434 or 7437 && ZoneControl.Current?.IsContained == true &&
            Plugin.Framework.IsInFrameworkUpdateThread && Plugin.Game?.Player is { Proxy.ClassJob: 28 } scholar &&
            targetId == scholar.GameObjectId.Id &&
            Combat.Player.PlayerTargeting.FindSelected(Plugin.Game.World.Party.AllMembers(), admittedButton!.Value.Target)
                is SimObjects.SimPartyNpc)
            issuedTarget = admittedButton.Value.Target;
        var result = useActionLocationHook.Original(self, actionType, actionId, targetId, location, extraParam, a7);
        if (result)
        {
            if (ZoneControl.Current?.IsContained == true && actionType == ActionType.Action && location != null &&
                self->LastUsedActionSequence != before && Natives.Data.Action(actionId) is { TargetArea: true } &&
                float.IsFinite(location->X) && float.IsFinite(location->Y) && float.IsFinite(location->Z) &&
                Plugin.ObjectTable.LocalPlayer is { } player)
                groundAction = (player.EntityId, self->LastUsedActionSequence, actionId, *location);
            actionUsedSincePoll = true;
            // Queue acceptance can return true before the client issues a new request.
            if (actionType != ActionType.Action || self->LastUsedActionSequence != before)
                PublishAction(self, actionType, actionId, adjusted, issuedTarget);
        }
        return result;
    }
}
