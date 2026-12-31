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

// The encounter coordinates a single claimant. The job session owns the cast and the offer.
internal sealed record PartyHealerRaise(SimPartyNpc Caster, SimCharacter Target, long Death, CombatActorToken Token,
    OwnedWorldCombatTransport Owner, CombatJobModelBridge Model, double Application)
{
    internal const uint Swiftcast = 7561;
    internal const uint Vercure = 7514;
    internal static uint RaiseId(SimPartyNpc caster) => RaiseId(caster.ClassJob);
    internal static uint RaiseId(uint job) => job switch
    {
        24 => 125, 27 or 28 => 173, 33 => 3603, 40 => 24287, 35 => 7523, _ => 0
    };

    private static readonly Lazy<CombatJobNativeData> native = new(CombatJobNativeData.LoadEmbedded);

    // The five installed CN raise actions use cost type 3, value 24
    // (cn-resurrection-full-fields.json). The job owner still admits the actual spell.
    internal static bool CanReachRaise(SimWorld world, SimCharacter caster, SimCharacter target)
    {
        if (!caster.IsAlive() || caster.ResurrectionActionLocked || caster.ActionsLocked ||
            world.Party.IsUsingLimitBreak(caster) ||
            caster.Proxy is not { Exists: true, ClassJob: var job, MaxMana: > 0 } proxy ||
            proxy.Mana * 100UL < proxy.MaxMana * 24UL || RaiseId(job) is not (> 0 and var id) ||
            CombatJobCatalog.Jobs.FirstOrDefault(row => row.JobId == job) is not { } identity ||
            CombatResurrectionRules.Embedded.Find(identity.Key, id, proxy.Level) == null ||
            native.Value.Action(id) is not { DeadTargetBehaviour: 1 } row) return false;
        return PartyRecovery.Reaches(caster, target, row);
    }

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
        foreach (var member in world.Party.AllMembers())
            if (Eligible(member) && (member is SimNetworkPuppet { BotDriven: false } ||
                member is SimPartyNpc npc && Plugin.Multiplayer?.IsRemoteRecipient(npc) == true)) yield return member;
        // A player's outstanding choice belongs to that life only. The other healer
        // can still rescue a different party member while the offer is on screen.
        foreach (var role in RescueOrder)
            if (world.Party.Get(role) is { } member && Eligible(member) &&
                (member is SimNetworkPuppet { BotDriven: true } ||
                 member is SimPartyNpc npc && Plugin.Multiplayer?.IsRemoteRecipient(npc) != true)) yield return member;
    }

    // Preserve rescue order among valid targets. A distant death must not starve nearby ones.
    internal static SimCharacter? FirstReachable(SimWorld world, SimCharacter caster, CombatJobActionMetadata? delegatedSpell = null)
    {
        foreach (var target in Candidates(world))
            if (PlayerTargeting.IsResurrectionCandidate(caster, target) &&
                (delegatedSpell != null
                    ? PartyRecovery.Reaches(caster, target, delegatedSpell) && !HasHealer(world, target)
                    : CanReachRaise(world, caster, target) && Plugin.Multiplayer?.ReservedForDelegatedRaise(target) != true))
                return target;
        return null;
    }

    internal static bool HasHealer(SimWorld world, SimCharacter target) =>
        world.Party.ActiveMembers().OfType<SimPartyNpc>().Any(b => b.AiEnabled && world.Party.IsBotDriven(b) &&
            b.ManualActionUntil <= world.Events.Elapsed && CombatHealerJobs.Find(b.ClassJob) != null &&
            Plugin.Multiplayer?.RemoteCombatSeat(b) != true && CanReachRaise(world, b, target));

    // A delegated player still spends the same local input, recast and resources as a manual raise.
    // Only the host can see a pending/declined prompt, so guests wait for a life-bound assignment.
    internal sealed class PlayerRescue
    {
        private static Multiplayer.MultiplayerManager? ActiveRoom => Plugin.Game?.Mode is SessionMode.Host or SessionMode.Peer &&
            Plugin.Multiplayer is { IsRunning: true } active ? active : null;
        private (SimPlayer Player, long Life, SimCharacter Target, long Death, DamageEventContext Context,
            float Until, bool Primer)? pending;

        private SimCharacter? selectedDeath;
        internal void Clear() { pending = null; selectedDeath = null; }
        internal bool Reserved(SimWorld world, SimPlayer player)
        {
            if (pending is not { } p) return false;
            if (p.Player == player && p.Life == player.LifeRevision && p.Target.LifeRevision == p.Death &&
                p.Context == world.DamageContext && world.Events.Elapsed < p.Until && player.IsAlive() &&
                world.Party.IsBotDriven(player) && PlayerTargeting.IsResurrectionCandidate(player, p.Target) &&
                (ActiveRoom is not { } room || room.DelegatedRaiseTarget(world, player) == p.Target))
                return p.Primer;
            pending = null;
            return false;
        }

        internal (CombatJobModelAction Action, SimCharacter Target)? Select(SimWorld world, SimPlayer player,
            CombatJobModelBridge model, Func<uint, CombatJobActionMetadata?> metadata)
        {
            selectedDeath = null;
            if (player.Proxy is not { ClassJob: var job } || RaiseId(job) is not (> 0 and var id) ||
                !player.IsAlive() || player.ActionsLocked || player.ResurrectionActionLocked || player.Casting.IsBusy ||
                !world.Party.IsBotDriven(player) || world.Party.IsUsingLimitBreak(player) || !model.SourceCanAct ||
                model.Faulted || model.AwaitingInputResponse) return null;
            var now = world.Events.Elapsed;
            if (metadata(id) is not { } row) return null;
            var reserved = Reserved(world, player);
            var target = reserved ? pending!.Value.Target : ActiveRoom is { } room
                ? room.DelegatedRaiseTarget(world, player)
                : FirstReachable(world, player, row);
            if (target == null || !PlayerTargeting.IsResurrectionCandidate(player, target) ||
                !PartyRecovery.Reaches(player, target, row) ||
                world.Party.ActiveMembers().Any(a => a != player && a.Casting.IsCasting && a.Casting.TargetId == target.GameObjectId &&
                    a.Casting.ActionId == RaiseId(a.Proxy?.ClassJob ?? 0))) return null;
            if (pending is { Primer: false } p && p.Target == target) return null;
            if (model.Actions(id).FirstOrDefault(a => a.Ready && a.ActionId == id && a.Resurrection) is not { } raise)
                return null;
            selectedDeath = target;
            if (raise.CastSeconds == 0) return (raise, target);
            if (reserved) return null;
            if (model.Actions(Swiftcast).FirstOrDefault(a => a.ActionId == Swiftcast && a.Ready && a.CastSeconds == 0) is { } swift)
                return (swift, player);
            bool Fits(float cast) => !player.IsMoving && !player.NeedsCastTravel && !player.IsForcedMoving &&
                player.CastFitsBeforeDeparture(now, cast);
            if (job == 35 && model.Actions(Vercure).FirstOrDefault(a => a.ActionId == Vercure && a.Ready) is { } cure &&
                model.Resource("MANA") >= raise.ManaCost + cure.ManaCost && Fits(cure.CastSeconds)) return (cure, player);
            return Fits(raise.CastSeconds) ? (raise, target) : null;
        }

        internal void Submitted(SimWorld world, SimPlayer player, CombatJobModelAction action, SimCharacter recipient)
        {
            // A self-targeted primer belongs to the death selected before the input was sent.
            var target = action.Resurrection ? recipient : selectedDeath;
            selectedDeath = null;
            if (target != null)
                pending = (player, player.LifeRevision, target, target.LifeRevision, world.DamageContext,
                    world.Events.Elapsed + (action.Resurrection ? action.CastSeconds + 1.5f : 10f), !action.Resurrection);
        }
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
