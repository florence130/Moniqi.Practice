#nullable enable
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Multiplayer;

// A remote cast belongs to the original peer, pull, button and target. Keep
// the wire identity even when the job resolves a replacement or targets self.
internal sealed record PeerCast(ActedMessage Request, DamageEventContext Context, float Expires)
{
    internal static PeerCast Start(SimWorld world, ActedMessage request, double castSeconds) =>
        new(request, world.DamageContext, world.Events.Elapsed + (float)castSeconds + CombatJobModelBridge.RoomCastGraceSeconds);

    internal bool IsCurrent(SimWorld world) => Context == world.DamageContext && world.Events.Elapsed < Expires;
    internal ushort Input => Request.Input;
    internal bool Matches(ActedMessage response) =>
        response.Step is PlayerActionStep.Resolved or PlayerActionStep.Interrupted &&
        response.HasValidGround && Request.PeerId == response.PeerId && Request.Pull == response.Pull &&
        ManualActionSeat.SameRequest(MultiplayerManager.PeerButton(Request), MultiplayerManager.PeerButton(response));
}

internal static class PeerCombatInput
{
    internal static ManualCombatInput? Prepare(SimWorld world, OwnedWorldCombatTransport transport,
        CombatJobModelBridge model, SimCharacter seat, ActedMessage action, SimCharacter? target,
        ICombatEncounter100? arena = null)
    {
        var retry = Plugin.Multiplayer?.PeerRetry(seat, action);
        if (seat.ResurrectionActionLocked || seat.Proxy is not { } caster ||
            action.Step == PlayerActionStep.Interrupted || !action.HasValidGround ||
            model.SelectManualAction(action.ActionId, retry) is not { } skill ||
            model.NativeMetadata(skill.ActionId) is not { } row ||
            !CombatCastMovement.HasRequiredBar(MultiplayerManager.PeerButton(action), skill.CastSeconds)) return null;
        if (action.ActionId is CombatJobModelBridge.EmergencyTactics or CombatJobModelBridge.SeraphismTactics &&
            action.Step != PlayerActionStep.Resolved) return null;
        row = PlayerTargeting.WithWeaponRange(row, caster.ClassJob, transport.JobSync);
        var precast = arena?.CountdownTarget is { } opener && action.Target == opener.EntityId &&
            action.Step == PlayerActionStep.CastStarted && arena.CanPrecast(seat, opener, skill.ActionId, skill.CastSeconds)
                ? opener : null;
        if (ManualCombatInput.ResolveTarget(model, seat, skill, row, target ?? precast, action.Target == PacketActor.None,
                action.Ground, precast, retry) is not { } resolved ||
            !(Plugin.Multiplayer?.PeerButtonReady(seat, resolved.Actor, action, skill) ?? skill.Ready)) return null;
        var enemies = arena?.EligibleTargets(world, seat, skill.ActionId) ?? ClientCombatRuntime.ManualEnemies(world, seat, area: true);
        return ManualCombatInput.Prepare(transport, model, seat, resolved, skill, row, action.ActionId,
            world.Party.AllMembers(), enemies, precast != null, retry);
    }
}
