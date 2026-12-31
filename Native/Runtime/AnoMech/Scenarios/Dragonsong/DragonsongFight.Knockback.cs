using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong;

public sealed partial class DragonsongFight
{
    private sealed record KnockbackObservation(uint Caster, uint Action, DamageEventContext Context, int Generation,
        Func<PartyRole, bool>? ShouldResist)
    {
        public bool Includes(PartyRole role) => ShouldResist?.Invoke(role) ?? true;
    }
    private KnockbackObservation? knockbackObservation;
    private readonly HashSet<(SimEnemy Caster, long Revision, SimPartyNpc Bot)> resistanceRequests = [];

    // Strategy budgets include native release and the source callback; they are not retail clocks.
    // A meteor runner can still be finishing a heal when the four-second cast starts.
    // Queue the real action for the full bar. Its six-second buff covers the hit.
    private const float MeteorResistanceLead = 4f;
    private static float ResistanceBudget(uint actionId) => actionId == 7548 ? 1.1f : .4f;

    internal static void WatchKnockback(SimWorld world, uint caster, uint action, Func<PartyRole, bool>? shouldResist = null)
    {
        if (Of(world) is not { } fight) return;
        fight.ClearKnockbackObservation();
        fight.knockbackObservation = new(caster, action, world.DamageContext, fight.PhaseGeneration, shouldResist);
    }

    private void ClearKnockbackObservation()
    {
        due.RemoveAll(entry => entry.Move == Move.KnockbackResistance && entry.Valid != null);
        knockbackObservation = null;
        resistanceRequests.Clear();
    }

    // The bots' window, for the local player's seat under player AI (not a SimPartyNpc, so ObserveKnockback
    // skips it): the resistance action the player's job presses now, keyed by the cast so it is pressed once.
    internal uint? PlayerResistanceDue(SimWorld world, uint job, out (SimEnemy Caster, long Revision) key)
    {
        key = default;
        if (!SourceOwnsActions || knockbackObservation is not { } watch || !ReferenceEquals(Of(world), this) ||
            world.DamageContext != watch.Context || PhaseGeneration != watch.Generation ||
            world.Party.Player is not { } player || !watch.Includes(player.Role) ||
            Kit.For(job, Move.KnockbackResistance) is not { } action) return null;
        var budget = ResistanceBudget(action.ActionId);
        foreach (var caster in world.Children.OfType<SimEnemy>().Where(e => e.BNpcBaseId == watch.Caster && e.IsAlive()))
        {
            var proxy = caster.Proxy;
            if (caster.PacketSpawnPending || caster.PacketSpawnFailed || proxy is not { Exists: true, IsCasting: true } ||
                proxy.CastActionId != watch.Action || caster.Casting.ActionId != watch.Action || !(proxy.TotalCastTime > 0)) continue;
            var left = proxy.TotalCastTime - proxy.CurrentCastTime;
            if (!float.IsFinite(left) || left < budget || left > MeteorResistanceLead) continue;
            key = (caster, caster.Casting.Revision);
            return action.ActionId;
        }
        return null;
    }

    private void ObserveKnockback(SimWorld world)
    {
        if (!SourceOwnsActions || knockbackObservation is not { } watch) return;
        if (!ReferenceEquals(Of(world), this) || world.DamageContext != watch.Context || PhaseGeneration != watch.Generation)
        {
            ClearKnockbackObservation();
            return;
        }
        foreach (var caster in world.Children.OfType<SimEnemy>().Where(e => e.BNpcBaseId == watch.Caster && e.IsAlive()))
        {
            var cast = caster.Casting;
            var proxy = caster.Proxy;
            if (caster.PacketSpawnPending || caster.PacketSpawnFailed || proxy is not { Exists: true, IsCasting: true } ||
                proxy.EntityId != caster.ExpectedPacketEntityId || proxy.CastActionId != watch.Action || cast.ActionId != watch.Action) continue;
            var remaining = Remaining();
            if (!float.IsFinite(remaining) || remaining <= 0 || remaining > MeteorResistanceLead) continue;
            var revision = cast.Revision;
            var life = caster.LifeRevision;
            var entity = caster.EntityId;
            var objectId = caster.GameObjectId;
            foreach (var bot in world.Party.AllMembers().OfType<SimPartyNpc>())
            {
                if (!bot.IsAlive() || !watch.Includes(bot.Role) || Kit.For(bot.ClassJob, Move.KnockbackResistance) is not { } action) continue;
                var budget = ResistanceBudget(action.ActionId);
                var key = (caster, revision, bot);
                if (remaining < budget || !resistanceRequests.Add(key)) continue;
                var botLife = bot.LifeRevision;
                due.Add(new(() => [bot], Move.KnockbackResistance, () => caster, () => null, float.PositiveInfinity, Valid));

                bool Valid()
                {
                    var left = Remaining();
                    var valid = SourceOwnsActions && ReferenceEquals(Of(world), this) && ReferenceEquals(knockbackObservation, watch) &&
                        world.DamageContext == watch.Context && PhaseGeneration == watch.Generation &&
                        caster.IsAlive() && caster.LifeRevision == life && ReferenceEquals(caster.Proxy, proxy) && proxy.Exists &&
                        caster.EntityId == entity && caster.GameObjectId == objectId && cast.Revision == revision &&
                        proxy.IsCasting && proxy.CastActionId == watch.Action && cast.ActionId == watch.Action &&
                        float.IsFinite(left) && left >= budget && left <= MeteorResistanceLead &&
                        bot.LifeRevision == botLife && bot.IsAlive() && watch.Includes(bot.Role) && world.Party.AllMembers().Contains(bot);
                    if (!valid) resistanceRequests.Remove(key);
                    return valid;
                }
            }

            float Remaining()
                => proxy is { TotalCastTime: > 0 } && float.IsFinite(proxy.TotalCastTime) &&
                    float.IsFinite(proxy.CurrentCastTime) && proxy.CurrentCastTime >= 0
                    ? proxy.TotalCastTime - proxy.CurrentCastTime : float.NaN;
        }
    }
}
