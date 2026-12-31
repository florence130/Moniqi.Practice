using System;
using System.Linq;
using System.Numerics;

namespace AnoMech.Scenarios.Tea.P4PerfectAlexander;

internal sealed partial class PerfectAlexander
{
    internal void ScheduleJudgment(float at)
    {
        var random = World.Stream("tea.almighty-judgment");
        var waves = random.Shuffle(Enumerable.Range(0, 3)).ToArray();
        var share = random.Next(8);
        At(at - 3, () => boss.Cast((uint)TeaSkill.Almighty));
        for (var n = 0; n < waves.Length; n++)
        {
            var wave = waves[n];
            At(at + 3.2f + 2 * n, () => Trine(wave, true));
            At(at + 11.2f + 2 * n, () => Trine(wave, false));
        }
        var (wait, shareAt) = TrineRoute(waves[0], waves[2]);
        Move(at + 7.4f, _ => wait);
        Move(at + 11.35f, _ => shareAt, sprint: true);
        At(at + 11.3f, () =>
        {
            if ((Seat(share) ?? Alive.FirstOrDefault()) is not { } holder) return;
            holder.AttachLockonVfx(62);
            boss.Cast(TeaHits.Stack(TeaSkill.Grace, 8), holder);
        });
        Move(at + 17, DefaultPosition);
    }

    // Index the three cells by C from left to right. In 123 and 321 the cell north of
    // the right one repeats the left wave, keeping the crossing to a single step.
    internal static (Vector2 Wait, Vector2 Share) TrineRoute(int first, int third)
    {
        var vertical = Math.Abs(first - third) == 2;
        Vector2 Cell(int wave) => vertical && wave == 0 ? new(8, 0) : new((wave - 1) * 8, 8);
        return (Cell(third), Cell(first));
    }

    private void Trine(int wave, bool preview)
    {
        for (var row = -2; row <= 2; row++)
        for (var column = -2; column <= 2; column++)
        {
            if ((column - row + 5) % 3 != wave) continue;
            var point = new Vector2(column * 8, row * 8);
            if (preview) Helper(point, 2.5f)?.Cast((uint)TeaSkill.Reveal);
            else Ground(TeaSkill.AlmightyHit, point);
        }
    }
}
