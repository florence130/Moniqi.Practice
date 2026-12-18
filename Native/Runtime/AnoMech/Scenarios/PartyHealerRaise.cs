using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios;

// Only the two encounter controllers create these. The job session owns the cast and the offer.
internal sealed record PartyHealerRaise(SimPartyNpc Caster, SimCharacter Target, long Death, CombatActorToken Token,
    OwnedWorldCombatTransport Owner, CombatJobModelBridge Model, double Application)
{
    internal const uint Swiftcast = 7561;
    internal static uint RaiseId(SimPartyNpc caster) => caster.ClassJob == 24 ? 125u : 173u;

    // Swiftcast targets self. Keep the original corpse binding until the job reports an instant raise.
    internal sealed record SwiftWindow(PartyHealerRaise Spell, DamageEventContext Context, float Started, long CasterLife)
    {
        internal bool Current(SimWorld world) => world.DamageContext == Context && Spell.Caster.IsAlive() &&
            Spell.Caster.LifeRevision == CasterLife && Spell.Caster.AiEnabled && !Spell.Caster.ActionsLocked &&
            Spell.Caster.ManualActionUntil <= world.Events.Elapsed && world.Party.Get(Spell.Caster.Role) == Spell.Caster &&
            Spell.Current(world, Spell.Target) && world.Events.Elapsed - Started < 10 &&
            (world.Events.Elapsed - Started < 1.5f || Spell.Model.Resource("SWIFTCAST") > 0);
    }

    internal SwiftWindow Reserve(SimWorld world) => new(this, world.DamageContext, world.Events.Elapsed, Caster.LifeRevision);

    // ReadyForStationaryCast may pause an active route. A long raise must never request that pause.
    internal static bool Stationary(SimPartyNpc caster, float now, float seconds) => !caster.IsForcedMoving &&
        !caster.NeedsCastTravel && caster.ClientPosition is { } displayed && caster.HasStationarySample(displayed) &&
        caster.CastFitsBeforeDeparture(now, seconds);

    internal static CombatJobModelAction? Next(SimPartyNpc caster, SimCharacter target, CombatJobModelBridge model,
        CombatJobModelAction raise, float range, float now, bool reserved, bool allowHardcast)
    {
        if (!raise.Ready || !raise.Resurrection || raise.ActionId != RaiseId(caster) ||
            Vector3.Distance(caster.Position, target.Position) > range + caster.HitboxRadius + target.HitboxRadius) return null;
        if (raise.CastSeconds == 0) return raise;
        if (reserved || model.Resource("SWIFTCAST") > 0) return null;
        if (model.Actions(Swiftcast).FirstOrDefault(a => a.ActionId == Swiftcast && a.Ready && a.CastSeconds == 0) is { } swift)
            return swift;
        return allowHardcast && Stationary(caster, now, raise.CastSeconds) ? raise : null;
    }

    internal static IEnumerable<SimCharacter> Candidates(SimWorld world)
    {
        if (world.Party.Players().Any(member => member.ResurrectionPending)) yield break;
        if (world.Party.Player is { Dead: true, IsActive: true } local && local.DeclinedAutoRaiseLife != local.LifeRevision) yield return local;
        foreach (var member in world.Party.Players())
            if (member is SimNetworkPuppet { BotDriven: false, Dead: true, IsActive: true } && member.DeclinedAutoRaiseLife != member.LifeRevision) yield return member;
    }

    internal static PartyHealerRaise? Prepare(SimWorld world, OwnedWorldCombatTransport owner, SimPartyNpc caster,
        SimCharacter target, CombatJobModelBridge model, CombatJobModelAction action)
    {
        if (!action.Resurrection || !world.Party.IsBotDriven(caster) || !Candidates(world).Contains(target) ||
            !PlayerTargeting.IsResurrectionCandidate(caster, target) || !owner.TryBind(target, out var token) || token == null ||
            owner.ReadResurrectionDeathRevision(token) is not { } death || death != target.LifeRevision) return null;
        // The bar can end before application. Use job time so a delayed model update cannot admit a second healer.
        var application = model.Snapshot.GetProperty("time").GetDouble() +
            Math.Max(action.CastSeconds, action.Availability.GetProperty("timeTillDamageApplication").GetDouble()) +
            CombatAutomaticInput.ModelBatchSeconds;
        return new(caster, target, death, token, owner, model, application);
    }

    internal bool Current(SimWorld world, SimCharacter target) => Target == target && Target.LifeRevision == Death &&
        !Model.Faulted && world.Party.IsBotDriven(Caster) && Candidates(world).Contains(target) &&
        Owner.TryBind(target, out var current) && current == Token && Owner.ReadResurrectionDeathRevision(Token) == Death;

    internal bool AwaitingApplication => Caster.IsAlive() && Target.Dead && Target.LifeRevision == Death &&
        !Model.Faulted && Model.Snapshot.GetProperty("time").GetDouble() < Application;
}
