using System;
using System.Linq;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Multiplayer;

public sealed partial class MultiplayerManager
{
    private static bool IsRoomVital(uint action) =>
        CombatMaxHealthRules.Embedded.Rules.Any(rule => rule.ActionId == action);
    internal static bool IsVitalStatus(ushort status) =>
        CombatMaxHealthRules.Embedded.Rules.Any(rule => rule.StatusId == status);

    private bool ReportRoomVital(CombatRoomVitalRequest request)
    {
        if (!PeerOwnsLocalCombat || !CanReportSeatChanges || Session.PullId == Guid.Empty || replay == null ||
            Plugin.Game.Player is not { } player || player.EntityId != request.Source.EntityId ||
            player.GameObjectId.Id != request.Source.GameObjectId || player.Role != MyClaimedRole ||
            !PacketActor.IsSeat(replay.HostActorOfObject(request.Target.GameObjectId), out var role) ||
            Plugin.Game.World.Party.Get(role) is not { } member || !member.IsAlive() ||
            member.GameObjectId.Id != request.Target.GameObjectId || member.EntityId != request.Target.EntityId) return false;
        _ = Send(new ActedMessage(MyPeerId, PlayerActionStep.Resolved, ActionType.Action, request.Rule.ActionId,
            PacketActor.Seat(role), 0, Session.PullId)
        {
            OwnerSettled = true,
            Preparation = peerRunStarted ? null : new(++preparationRevision, player.LifeRevision, member.LifeRevision),
            Vital = new(request.Execution, player.LifeRevision, member.LifeRevision, request.Remaining)
        });
        return true;
    }

    private void ApplyRoomVital(ActedMessage message, PartyRole seat, SimCharacter? caster, SimCharacter? target)
    {
        if (message.Vital is not { } cast || message.Resurrection != null || !message.OwnerSettled ||
            message.Step != PlayerActionStep.Resolved || message.Pull != Session.PullId || !OwnerCombat(message.PeerId) ||
            cast.Execution == Guid.Empty || !double.IsFinite(cast.Remaining) || cast.Remaining is <= 0 or > 60 ||
            recorder is not { } recording || Plugin.Game.Paused || caster?.Proxy is not { Exists: true } proxy ||
            !caster.IsAlive() || caster.ResurrectionActionLocked || cast.CasterLife != caster.LifeRevision ||
            target is not ISimPartyMember || !target.IsAlive() || target.LifeRevision != cast.TargetLife ||
            CombatJobCatalog.Find(proxy.ClassJob) is not { } job || ActiveRoomTransport() is not { } transport ||
            !transport.JobSync.IsSynchronized() || proxy.Level != transport.JobSync.SynchronizedLevel() ||
            CombatMaxHealthRules.Embedded.Find(job.Key, message.ActionId, proxy.Level) is not { } rule ||
            rule.SelfOnly && !ReferenceEquals(caster, target) ||
            !transport.TryBind(caster, out var from) || !transport.TryBind(target, out var to)) return;
        // The engine's vitalPlan is pure recipient arithmetic. Never create a source job on the host.
        var calculator = Plugin.Game.PartyCombat?.RoomVitalCalculator ?? PeerCombatRuntime?.RoomVitalCalculator;
        if (calculator == null || !PeerResultApplied(message.Pull, message.PeerId, cast.Execution, message.Target)) return;
        uint sequence = 0;
        recording.ShownBy(seat, () => sequence = caster.Casting.NativeActionEffect(message.ActionId, ActionAnimationLock,
            (ushort)message.ActionId, 0, ActionType.Action, 0, position: target.Position, animationTargetId: target.GameObjectId,
            targets: [new(target.GameObjectId, [ActionEffectEntry.ActionMarker(message.ActionId)])]));
        if (sequence == 0) return;
        try
        {
            var plan = transport.ApplyRoomVital(new(cast.Execution, from!, to!, rule, cast.Remaining), sequence, calculator.CalculateVital);
            transport.Confirm(to!, sequence, 0, plan.Health);
            transport.ConfirmHealing(new(cast.Execution, "applied", "Shared maximum HP and intrinsic recovery",
                plan.NominalRecovery, plan.ActualRecovery, plan.BeforeHealth, plan.Health, sequence, true,
                CombatMaxHealthRules.Profile, "source-maxhp-reference-unvalidated", false, rule.ActionId,
                from!.EntityId, to!.EntityId), from, to);
        }
        catch (CombatVitalPreflightRejected rejection)
        {
            transport.Confirm(to!, sequence, 0, target.Health);
            DiagnosticLog.Warn($"[RoomCombat] Maximum HP action {rule.ActionId} declined before mutation: {rejection.Message}");
        }
    }
}
