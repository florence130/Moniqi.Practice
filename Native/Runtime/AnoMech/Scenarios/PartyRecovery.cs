using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios;

internal static class PartyRecovery
{
    internal readonly record struct Risk(SimCharacter Target, float In, float Deficit);

    // Only visible casts with a known party hit or a real, single-target recipient qualify.
    internal static Risk[] Forecast(SimWorld world, OwnedWorldCombatTransport owner, Func<uint, uint> raidwide)
    {
        if (world.Numbers is not { ConfirmsIncomingDamage: true } numbers) return [];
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

    internal static bool Fits(CombatJobModelAction action, SimPartyNpc healer, float now, float deadline) =>
        action.Ready && (action.CastSeconds == 0 || healer.MoveDestination == null &&
            !healer.IsForcedMoving && healer.CastFitsBeforeDeparture(now, action.CastSeconds)) &&
        Math.Max(action.CastSeconds, action.Availability.GetProperty("timeTillDamageApplication").GetDouble()) +
            CombatAutomaticInput.ModelBatchSeconds < deadline;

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
        (target == source ? row.CanTargetSelf : row.CanTargetParty) &&
        Vector3.Distance(source.Position, target.Position) <= row.EffectiveRange + source.HitboxRadius + target.HitboxRadius;
}
