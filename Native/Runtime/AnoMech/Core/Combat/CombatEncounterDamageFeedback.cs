#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public sealed partial class OwnedWorldCombatTransport
{
    internal const string EncounterHealthDamageBasis = "existing-duty-post-mitigation-health-v1";
    internal const string PeriodicHealthDamageBasis = "confirmed-status-tick-health-v1";
    internal System.Func<ActionActorSnapshot?>? EncounterFriendlyDamageRecipient { get; set; }

    internal void RetireEncounterHealthCaps()
    {
        foreach (var state in vitalTargets.Values.ToArray())
            if (state.Penalty is { } penalty) EndHealthCap(state, penalty, false);
    }

    internal void ApplyEncounterHealthCap(EnemyDamageConfirmation hit, EncounterHealthCap90 rule)
    {
        if (!Ready || hit.Protected || hit.HealthAfter == 0 || hit.GlobalSequence == 0 || !hit.IsCurrent(world) ||
            hit.WorldTime != world.Events.Elapsed || hit.Target.Actor is not ISimPartyMember ||
            hit.Source.Actor is not SimEnemy { SpawnConfig.IsHostile: true } ||
            rule.RetainedPercent is 0 or >= 100 || !TryBind(hit.Target.Actor, out var token) || token == null) return;
        var binding = Get(token);
        var status = binding.Actor.ActiveStatuses.SingleOrDefault(s => s.StatusId == rule.StatusId && s.Slot >= 0 &&
            (s.ShownSource ?? s.SourceObject).Id == hit.Source.GameObjectId && s.RemainingTime > 0);
        if (status == null) return;
        var state = vitalTargets.GetValueOrDefault(token) ?? new VitalTarget(token, hit.MaxHealth);
        if (state.Penalty != null || state.ExpectedMaximum != hit.MaxHealth) return;
        status.Reveal();
        binding.Actor.FlushPendingStatuses();
        var reason = "";
        if (binding.Proxy is not ICombatVitalState || !VitalCensus(binding, out reason) ||
            !Census(token, shieldOwners.GetValueOrDefault(token), out reason))
            throw new InvalidOperationException("Confirmed health cap lost its receiver or exact shield state. " + reason);
        var cap = new CombatVitalCap(rule.StatusId, rule.RetainedPercent, hit.Source.EntityId, hit.Source.GameObjectId, hit.GlobalSequence);
        var penalty = new VitalPenalty(cap, status, hit.SourceProxy.ClassJob, hit.SourceProxy.Level);
        var maximum = cap.Limit(state.UncappedMaximum);
        var health = Math.Min(hit.HealthAfter, maximum);
        CommitVitals(state, binding, new(hit.HealthAfter, hit.MaxHealth, health, maximum, 0, 0, hit.HealthAfter - health),
            state.UncappedMaximum, cap.SourceEntityId, cap.SourceGameObjectId, penalty.Job, penalty.Level,
            cap.Sequence, cap.StatusId, false, false, cap);
        state.Penalty = penalty;
        vitalTargets[token] = state;
        binding.Actor.SetVitalOwner(this, () => RetireVitalTarget(token));
        status.Ended += _ => EndHealthCap(state, penalty, false);
    }

    private void EndHealthCap(VitalTarget state, VitalPenalty penalty, bool teardown)
    {
        if (!ReferenceEquals(state.Penalty, penalty)) return;
        var binding = VitalBinding(state.Token, true);
        if (binding.Proxy.MaxHealth != state.ExpectedMaximum)
            throw new InvalidOperationException("Health cap retirement found a different maximum.");
        var release = teardown || state.Effects.Count == 0;
        var maximum = release ? state.Baseline : state.UncappedMaximum;
        var before = binding.Proxy.Health;
        var health = Math.Min(before, maximum);
        var cap = penalty.Cap;
        state.Penalty = null;
        if (penalty.Status.IsActive) penalty.Status.Despawn();
        CommitVitals(state, binding, new(before, state.ExpectedMaximum, health, maximum, 0, 0, before - health),
            maximum, cap.SourceEntityId, cap.SourceGameObjectId, penalty.Job, penalty.Level,
            cap.Sequence, cap.StatusId, release, true, null);
        if (!release) return;
        vitalTargets.Remove(state.Token);
        binding.Actor.ClearVitalOwner(this);
    }

    internal bool ConfirmEncounterDamage(EnemyDamageConfirmation confirmation)
    {
        var permittedAlly = confirmation.SourcePermit?.Permits(world, confirmation) == true;
        var permittedRecipient = confirmation.Target.Actor is ISimPartyMember ||
            EncounterFriendlyDamageRecipient?.Invoke() is { IsCurrent: true } ally &&
            ReferenceEquals(ally.Actor, confirmation.Target.Actor) && ReferenceEquals(ally.Proxy, confirmation.TargetProxy);
        if (!Ready || !confirmation.IsCurrent(world) || confirmation.WorldTime != world.Events.Elapsed ||
            confirmation.Source.Actor is not SimEnemy caster || !caster.SpawnConfig.IsHostile && !permittedAlly ||
            !permittedRecipient || confirmation.GlobalSequence == 0 ||
            confirmation.HealthAfter > confirmation.HealthBefore ||
            confirmation.HealthBefore - confirmation.HealthAfter > confirmation.NominalHealthDamage ||
            !TryBind(confirmation.Source.Actor, out var source) || !TryBind(confirmation.Target.Actor, out var target)) return false;
        var kind = confirmation.Kind switch
        {
            DamageKind.Physical => IncomingDamageType.Physical,
            DamageKind.Magic => (IncomingDamageType?)IncomingDamageType.Magical,
            _ => null
        };
        ConfirmIncomingDamageCore(confirmation.ExecutionId, source!, target!, confirmation.ActionId,
            confirmation.GlobalSequence, confirmation.TargetIndex, confirmation.HealthBefore, confirmation.HealthAfter,
            confirmation.NominalHealthDamage, confirmation.ShieldAbsorbed ?? 0, confirmation.Protected, kind,
            confirmation.ShieldAbsorbed.HasValue,
            confirmation.PeriodicApplication.HasValue ? PeriodicHealthDamageBasis : EncounterHealthDamageBasis, permittedAlly,
            confirmation.PeriodicApplication.HasValue ? null : confirmation.ResolvedAt);
        return true;
    }
}
