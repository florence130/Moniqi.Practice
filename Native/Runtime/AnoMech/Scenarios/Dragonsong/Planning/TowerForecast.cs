#nullable enable
using System.Linq;
using System.Numerics;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong;

internal static class TowerForecast
{
    internal readonly record struct Patient(SimCharacter Member, double Ratio)
    {
        internal bool NeedsTankHeal(uint healer, float remaining)
        {
            if (!Core.EnemyActions.DamageCheck.IsTank(Member)) return false;
            // Barrier healers may prepare the first hit at full HP. Pure healing waits for damage.
            if (healer is 28 or 40 && remaining > 2.8f && !Member.HasStatus(297)) return Ratio < 1.08;
            return Member.Health < Member.MaxHealth * .90m || Ratio < .88;
        }

        internal bool NeedsBenediction(float remaining) =>
            remaining > 1.45f && (Ratio < .46 || Member.Health < Member.MaxHealth * .46m);

        internal bool NeedsLocalHeal(SimCharacter healer) => Vector3.Distance(healer.Position, Member.Position) <= 15f &&
            (Ratio < .65 || Member.Health < Member.MaxHealth * .63m);

        internal bool NeedsPartyHeal => Ratio < .58 || Member.Health < Member.MaxHealth * .56m;
    }

    internal static Patient[] Observe(SimWorld world, float remaining, Func<SimCharacter, double, uint> shieldAt)
    {
        var at = world.Events.Elapsed + .5f;
        return world.Party.ActiveMembers()
            .Where(m => m.IsAlive() && m.MaxHealth > 0 && !DragonsongRecovery.TowerRecoveryCanWait(m, remaining))
            .Select(m => new Patient(m, (m.Health + (double)shieldAt(m, at)) / m.MaxHealth))
            .OrderBy(p => p.Ratio).ToArray();
    }
}
