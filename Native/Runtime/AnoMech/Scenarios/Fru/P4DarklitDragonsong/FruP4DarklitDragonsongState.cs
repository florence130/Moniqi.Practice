using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using Moniqi.Control.Protocol;

namespace AnoMech.Scenarios.Fru.P4DarklitDragonsong;

// Four players chained in a loop (a tank, a healer and two DPS, linked as a bowtie, box or
// hourglass), Dark Water on one chained and one free player, Spirit Taker on a random player and
// the Usurper's wing on a random side.
public sealed class FruP4DarklitDragonsongState
{
    public const float ChainsAt = 21.9f;
    public const float CursesAt = 28.9f;
    public const float CursesEndAt = 42.9f;
    public const float TowersAt = 32.2f;
    public const float DarkWaterAt = 40.15f;
    public const float TowerRadius = 4f;

    private static readonly PartyRole[] LineupDps = [PartyRole.PhysRangedDps, PartyRole.CasterDps, PartyRole.MeleeDpsA, PartyRole.MeleeDpsB];
    private static readonly PartyRole[] BaitDps = [PartyRole.CasterDps, PartyRole.PhysRangedDps, PartyRole.MeleeDpsA, PartyRole.MeleeDpsB];

    private readonly PartyRole[] links;

    public PartyRole TetherWater { get; }
    public PartyRole FreeWater { get; }
    public PartyRole SpiritTakerTarget { get; }
    public bool EastWing { get; }

    public FruP4DarklitDragonsongState(Rng rng, FruP4DarklitDragonsongStateOverrides overrides,
        DragonsongTargetPlan? targets = null)
    {
        var tank = rng.NextTankRole();
        var healer = rng.NextHealerRole();
        var dps = rng.Shuffle(LineupDps);
        var shape = rng.Next(3);
        var tetherWaterIndex = rng.Next(4);
        var freeWaterIndex = rng.Next(4);
        SpiritTakerTarget = targets.One("fru.spirit4", rng.NextRole());
        EastWing = overrides.EastWing ?? rng.NextBool();

        var tied = targets?.Has("fru.links") == true ? targets.Roles("fru.links") : null;
        if (tied != null)
        {
            tank = tied.Single(r => r.IsTank());
            healer = tied.Single(r => !r.IsTank() && !r.IsDps());
        }
        bool Linked(PartyRole r) => tied?.Contains(r) ?? (r == dps[0] || r == dps[1]);
        var pair = LineupDps.Where(Linked).ToArray();
        var free = BaitDps.Where(r => !Linked(r)).ToArray();
        links = shape switch
        {
            0 => [healer, pair[1], tank, pair[0]],
            1 => [healer, tank, pair[1], pair[0]],
            _ => [healer, tank, pair[0], pair[1]],
        };
        // Preserve the original seeded water draws independently of strategy positions.
        PartyRole[] chainedPool = [healer, tank, pair[1], pair[0]];
        if (shape != 0) (chainedPool[1], chainedPool[1 + shape]) = (chainedPool[1 + shape], chainedPool[1]);
        PartyRole[] freePool = [(PartyRole)(5 - (int)healer), (PartyRole)(1 - (int)tank), free[1], free[0]];
        TetherWater = chainedPool[tetherWaterIndex];
        FreeWater = freePool[freeWaterIndex];
        if (targets?.Has("fru.linkwater") == true)
        {
            var water = targets.Roles("fru.linkwater");
            TetherWater = water.Single(r => links.Contains(r));
            FreeWater = water.Single(r => !links.Contains(r));
        }
    }

    public PartyRole[] Waters => [TetherWater, FreeWater];

    public (PartyRole, PartyRole) ChainLink(int index) => (links[index], links[(index + 1) % 4]);
}
