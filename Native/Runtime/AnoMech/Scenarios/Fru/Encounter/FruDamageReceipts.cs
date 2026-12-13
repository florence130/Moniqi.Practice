using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru.Encounter;

// DamageApplied is queued after the HP write. Multiple hits, including the lethal one, can be
// waiting for delivery in one frame. Match the recorded chain, never subtract again from the actor.
internal sealed class FruDamageReceipts
{
    private readonly SimWorld world;
    private readonly FruEncounterRules rules;
    private readonly DamageEventContext context;
    private readonly EdenPhase phase;
    private readonly Dictionary<SimEnemy, EdenTarget> targets = [];
    private readonly Dictionary<Guid, (SimEnemy Source, uint Action)> fragmentHits = [];
    private readonly List<SimEnemy> visibleTargets = [];
    private SimEnemy[] lastVisibleTargets = [];
    private SimEnemy? gaia;

    internal FruDamageReceipts(SimWorld world, FruEncounterRules rules)
    {
        this.world = world;
        this.rules = rules;
        phase = rules.Phase;
        context = world.DamageContext;
    }

    internal void Bind(EdenTarget key, SimEnemy actor)
    {
        if (actor.PacketSpawnPending)
        {
            actor.WhenSpawned(() =>
            {
                if (context == world.DamageContext && rules.Phase == phase && Owns(actor)) Bind(key, actor);
            });
            return;
        }
        if (!Owns(actor) || rules.Phase != phase || actor.BNpcBaseId != (uint)key.Actor ||
            rules.Health(key) == 0 || actor.Health != rules.Health(key) || actor.MaxHealth != FruEncounterRules.Maximum(key.Actor) ||
            targets.ContainsValue(key) || !targets.TryAdd(actor, key))
            throw new InvalidOperationException("Invalid or duplicate Eden damage recipient.");
    }

    internal void BindGaia(SimEnemy actor)
    {
        if (phase != EdenPhase.Ice || gaia != null || actor.BNpcBaseId != 17830 || actor.SpawnConfig.IsHostile || !Owns(actor))
            throw new InvalidOperationException("Invalid Eden intermission ally.");
        gaia = actor;
    }

    internal void ExpectFragmentHit(Guid execution, SimEnemy actor, uint action)
    {
        if (phase != EdenPhase.Both || !Owns(actor) || !actor.SpawnConfig.IsHostile ||
            actor.BNpcBaseId is not (17833 or 17835 or 17837 or FruConstants.BNpcBaseId.Helper))
            throw new InvalidOperationException("Invalid fragment attacker.");
        fragmentHits.Add(execution, (actor, action));
    }

    private bool Owns(SimEnemy actor) => world.Children.Contains(actor) && actor.IsActive;

    private static bool HasIdentity(DamageActorIdentity identity) => identity.Actor.Proxy is { Exists: true } proxy &&
        proxy.EntityId == identity.EntityId && proxy.GameObjectId.Id == identity.GameObjectId;

    private bool IsPartyOrigin(SimCharacter actor)
    {
        if (actor is ISimPartyMember) return world.Party.AllMembers().Contains(actor);
        return actor is SimEnemy { SpawnConfig: { IsHostile: false, PetOwnership: { } pet } } companion && Owns(companion) &&
            world.Party.AllMembers().Any(member => member.Proxy is { Exists: true } owner && owner.EntityId == pet.OwnerEntityId);
    }

    // Recheck the live actors even within the same frame, but keep the published snapshot
    // while membership is unchanged. Callers can retain it across a hide or a phase switch.
    internal IReadOnlyList<SimEnemy> DamageTargets
    {
        get
        {
            visibleTargets.Clear();
            if (rules.Phase == phase && context == world.DamageContext)
                foreach (var (actor, key) in targets)
                    if (IsVisibleTarget(actor, key)) visibleTargets.Add(actor);
            if (!System.Runtime.InteropServices.CollectionsMarshal.AsSpan(visibleTargets).SequenceEqual(lastVisibleTargets))
                lastVisibleTargets = visibleTargets.ToArray();
            return lastVisibleTargets;
        }
    }

    private bool IsDamageTarget(SimEnemy actor) => rules.Phase == phase && context == world.DamageContext &&
        targets.TryGetValue(actor, out var key) && IsVisibleTarget(actor, key);

    private bool IsVisibleTarget(SimEnemy actor, EdenTarget key) =>
        key.Actor != EdenActor.Fragment && (key.Actor != EdenActor.Veil || rules.VeilExposed) &&
        Owns(actor) && actor.Targetable && actor.IsAlive();

    internal bool CanApplyPartyDamage(SimWorld currentWorld, SimCharacter source, SimEnemy target, uint actionId, DamageEventContext acceptedContext)
        => ReferenceEquals(world, currentWorld) && acceptedContext == context && actionId != 0 && IsDamageTarget(target) &&
            source.Proxy is { Exists: true } && IsPartyOrigin(source);

    internal bool Accept(DamageApplied hit)
    {
        if (rules.Phase != phase || hit.Context != context || context != world.DamageContext ||
            hit.Target.Actor is not SimEnemy recipient || !targets.TryGetValue(recipient, out var key) ||
            !HasIdentity(hit.Target) || hit.Source is not { } source || !HasIdentity(source) || hit.ActionId == 0 ||
            hit.ActualDelta == 0 || hit.HealthBefore != rules.Health(key) || hit.HealthAfter >= hit.HealthBefore ||
            hit.HealthBefore - hit.HealthAfter != hit.ActualDelta ||
            (key.Actor is EdenActor.Usurper or EdenActor.Oracle && hit.HealthAfter == 0)) return false;

        if (ReferenceEquals(source.Actor, gaia) && hit.ActionId == 40121 && key.Actor == EdenActor.Veil)
            return rules.ConfirmIcecrusher(hit.ActualDelta) == hit.ActualDelta;
        if (key.Actor == EdenActor.Fragment)
        {
            if (hit.ExecutionId is not { } id || !fragmentHits.TryGetValue(id, out var expected) ||
                !ReferenceEquals(source.Actor, expected.Source) || expected.Action != hit.ActionId) return false;
            fragmentHits.Remove(id);
            rules.FragmentHit(hit.ActualDelta);
            Core.DiagnosticLog.Info($"[FruFragment] action={hit.ActionId} hp={hit.HealthBefore}->{hit.HealthAfter}");
            return true;
        }
        return IsPartyOrigin(source.Actor) && rules.PartyHit(key, hit.ActualDelta) == hit.ActualDelta;
    }
}
