using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios;

internal static class PartyRecovery
{
    internal readonly record struct Risk(SimCharacter Target, float In, float Deficit);

    internal static int Priority => Plugin.Game?.Mode is SessionMode.Host or SessionMode.Peer &&
        Plugin.Multiplayer is { InSession: true } room
        ? room.Session.AiBonuses?.healingPriority ?? 0 : Plugin.Config?.AiHealingPriority ?? 0;

    internal static decimal Threshold(int priority, decimal baseline) => Math.Max(baseline, priority switch
    {
        1 => .75m, 2 => .82m, 3 => .89m, 4 => .95m, _ => 0m
    });

    // A forecast with a deadline always wins. A higher tier adds an earlier check
    // of actual injuries, without predicting future healing or increasing potency.
    internal static Risk[] Injuries(SimWorld world, int priority, Func<SimCharacter, bool>? covered = null)
    {
        var threshold = Threshold(priority, .30m);
        return world.Party.ActiveMembers().Where(m => m.MaxHealth > 0 && m.Health > 0 &&
                m.Health + (long)m.ConfirmedShieldHp <= threshold * m.MaxHealth && covered?.Invoke(m) != true)
            .OrderBy(m => (m.Health + (decimal)m.ConfirmedShieldHp) / m.MaxHealth)
            .Select(m => new Risk(m, float.PositiveInfinity, 0)).ToArray();
    }

    internal static bool Critical(SimCharacter member) => member.Health > 0 &&
        member.Health + (long)member.ConfirmedShieldHp <= .30m * member.MaxHealth;

    // Only the encounter can identify an isolated party hit with no intervening damage.
    // Include the room's standing reduction, never casts in progress or future job mitigation.
    internal static bool CoveredWithoutMitigation(SimWorld world, OwnedWorldCombatTransport owner,
        IncomingHit hit, float impactIn)
    {
        if (!float.IsFinite(impactIn) || impactIn <= 0 || hit.ReferenceRecipients != 0 ||
            hit.AmplifiedBy != null || world.Numbers?.ConfirmsIncomingDamage != true) return false;
        var impact = world.Events.Elapsed + impactIn;
        foreach (var member in world.Party.AllMembers())
        {
            if (!member.IsAlive() || !owner.TryBind(member, out var token)) return false;
            var maximum = GlobalDamageReduction.Adjust(member, hit, hit.BeforeMitigation(member, 1, impactIn)) *
                (1 + IncomingDamage.Variance);
            if (member.Health + (long)owner.ExactShieldHp(token!, impact) <= Math.Ceiling(maximum)) return false;
        }
        return true;
    }

    // Only visible casts with a known party hit or a real, single-target recipient qualify.
    internal static Risk[] Forecast(SimWorld world, OwnedWorldCombatTransport owner, Func<uint, uint> raidwide,
        ICombatEncounter90? encounter = null, IDutyNumbers? observed = null)
    {
        if ((observed ?? world.Numbers) is not { ConfirmsIncomingDamage: true } numbers) return [];
        List<(SimEnemy Boss, SimCharacter? Target, float In, IncomingHit Hit, DamageKind Kind)>? hits = null;
        foreach (var boss in world.Children.OfType<SimEnemy>())
        {
            var cast = boss.Casting;
            if (!boss.IsAlive() || boss.Proxy is not { Exists: true, IsCasting: true } proxy ||
                proxy.CastActionId != cast.ActionId || proxy.EntityId != boss.EntityId) continue;
            var remaining = proxy.TotalCastTime - proxy.CurrentCastTime;
            if (!(remaining > 0 && remaining <= 5)) continue;
            var id = raidwide(cast.ActionId);
            SimCharacter? target = null;
            if (id == 0)
            {
                if (cast.TargetId == null || Natives.Data.Action(cast.ActionId)?.CastType != CastType.SingleTarget) continue;
                target = world.Party.ActiveMembers().FirstOrDefault(m => m.GameObjectId == cast.TargetId);
                if (target == null) continue;
                id = cast.ActionId;
            }
            if (numbers.Hit(new(id), boss) is not { ReferenceRecipients: 0 } hit) continue;
            (hits ??= []).Add((boss, target, remaining, hit, DamageKinds.FromAttackType(Natives.Data.Action(id)?.AttackType ?? 0)));
        }
        if (encounter != null)
        {
            foreach (var member in world.Party.ActiveMembers())
            {
                if (encounter.AssignedHit(member) is not { } next || next.In is <= 0 or > 9 ||
                    !next.Owner.IsAlive() || numbers.AssignedDamage(new(next.Action), next.Owner) is not { } hit) continue;
                (hits ??= []).Add((next.Owner, member, next.In, hit,
                    DamageKinds.FromAttackType(Natives.Data.Action(next.Action)?.AttackType ?? 0)));
            }
        }
        if (hits == null) return [];
        hits.Sort((a, b) => a.In.CompareTo(b.In));
        var patients = new List<Risk>();
        foreach (var member in world.Party.ActiveMembers())
        {
            if (member.Health == 0 || member.Health >= member.MaxHealth || !owner.TryBind(member, out var token)) continue;
            float damage = 0;
            foreach (var hit in hits)
            {
                if (hit.Target != null && hit.Target != member) continue;
                damage += IncomingDamage.UpperEstimate(member, hit.Boss, hit.Hit, hit.Kind, hit.In, numbers);
                var deficit = damage - member.Health - owner.ExactShieldHp(token!, world.Events.Elapsed + hit.In);
                if (deficit < 0) continue;
                patients.Add(new(member, hit.In, deficit));
                break;
            }
        }
        return patients.OrderBy(p => p.In).ThenByDescending(p => p.Deficit).ToArray();
    }

    internal static bool Fits(CombatJobModelAction action, SimCharacter healer, float now, float deadline) =>
        action.Ready && (action.CastSeconds == 0 || CombatCastMovement.CanWalkDuringCast(healer) ||
            !healer.NeedsCastTravel && healer is not SimPlayer { IsMoving: true } &&
            !healer.IsForcedMoving && healer.CastFitsBeforeDeparture(now, action.CastSeconds)) &&
        Math.Max(action.CastSeconds, action.Availability.GetProperty("timeTillDamageApplication").GetDouble()) +
            CombatAutomaticInput.ModelBatchSeconds < deadline;

    // A reference time opens a choice. Check the members the spell can actually reach.
    // A scheduled barrier can still prevent damage at full HP. A heal already in flight
    // only suppresses routine topping off, never the lethal forecast above.
    internal static bool GroupSpellUseful(SimWorld world, SimCharacter source, uint id, float radius,
        float castSeconds, bool prepareBarrier, bool prepareRegen, Func<SimCharacter, bool> pending)
    {
        if (id is not (124 or 133 or 186)) return true;
        var wounded = 0;
        var unprotected = 0;
        var missingRegen = 0;
        foreach (var member in world.Party.ActiveMembers())
        {
            if (member.Health == 0 || member.MaxHealth == 0 || Vector3.Distance(source.Position, member.Position) > radius) continue;
            if (id == 186 && prepareBarrier &&
                (member.ConfirmedShieldHp == 0 || !member.ActiveStatuses.Any(s =>
                    s.StatusId == 297 && s.RemainingTime > castSeconds + 3))) ++unprotected;
            if (id == 133 && (member.FindStatus(150, source.GameObjectId) is not { } hot ||
                hot.RemainingTime <= castSeconds + 3)) ++missingRegen;
            if (member.Health < member.MaxHealth && member.Health <= .90m * member.MaxHealth &&
                (member.Health <= .45m * member.MaxHealth || !pending(member))) ++wounded;
        }
        return id switch
        {
            133 => missingRegen >= 2 && (wounded >= 2 || prepareRegen),
            186 => unprotected >= 2 || wounded >= 2,
            _ => wounded >= 2,
        };
    }

    internal static uint[] Direct(uint job) => job switch
    {
        24 => [3570, 16531, 135, 120], 28 => [189, 185, 190],
        33 => [3614, 3610], 40 => [24296, 24284], _ => []
    };

    internal static uint[] Area(uint job, int level) => job switch
    {
        24 => [16534, 124], 28 => [3583, level == 100 ? 37013u : 186u],
        33 => [3600], 40 => [24299, 24286], _ => []
    };

    internal static bool Reaches(SimCharacter source, SimCharacter target, CombatJobActionMetadata row) =>
        (target == source ? row.CanTargetSelf : target is SimEnemy enemy
            ? !enemy.SpawnConfig.IsHostile && enemy.Targetable && row.CanTargetAlly : row.CanTargetParty) &&
        Vector3.Distance(source.Position, target.Position) <= row.EffectiveRange + source.HitboxRadius + target.HitboxRadius;
}
