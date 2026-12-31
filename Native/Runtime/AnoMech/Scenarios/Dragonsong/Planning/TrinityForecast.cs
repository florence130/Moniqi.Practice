#nullable enable
using System.Linq;
using AnoMech.Core.SimObjects;
using Boss = AnoMech.Scenarios.Dragonsong.DragonsongConstants.BNpcBaseId;
using ActionId = AnoMech.Scenarios.Dragonsong.DragonsongConstants.ActionId;

namespace AnoMech.Scenarios.Dragonsong;

internal static class TrinityForecast
{
    internal readonly record struct Risk(SimCharacter Tank, double Margin)
    {
        internal bool NeedsBenediction(float timeToImpact) => Margin <= .04 * Tank.MaxHealth &&
            (timeToImpact <= 2.2f || Tank.Health <= .38m * Tank.MaxHealth);
    }

    internal static Risk[] AtImpact(SimWorld world, float timeToImpact, Func<SimCharacter, double, uint> shieldAt)
    {
        if (timeToImpact <= 0 || world.Numbers is not { } numbers) return [];
        var boss = world.Children.OfType<SimEnemy>().FirstOrDefault(e => e.IsAlive() &&
            e.BNpcBaseId == Boss.DragonKingThordan);
        if (boss == null) return [];
        var holder = DragonsongFight.Of(world)?.Holder(boss);
        var (ranks, catcher) = P7DragonKing.DragonsongP7Scenario.TrinityTargets(world, boss, holder);
        double Margin(SimCharacter target)
        {
            var isTank = Core.EnemyActions.DamageCheck.IsTank(target);
            var raw = ReferenceEquals(target, catcher) ? DragonsongNumbers.Unmitigated("P7",
                ActionId.TrinityBoth)!.Value.LostFor(target) : 0u;
            if (ranks.Contains(target))
            {
                var resistance = ReferenceEquals(target, ranks[0])
                    ? DragonsongConstants.StatusId.DarkResistanceDown
                    : DragonsongConstants.StatusId.LightResistanceDown;
                var status = target.FindStatus(resistance);
                raw += DragonsongActions.TrinityTankHit(resistance,
                    status != null && status.RemainingTime > timeToImpact ? status.Stacks : 0);
            }
            var damage = raw * numbers.HpScale(target) * (1f + Core.EnemyActions.IncomingDamage.Variance);
            foreach (var id in target.ActiveStatusSnapshot.Where(s => s.RemainingTime > timeToImpact).Select(s => s.StatusId).Distinct())
            {
                if (id is 82 or 1836 || Core.EnemyActions.IncomingDamage.GivesHpFloor(id)) return double.PositiveInfinity;
                if (isTank && Core.UserActions.Mitigation.ByStatusId.TryGetValue(id, out var mitigation)) damage *= 1f - mitigation.Damage;
            }
            var shield = shieldAt(target, world.Events.Elapsed + timeToImpact);
            return target.Health + (long)shield - Math.Ceiling(damage);
        }
        var candidates = world.Party.ActiveMembers().Where(t => t.IsAlive() && t.MaxHealth > 0 &&
            (ranks.Contains(t) || ReferenceEquals(t, catcher)));
        return candidates
            .Select(t => new Risk(t, Margin(t))).Where(t => t.Margin <= .22 * t.Tank.MaxHealth)
            .OrderBy(t => t.Margin / t.Tank.MaxHealth).ToArray();
    }
}
