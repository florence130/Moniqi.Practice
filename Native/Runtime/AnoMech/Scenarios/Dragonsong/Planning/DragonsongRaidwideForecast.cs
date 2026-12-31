#nullable enable
using System.Linq;
using AnoMech.Core.SimObjects;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;
using ActionId = AnoMech.Scenarios.Dragonsong.DragonsongConstants.ActionId;

namespace AnoMech.Scenarios.Dragonsong;

internal static class DragonsongRaidwideForecast
{
    internal static SimCharacter[] Sanctity(SimWorld world) => world.Party.ActiveMembers()
        .Where(m => m.IsAlive() && m.MaxHealth > 0 && m.Health + (long)m.ConfirmedShieldHp < .84m * m.MaxHealth)
        .OrderBy(m => (m.Health + (decimal)m.ConfirmedShieldHp) / m.MaxHealth).ToArray();

    internal static SimCharacter[] EyesOrGigaflares(SimWorld world, Fight fight, out bool observedFlare)
    {
        var rage = ActionId.SteepInRage;
        var eyesCasting = fight is { Phase: "P4", SourceOwnsP1Support: true } && fight.ObservesRaidwide(world, 8f, actionId: rage)
            ? world.Children.OfType<SimEnemy>().Count(eye => eye.IsAlive() && eye.Proxy is { Exists: true, IsCasting: true } proxy &&
                proxy.CastActionId == rage && eye.Casting.ActionId == rage) : 0;
        var flare = fight is { Phase: "P7", HasFinalRaidPlan90: true } &&
            ActionId.GigaflaresEdgeAoe.Any(id => fight.ObservesRaidwide(world, 10f, actionId: id));
        observedFlare = flare;
        if (eyesCasting == 0 && !flare) return [];
        var rageHit = DragonsongNumbers.Unmitigated("P4", rage)!.Value;
        var secondFlare = ActionId.GigaflaresEdgeAoe[1];
        var pendingFlare = flare ? DragonsongNumbers.Unmitigated("P7", secondFlare) : null;
        // After the first meteor several seats can be just over 75%
        // while only one is below. A single-target cast then occupies
        // both healers through the second impact and the next move.
        var twoFlaresLeft = flare && fight.ObservesRaidwide(world, 4f, actionId: secondFlare) &&
            fight.ObservesRaidwide(world, 8.1f, actionId: ActionId.GigaflaresEdgeAoe[2]);
        var thirdHit = twoFlaresLeft ? DragonsongNumbers.Unmitigated("P7",
            ActionId.GigaflaresEdgeAoe[2]) : null;
        decimal Margin(SimCharacter member)
        {
            var hp = member.Health + (decimal)member.ConfirmedShieldHp;
            if (thirdHit is { } last && pendingFlare is { } second)
                return hp - Math.Min(member.MaxHealth, (last.LostFor(member) + second.LostFor(member)) *
                    (decimal)(world.Numbers?.HpScale(member) ?? 1f));
            if (pendingFlare is { } hit && fight.PendingHits(member, world.Events.Elapsed).Any(p => p.Action == secondFlare)) hp -= hit.LostFor(member);
            return hp - (flare ? .75m * member.MaxHealth : eyesCasting * (decimal)rageHit.LostFor(member) * (1m + (decimal)Core.EnemyActions.IncomingDamage.Variance));
        }
        return world.Party.ActiveMembers().Where(m => m.IsAlive() && m.MaxHealth > 0)
            .Select(m => (Member: m, Margin: Margin(m)))
            .Where(p => p.Margin < 0)
            .OrderBy(p => p.Margin / p.Member.MaxHealth)
            .Select(p => p.Member).ToArray();
    }

    internal static (SimCharacter[] Patients, float ImpactIn) LastGigaflare(SimWorld world, SimCharacter[] patients)
    {
        var lastFlare = ActionId.GigaflaresEdgeAoe[2];
        var lastCaster = world.Children.OfType<SimEnemy>().FirstOrDefault(caster => caster.IsAlive() &&
            caster.Casting.ActionId == lastFlare && caster.Proxy is { Exists: true, IsCasting: true } native &&
            native.EntityId == caster.EntityId && native.CastActionId == lastFlare &&
            native.TotalCastTime - native.CurrentCastTime is > 0 and <= 2.5f);
        if (lastCaster?.Proxy is not { } lastFlareCast ||
            DragonsongNumbers.Unmitigated("P7", lastFlare) is not { } finalHit) return ([], 0);
        var impactIn = lastFlareCast.TotalCastTime - lastFlareCast.CurrentCastTime +
            DragonsongActions.GigaflaresEdgeAoe.Timing.DamageDelay;
        var endangered = patients.Where(m => m.Health + (long)m.ConfirmedShieldHp <= finalHit.LostFor(m))
            .OrderBy(m => (m.Health + (decimal)m.ConfirmedShieldHp - finalHit.LostFor(m)) / m.MaxHealth).ToArray();
        return (endangered, impactIn);
    }
}
