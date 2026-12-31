#nullable enable
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.SimObjects;
using Role = AnoMech.Core.Game.Party.PartyRole;
using Boss = AnoMech.Scenarios.Dragonsong.DragonsongConstants.BNpcBaseId;
using ActionId = AnoMech.Scenarios.Dragonsong.DragonsongConstants.ActionId;

namespace AnoMech.Scenarios.Dragonsong;

internal static class MirageForecast
{
    private const float ImmediateHorizon = 7.4f;
    internal readonly record struct Threat(SimCharacter Seat, float Remaining, decimal Margin, bool Covered)
    {
        internal bool Urgent => !Covered && Remaining <= ImmediateHorizon;
    }

    // An enlarged blue orb can leave a red tether holder below the next dive's damage.
    // Count confirmed shields at each impact, never a heal that has only been queued.
    internal static Threat[] Rank(SimWorld world, DragonsongFight fight, SimPartyNpc source, float clock,
        Func<SimCharacter, double, uint> shieldAt, Func<SimCharacter, bool> incomingHeal)
    {
        var dives = P4Eyes.DragonsongP4EyesState.DiveAt;
        var swings = DragonsongAutoAttack.Times.P4Eyes;
        if (clock < P4Eyes.DragonsongP4EyesState.BlueReadyAt || clock >= swings[^1] + 1f) return [];
        const uint eye = DragonsongAutoAttack.Id.Eye;
        const uint mirage = ActionId.MirageDiveAoe;
        var swing = DragonsongNumbers.Unmitigated("P4", eye)!.Value;
        var dive = DragonsongNumbers.Unmitigated("P4", mirage)!.Value;
        var now = world.Events.Elapsed;
        var threats = new List<Threat>();
        var eyes = world.Children.OfType<SimEnemy>().Where(enemy => enemy.BNpcBaseId is
            Boss.LeftEye or Boss.RightEye).ToArray();
        var swingTargets = eyes.Where(enemy => enemy.IsAlive() && enemy.Targetable).Select(enemy => fight.Holder(enemy) ?? world.Party.Get(
            enemy.BNpcBaseId == Boss.LeftEye ? Role.OffTank : Role.MainTank)).ToArray();
        var nextDive = dives.FirstOrDefault(at => at > clock, float.PositiveInfinity);
        var upcomingSwings = swings.Where(at => at > clock && at <= clock + 6.4f).ToArray();
        foreach (var seat in world.Party.ActiveMembers().Where(m => m.IsAlive() && m.Health < m.MaxHealth))
        {
            var hits = fight.PendingHits(seat, now).ToList();
            var isTank = Core.EnemyActions.DamageCheck.IsTank(seat);
            var eyeCount = eyes.Length == 0 ? (isTank ? 1 : 0) : swingTargets.Count(target => target == seat);
            foreach (var at in upcomingSwings)
                for (int i = 0; i < eyeCount; i++) hits.Add((eye, at - clock + 1f));
            if (seat.HasStatus(DragonsongConstants.StatusId.Clawbound) && float.IsFinite(nextDive))
                hits.Add((mirage, nextDive - clock + 1f));
            decimal total = 0;
            foreach (var (action, remaining) in hits.OrderBy(hit => hit.Remaining))
            {
                var hit = action == eye ? swing : dive;
                var raw = hit.TankDirect && isTank ? hit.Tank : hit.LostFor(seat);
                // Keep the long lead for a red seat already below one dive. It has other healing
                // opportunities before a distant dive, so do not carry the whole swing window into it.
                if (remaining > ImmediateHorizon) total = 0;
                total += raw * (1m + (decimal)Core.EnemyActions.IncomingDamage.Variance);
                var shields = shieldAt(seat, now + remaining);
                var margin = seat.Health + (decimal)shields - total;
                if (margin > 0) continue;
                var covered = fight.AnotherEyeHealIncoming(source, seat, now) || incomingHeal(seat);
                threats.Add(new(seat, remaining, margin, covered));
                break;
            }
        }
        return threats.OrderBy(t => t.Covered).ThenBy(t => t.Remaining).ThenBy(t => t.Margin).ToArray();
    }
}
