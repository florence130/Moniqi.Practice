using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios;

// Only the two encounter controllers create these. The job session owns the cast and the offer.
internal sealed record PartyHealerRaise(SimPartyNpc Caster, SimCharacter Target, long Death, CombatActorToken Token,
    OwnedWorldCombatTransport Owner, CombatJobModelBridge Model, double Application)
{
    internal const uint Swiftcast = 7561;
    internal const uint Vercure = 7514;
    internal static uint RaiseId(SimPartyNpc caster) => caster.ClassJob switch
    {
        24 => 125, 27 or 28 => 173, 35 => 7523, _ => 0
    };

    // Swiftcast targets self. Keep the original corpse binding until the job reports an instant raise.
    internal sealed record SwiftWindow(PartyHealerRaise Spell, DamageEventContext Context, float Started, long CasterLife,
        uint Primer, float CastSeconds)
    {
        internal bool Current(SimWorld world) => world.DamageContext == Context && Spell.Caster.IsAlive() &&
            Spell.Caster.LifeRevision == CasterLife && Spell.Caster.AiEnabled && !Spell.Caster.ActionsLocked &&
            Spell.Caster.ManualActionUntil <= world.Events.Elapsed && world.Party.Get(Spell.Caster.Role) == Spell.Caster &&
            Spell.Current(world, Spell.Target) && world.Events.Elapsed - Started < 10 &&
            (world.Events.Elapsed - Started < CastSeconds + 1.5f ||
             Spell.Model.Resource(Primer == Vercure ? "DUALCAST" : "SWIFTCAST") > 0);
    }

    internal SwiftWindow Reserve(SimWorld world, uint primer, float castSeconds) =>
        new(this, world.DamageContext, world.Events.Elapsed, Caster.LifeRevision, primer, castSeconds);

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
        // A short self-cast also works while the boss is untargetable. The job engine
        // must actually grant Dualcast before the reserved instant Verraise is legal.
        if (caster.ClassJob == 35 &&
            model.Actions(Vercure).FirstOrDefault(a => a.ActionId == Vercure && a.Ready && a.CastSeconds > 0) is { } cure &&
            model.Resource("MANA") >= raise.ManaCost + cure.ManaCost &&
            Stationary(caster, now, cure.CastSeconds)) return cure;
        if (model.Actions(Swiftcast).FirstOrDefault(a => a.ActionId == Swiftcast && a.Ready && a.CastSeconds == 0) is { } swift)
            return swift;
        return allowHardcast && Stationary(caster, now, raise.CastSeconds) ? raise : null;
    }

    internal static IEnumerable<SimCharacter> Candidates(SimWorld world)
    {
        static bool Eligible(SimCharacter member) => member is { Dead: true, IsActive: true, ResurrectionPending: false } &&
            member.DeclinedAutoRaiseLife != member.LifeRevision;
        if (world.Party.Player is { } local && Eligible(local)) yield return local;
        foreach (var member in world.Party.Players())
            if (member is SimNetworkPuppet { BotDriven: false } && Eligible(member)) yield return member;
        // A player's outstanding choice belongs to that life only. The other healer
        // can still rescue a different party member while the offer is on screen.
        foreach (var role in RescueOrder)
            if (world.Party.Get(role) is SimPartyNpc npc && Eligible(npc) &&
                Plugin.Multiplayer?.IsPlayerRoomSeat(npc) != true) yield return npc;
    }

    private static readonly PartyRole[] RescueOrder = [PartyRole.RegenHealer, PartyRole.ShieldHealer,
        PartyRole.MainTank, PartyRole.OffTank, PartyRole.MeleeDpsA, PartyRole.MeleeDpsB, PartyRole.PhysRangedDps, PartyRole.CasterDps];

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
