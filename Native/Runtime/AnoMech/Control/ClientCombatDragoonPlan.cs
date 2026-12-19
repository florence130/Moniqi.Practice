#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dragonsong.P1Knights;
using FFXIVClientStructs.FFXIV.Client.Game;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private sealed class DragoonPlanBinding(CombatJobModelBridge model, SimCharacter actor, float epoch, Func<bool> current)
    {
        public CombatJobModelBridge Model { get; } = model;
        public SimCharacter Actor { get; } = actor;
        public float Epoch { get; } = epoch;
        public CombatDragonsong90DragoonPlan Plan { get; } = new(model, current);
        public CombatDragonsong90DragoonPlan.Entry? Choice;
        public Func<bool>? EligibleChoice;
        public Action<CombatJobConfirmedAction>? ReceiptObserver;
        public void Retire(string reason)
        {
            Choice = null; EligibleChoice = null;
            Plan.Retire(reason);
            if (ReceiptObserver != null) Model.ActionConfirmed -= ReceiptObserver;
            ReceiptObserver = null;
        }
    }
    private readonly Dictionary<CombatJobModelBridge, DragoonPlanBinding> dragoonPlans = [];

    internal static bool FixedDragoonScope(string? phase, bool selectedNumerical, bool sourceOwned,
        bool enabled, int level, uint job, float? startedAt)
        => phase is "P1" or "P1.5" && selectedNumerical && sourceOwned && enabled && level == 90 && job == 22 &&
            startedAt is { } epoch && float.IsFinite(epoch);

    private float? DragoonOpeningEpoch => game.ActiveScenario switch
    {
        Multiplayer.RoomDragonsongCombatRun when RoomCombatPeer => Fight.Of(game.World)?.RoomKnightsStartedAt,
        DragonsongP1KnightsScenario opening => opening.StartedAt,
        DragonsongRun { Opening: DragonsongP1KnightsScenario opening } => opening.StartedAt,
        _ => null,
    };

    private DragoonPlanBinding? FixedDragoonPlan(SimCharacter source, CombatJobModelBridge model)
    {
        var fight = Fight.Of(game.World);
        var epoch = DragoonOpeningEpoch;
        var level = model.Snapshot.GetProperty("level").GetInt32();
        var job = source is SimPartyNpc npc ? npc.ClassJob : playerModelJob;
        bool Enabled() => source is SimPartyNpc bot
            ? bot.AiEnabled && game.World.Party.IsBotDriven(bot) && liveJobModels.TryGetValue(bot, out var live) && ReferenceEquals(live, model)
            : PlayerAiEnabled && DragonsongPlayerReady && ConfirmedPracticeProfile is { Level: 90, JobId: 22 } &&
                playerModelJob == 22 && ReferenceEquals(source, playerModelActor) && ReferenceEquals(model, playerModel);
        if (!FixedDragoonScope(fight?.Phase, fight?.SourceOwnsP1Support == true && directHitsEnabled &&
                ConfirmedPracticeProfile is { Level: 90 }, fight?.SourceOwnsActions == true,
                Enabled(), level, job, epoch) || game.LastRun is not { Ended: false } run ||
            !ReferenceEquals(owner, run) || source is not { Dead: false, ActionsLocked: false } ||
            ActionActorSnapshot.Capture(source) is not { } life || transport == null ||
            !transport.TryBind(source, out var token) || token != model.SourceActor) return null;
        if (dragoonPlans.TryGetValue(model, out var found)) return found.Plan.IsCurrent ? found : null;
        // The actual opening scenario supplies a stable pull epoch through the natural phase change.
        bool Current() => game.LastRun is { Ended: false } && ReferenceEquals(game.LastRun, run) &&
            ReferenceEquals(owner, run) && ReferenceEquals(Fight.Of(game.World), fight) &&
            fight!.Phase is "P1" or "P1.5" && fight.SourceOwnsActions && fight.SourceOwnsP1Support &&
            directHitsEnabled && ConfirmedPracticeProfile is { Level: 90 } && DragoonOpeningEpoch == epoch &&
            life.IsCurrent && Enabled() && transport != null && transport.TryBind(source, out var current) && current == token;
        var binding = new DragoonPlanBinding(model, source, epoch!.Value, Current);
        binding.ReceiptObserver = receipt => binding.Plan.ObserveMeleeReceipt(receipt, game.World.Events.Elapsed - binding.Epoch);
        model.ActionConfirmed += binding.ReceiptObserver;
        dragoonPlans.Add(model, binding);
        return binding;
    }

    private Fight? ContinuousDragoonFight(SimPlayer source, CombatJobModelBridge model)
    {
        if (playerModelJob != 22 || PlayerOwnsP1Support || !PlayerAiEnabled || !DragonsongPlayerReady || !OwnsDsrPlayerModel ||
            !directHitsEnabled || ConfirmedPracticeProfile is not { Level: 90, JobId: 22 } ||
            game.ActiveScenario is not DragonsongRun { Opening: DragonsongP1KnightsScenario } ||
            Fight.Of(game.World) is not { Phase: "P2" or "P3" or "P4" or "P4.5" or "P5" or "P6" or "P7",
                SourceOwnsActions: true, SourceOwnsP1Support: true, P2Preparing: false } fight ||
            !ReferenceEquals(source, playerModelActor) || !ReferenceEquals(model, playerModel) ||
            source.Dead || source.ActionsLocked || model.Snapshot.GetProperty("level").GetInt32() != 90 ||
            model.Snapshot.GetProperty("job").GetString() != "DRG" || transport == null ||
            !transport.TryBind(source, out var token) || token != model.SourceActor) return null;
        return fight;
    }

    private CombatJobModelAction? SelectContinuousDragoonOffense(SimPlayer actor, CombatJobModelBridge model,
        Fight fight, CombatActorToken target, Func<uint, CombatJobActionMetadata?> metadata,
        Func<CombatJobModelAction, bool> admitted, Func<CombatJobModelAction, bool> futureGcdAdmission,
        bool moving, bool movementRequired)
    {
        double? swordIn = null;
        if (fight.Phase == "P7" && game.World.Children.OfType<SimEnemy>().FirstOrDefault(e =>
                e.EntityId == target.EntityId && e.BNpcBaseId == DragonsongConstants.BNpcBaseId.DragonKingThordan &&
                e.Targetable && e.IsAlive() && e.Casting.IsCasting && e.Casting.ActionId == DragonsongConstants.ActionId.MornAfahsEdge)
                is { } king && transport != null && transport.TryBind(king, out var current) && current == target)
            swordIn = king.Casting.Total * (1f - king.Casting.Progress);
        return CombatDragonsong90DragoonRotation.Select(model, target, metadata, admitted, futureGcdAdmission,
            HoldPlayerPlannedResource, moving, movementRequired, fight.Phase, swordIn,
            fight.Phase == "P7" ? fight.FinalMovementIn(actor) : float.MaxValue);
    }

    private static bool DragoonOpeningLitanyActive(SimCharacter source)
        => source.ActiveStatusSnapshot.Any(s => s.StatusId == 786 && s.RemainingTime > 0) ||
            source.Proxy is ICombatStatusReadback read && read.ReadCombatStatuses() is { } statuses &&
            statuses.Any(s => s.StatusId == 786 && s.RemainingTime > 0);

    internal static bool P1DragoonJumpDisplacesRequiredPosition(string key, double pullTime)
        => key is "HIGH_JUMP" or "DRAGONFIRE_DIVE" or "STARDIVER" &&
            (pullTime is >= 52.4 and < 70 || pullTime is >= 81.2 and < 89);

    private CombatJobModelAction? SelectFixedDragoonOffense(DragoonPlanBinding binding, CombatActorToken target,
        Func<uint, CombatJobActionMetadata?> metadata, Func<CombatJobModelAction, bool> admitted,
        Func<CombatJobModelAction, bool> futureGcdAdmission, Func<CombatJobModelAction, bool>? held,
        bool moving, bool movementRequired)
    {
        binding.Choice = null; binding.EligibleChoice = null;
        var hostile = game.World.Children.OfType<SimEnemy>().FirstOrDefault(e => e.EntityId == target.EntityId);
        bool TargetCurrent() => hostile is { Targetable: true } && hostile.IsAlive() &&
            hostile.Health > (game.World.Numbers?.HealthFloor(hostile.BNpcBaseId) ?? 0) &&
            transport != null && transport.TryBind(hostile, out var current) && current == target;
        bool LiveAdmission(CombatJobModelAction action) => TargetCurrent() && admitted(action);
        var now = game.World.Events.Elapsed - binding.Epoch;
        bool Held(CombatJobModelAction candidate) => held?.Invoke(candidate) == true ||
            candidate.Key == "DRAGONFIRE_DIVE" && binding.Actor is SimPlayer &&
            game.ActiveScenario is DragonsongRun { PreparingThordan: true } ||
            P1DragoonJumpDisplacesRequiredPosition(candidate.Key, now) ||
            CombatNavigationActions.DragoonJumpCrossesDeparture(candidate.Key, binding.Actor.PlannedDepartureAt, game.World.Events.Elapsed);
        var action = CombatDragonsongP1Offense.Select(CombatDragonsongP1Offense.Profile90, binding.Model, target,
            metadata, LiveAdmission, Held, moving, movementRequired, futureGcdAdmission,
            binding.Plan, now, DragoonOpeningLitanyActive(binding.Actor), entry => binding.Choice = entry);
        if (binding.Choice is { } choice)
            binding.EligibleChoice = () => binding.Plan.Eligible(choice, game.World.Events.Elapsed - binding.Epoch,
                target, metadata, LiveAdmission, Held, futureGcdAdmission, PlayerMustTravel(binding.Actor),
                DragoonOpeningLitanyActive(binding.Actor)) != null;
        return action;
    }

    private bool TrySelectFixedDragoonNpc(SimPartyNpc source, NpcCombatPreset preset, CombatJobModelBridge model,
        CombatActorToken target, Func<CombatJobModelAction, bool>? held, out CombatJobModelAction? selected)
    {
        selected = null;
        var binding = FixedDragoonPlan(source, model);
        if (binding == null) return false;
        var enemy = game.World.Children.OfType<SimEnemy>().FirstOrDefault(e => e.IsAlive() && e.Targetable &&
            e.EntityId == target.EntityId && transport!.TryBind(e, out var current) && current == target);
        if (enemy == null) return true;
        var p1PositionClock = P1PositionClock(preset.Profile.Level);
        bool Geometry(CombatJobModelAction a) => !HoldsP1Displacement(a.ActionId, p1PositionClock) && CombatDragonsongP1Offense.CanSubmit(a,
            NpcModelActionMetadata(source, a.ActionId), source.Position, source.HitboxRadius, enemy.Position,
            enemy.HitboxRadius, source.MoveDestination is { } to && Vector3.DistanceSquared(source.Position, to) > .01f);
        bool Future(CombatJobModelAction a) => enemy.IsAlive() && enemy.Targetable &&
            enemy.Health > (game.World.Numbers?.HealthFloor(enemy.BNpcBaseId) ?? 0) && Geometry(a);
        // This fixed personal table replaces the older broad burst hold for its owned keys only.
        bool Held(CombatJobModelAction a) => !CombatDragonsong90DragoonPlan.Owns(a.Key) && held?.Invoke(a) == true;
        selected = SelectFixedDragoonOffense(binding, target, id => NpcModelActionMetadata(source, id),
            Geometry, Future, Held, source.MoveDestination is { } to && Vector3.DistanceSquared(source.Position, to) > .01f,
            source.MoveDestination != null);
        return true;
    }

    private bool IsFixedDragoonPlanAction(CombatJobModelBridge model, CombatJobModelAction action)
        => dragoonPlans.TryGetValue(model, out var binding) && binding.Plan.IsCurrent &&
            (binding.Choice is { } entry && entry.Step.Key == action.Key ||
             binding.Plan.ReferenceEnded(game.World.Events.Elapsed - binding.Epoch) &&
             CombatDragonsong90DragoonPlan.Owns(action.Key));

    private bool BindFixedDragoonNpcPlan(SimPartyNpc source, CombatJobModelBridge model, CombatJobModelAction action, DsrNpcCastPlan cast)
    {
        if (!dragoonPlans.TryGetValue(model, out var binding) || binding.Choice is not { } entry || entry.Step.Key != action.Key)
            return true;
        var eligible = binding.EligibleChoice;
        binding.Choice = null; binding.EligibleChoice = null;
        var prepared = modelPlans[cast];
        var targetLife = ActionActorSnapshot.Capture(prepared.Target);
        bool Current() => binding.Plan.IsCurrent && targetLife is { IsCurrent: true } &&
            (prepared.Valid?.Invoke() ?? true);
        if (!Current() || eligible?.Invoke() != true || !binding.Plan.Reserve(entry, game.World.Events.Elapsed - binding.Epoch))
        { modelPlans.Remove(cast); return false; }
        modelPlans[cast] = prepared with
        {
            ConfirmAtRelease = true,
            Valid = () => Current() && eligible!(),
            OnResolved = accepted =>
            {
                prepared.OnResolved?.Invoke(accepted);
                binding.Plan.Submitted(entry, prepared.Sequence, accepted,
                    () => model.HasConfirmedPlannedInput(prepared.Sequence), () => model.Faulted || !Current());
            },
        };
        return true;
    }

    private unsafe bool TrySubmitFixedDragoonInput(CombatJobModelAction action, SimCharacter recipient,
        Func<CombatJobModelAction, bool> nativeReady, out (bool Accepted, ushort Before, ushort After)? result)
    {
        result = null;
        if (playerModel == null || !dragoonPlans.TryGetValue(playerModel, out var binding) ||
            binding.Choice is not { } entry || entry.Step.Key != action.Key) return false;
        var eligible = binding.EligibleChoice;
        binding.Choice = null; binding.EligibleChoice = null;
        var model = playerModel;
        var targetLife = ActionActorSnapshot.Capture(recipient);
        var manager = ActionManager.Instance();
        bool Current() => binding.Plan.IsCurrent && targetLife is { IsCurrent: true } &&
            ReferenceEquals(model, playerModel) && PlayerAiEnabled;
        if (manager == null || !Current() || eligible?.Invoke() != true ||
            !binding.Plan.Reserve(entry, game.World.Events.Elapsed - binding.Epoch)) return true;
        CombatPlannedSourceInput? ReadSource(ushort sequence)
            => playerSourceInputs.TryGetValue(sequence, out var input)
                ? new(input.Action, input.Target, input.Sequence) : null;
        var input = CombatPlannedNativeInput.Submit(action.ActionId, recipient.GameObjectId.Id, null,
            Current, () => Current() && eligible!() && nativeReady(action), () => manager->LastUsedActionSequence,
            () => manager->UseAction(ActionType.Action, action.ActionId, recipient.GameObjectId.Id),
            ReadSource, model.HasConfirmedPlannedInput, () => model.Faulted || playerModelFailure != null);
        binding.Plan.Submitted(entry, input?.SourceSequence, input is { NativeRequestAccepted: true } && !input.Failed,
            () => input?.CommandConfirmed == true, () => !Current() || input?.Failed == true || model.Faulted,
            () => input?.SourceSequence);
        if (input == null) return true;
        if (input.State == CombatPlannedNativeState.Uncertain) playerModelFailure ??= input.Failure;
        if (input.NativeRequestAccepted && input.Sequence != input.Before)
            lastPlayerAiRequest = (action.ActionId, recipient.GameObjectId.Id, input.Sequence);
        result = (input.NativeRequestAccepted, input.Before, input.Sequence);
        return true;
    }

    private void TickFixedDragoonPlans()
    {
        foreach (var binding in dragoonPlans.Values)
        {
            if (!binding.Plan.IsCurrent) binding.Retire("Original run, actor life or selected source ended; fixed slots will not replay");
            else binding.Plan.Refresh(game.World.Events.Elapsed - binding.Epoch);
        }
    }

    private void ClearFixedDragoonPlans()
    {
        foreach (var binding in dragoonPlans.Values) binding.Retire("Original source sessions were cleared");
        dragoonPlans.Clear();
    }

    private object FixedDragoonPlanSnapshot => dragoonPlans.Values.Select(binding =>
    {
        binding.Plan.Refresh(game.World.Events.Elapsed - binding.Epoch);
        return new { Profile = CombatDragonsong90DragoonPlan.Profile, binding.Actor.EntityId, binding.Epoch,
            PullTime = game.World.Events.Elapsed - binding.Epoch, binding.Plan.FirstMeleeInputAt,
            binding.Plan.FirstMeleeSourceSequence, PlanTime = binding.Plan.PlanTime(game.World.Events.Elapsed - binding.Epoch),
            binding.Plan.IsCurrent,
            Mode = !binding.Plan.IsCurrent ? "Fixed plan retired; no slot replay" :
                binding.Plan.ReferenceEnded(game.World.Events.Elapsed - binding.Epoch)
                    ? "Reference plan exhausted; original legal weave fallback" : "Reference timing with bounded missed-slot recovery",
            Entries = binding.Plan.Entries.Select(e => new { e.Step.Id, e.Step.Action, e.Step.ReferenceAt, e.Step.From, e.Step.Until, RecoveryUntil = binding.Plan.OpportunityEnd(e),
                State = e.State.ToString(), e.SourceSequence, e.SubmittedAt, e.ConfirmedAt, e.Reason, e.LastSlot,
                EffectSettlement = "Original delayed source effect receipts; command confirmation is separate" }).ToArray() };
    }).ToArray();
}
