using System.Collections.Generic;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;

namespace AnoMech.Scenarios.Umad;

internal sealed class UmadDefenseAi
{
    private readonly List<TankHitWindow> main = [], off = [];
    private readonly List<float> group = [];
    private float start;

    internal void Reset(float phaseStart)
    {
        start = phaseStart;
        main.Clear();
        off.Clear();
        group.Clear();
    }

    internal void Tank(float at, PartyRole role, TankDefense defense) =>
        (role == PartyRole.MainTank ? main : off).Add(new(start + at, defense));

    internal void Both(float at, TankDefense defense)
    {
        Tank(at, PartyRole.MainTank, defense);
        Tank(at, PartyRole.OffTank, defense);
    }

    internal void Group(float at) => group.Add(start + at);

    internal PartyDefenseWindow Current(float now)
    {
        TankHitWindow Next(List<TankHitWindow> hits)
        {
            TankHitWindow next = default;
            foreach (var hit in hits)
                if (hit.At > now && hit.At <= now + 6 && (next.At == 0 || hit.At < next.At))
                    next = hit;
            return next;
        }
        var first = 0f;
        foreach (var at in group)
            if (at > now && at <= now + 5 && (first == 0 || at < first)) first = at;
        return new(Next(main), Next(off), first);
    }
}
