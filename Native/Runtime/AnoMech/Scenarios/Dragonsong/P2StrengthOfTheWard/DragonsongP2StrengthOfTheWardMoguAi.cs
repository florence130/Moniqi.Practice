using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard.DragonsongP2StrengthOfTheWardState;

namespace AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard;

// CN party-finder Mogu (莫古力) P2 opening and 一运 (frames P2 00m24s-06m00s).
public sealed class DragonsongP2StrengthOfTheWardMoguAi : IScenarioAi<DragonsongP2StrengthOfTheWardState>
{
    public string Name => "国服 · 莫古力";
    public string Group => "CN";

    // "4D3C半场为MT组 A1B2半场为ST组".
    private static readonly PartyRole[] MtGroup = [PartyRole.MainTank, PartyRole.RegenHealer, PartyRole.MeleeDpsA, PartyRole.PhysRangedDps];
    private static readonly PartyRole[] StGroup = [PartyRole.OffTank, PartyRole.ShieldHealer, PartyRole.MeleeDpsB, PartyRole.CasterDps];

    private DragonsongP2StrengthOfTheWardState state = null!;

    public void Run(DragonsongP2StrengthOfTheWardState stateParam, SimWorld world)
    {
        state = stateParam;
        var ai = new AiManager(world);
        var secondHalfTowerAt = world.Events.Elapsed + DragonsRageAt + .07f;
        world.Teaching.Explain(42f, 10.8f, "苍穹骑士团 · 跳跃与冲锋", world.Party.PlayerRole.IsTank() ? "双坦各接一条冲锋线。" : "跳跃点名、分摊目标或协助分摊。", role => role.IsTank() ? "接骑士连线，把冲锋带离人群。" :
            state.Leapers.Contains(role) ? "跳跃点名，分散后进塔。" : role == state.RageTarget ? "带分摊，和无跳跃队友集合。" : "无跳跃，找分摊目标。", role => world.Events.Elapsed < secondHalfTowerAt ? SecondHalfSpot(role) : TowerSpot(role));

        // Opening: the main tank holds Thordan facing north, everyone else gathers behind to bait the
        // Mercy cones south, then steps 56° off them; back in for the three Mights on the main tank.
        ai.Move(0f, () => ByRole(role => role == PartyRole.MainTank ? new Vector3(0, 0, -3) : new Vector3(0, 0, 3)), arrivalTime: 2.8f);
        ai.Move(3.1f, () => ByRole(role => role == PartyRole.MainTank ? new Vector3(5, 0, -3)
            : new Vector3((int)role % 2 == 0 ? -6 : 6, 0, 4)), jitter: 0.2f, arrivalTime: 4.4f);
        ai.Move(4.7f, () => Single(PartyRole.MainTank, new Vector3(0, 0, -3)), arrivalTime: 6.0f);

        // Each group to its safe gap at the wall: tank in the middle, DPS 17° either side (5.8y apart
        // for the 5y Lightning Storm, 9y+ from the neighbouring Spiral Thrusts), healer 13y out (6.5y
        // from the tank, 9.2y from the thrusts, outside ring 2).
        ai.Move(KnightsLandAt, () => ByRole(GapSpot), jitter: 0, sprint: true, casterArrivalTime: SpiralThrustAt - .6f);
        // Heavy Impact rings every 1.9s from the middle: the healer steps inside 12y once ring 2 is
        // done, the rest come in to 12y once ring 3 is done; at 12y the eight stand 24° apart for the
        // baited Mercy cones (±15°).
        // After the lances resolve, rotate along the outer ring before stepping inside. The local
        // melee can then bait its own cone even at normal run speed with Sprint still recharging.
        ai.Move(SpiralThrustAt + .25f, () => ByRole(role => GroupOf(role).Index != 1 ? Protean(role, 19.5f) : null),
            jitter: 0, precise: true);
        ai.Move(35.0f, () => ByRole(role => GroupOf(role).Item2 == 1 ? Protean(role, 8f) : null), arrivalTime: 36.6f);
        ai.Move(36.85f, () => ByRole(role => Protean(role, 12f)), arrivalTime: 38.0f);

        // Second half, around Thordan's bearing T: tanks T∓16 at 20.5y for their own knight's tether
        // (the charge and Bladedance miss the stack); leapers T-100, T+180, T+100 (24y+ from everyone);
        // the rest stack at T 19y for Dragon's Rage with both tanks inside its 8y. Every spot stays
        // 9.5y+ from the void zones (18y at T±45/T±135, 9y at T+90k), where the retail tanks stood
        // (~20.4y, ~16°).
        ai.Move(39.8f, () => ByRole(SecondHalfSpot), arrivalTime: 47.5f);
        // Once Dragon's Rage is down: the leapers take the 9/6/3 towers beside them, the stack the
        // 10:30/12/1:30.
        // Thordan is absent here. After the Rage snapshot the local runner gains nothing by waiting to leave.
        ai.Move(DragonsRageAt + 0.07f, () => ByRole(TowerSpot), arrivalTime: 52.5f,
            useArrivalTime: member => member is not SimPlayer ||
                DragonsongFight.Of(world) is not { SourceOwnsActions: true, SourceOwnsP1Support: true });

        // Thordan back in the middle; Heavenly Heel on the main tank, the off tank takes the Mights.
        static Vector3 TankSpot(PartyRole role) => role == PartyRole.MainTank ? new(0, 0, -3) : new(-4, 0, -1);
        if (DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true })
        {
            ai.Move(TowersAt + .2f, () => ByRole(role => role.IsTank() ? null : Behind(role)), casterArrivalTime: 61f);
            world.Events.Add(BashAt, () => ai.Move(DragonsongP2StrengthOfTheWardScenario.LastBladedanceHitAfterBash + .15f,
                () => ByRole(role => role.IsTank() ? TankSpot(role) : null), sprint: true));
        }
        else
            ai.Move(55f, () => ByRole(role => role.IsTank() ? TankSpot(role) : Behind(role)), casterArrivalTime: 61f);
        foreach (var at in new[] { 71.4f, 73.3f })
            ai.Move(at, () => ByRole(role => role.IsTank() ? role == (DragonsongFight.Of(world)?.HeelMightHolder ?? PartyRole.OffTank)
                ? new Vector3(0, 0, -3) : new Vector3(4, 0, -1) : null), arrivalTime: 74.0f);
    }

    private static (bool Mt, int Index) GroupOf(PartyRole role)
        => Array.IndexOf(MtGroup, role) is var i and >= 0 ? (true, i) : (false, Array.IndexOf(StGroup, role));

    private float GapBearing(PartyRole role) => GroupOf(role).Mt ? state.MtGapBearing : state.StGapBearing;

    private Vector3? GapSpot(PartyRole role)
    {
        var g = GapBearing(role);
        return GroupOf(role).Index switch
        {
            0 => Bearing(g, 19.5f),
            1 => Bearing(g, 13f),
            2 => Bearing(g - 17f, 19.5f),
            _ => Bearing(g + 17f, 19.5f),
        };
    }

    private Vector3? Protean(PartyRole role, float radius)
        => Bearing(GapBearing(role) + new[] { -12f, 12f, -36f, 36f }[GroupOf(role).Index], radius);

    private Vector3? SecondHalfSpot(PartyRole role)
    {
        var t = state.ThordanBearing;
        if (role == PartyRole.MainTank) return Bearing(t - 16f, 20.5f);
        if (role == PartyRole.OffTank) return Bearing(t + 16f, 20.5f);
        var leap = LeaperIndex(role);
        return leap >= 0 ? Bearing(t + new[] { -100f, 180f, 100f }[leap], 19.5f) : Bearing(t, 19f);
    }

    private Vector3? TowerSpot(PartyRole role)
    {
        if (role is PartyRole.MainTank or PartyRole.OffTank) return null;
        var t = state.ThordanBearing;
        var leap = LeaperIndex(role);
        if (leap >= 0) return Bearing(t + new[] { 270f, 180f, 90f }[leap], DragonsongP2StrengthOfTheWardScenario.TowerRadius);
        var stack = Enum.GetValues<PartyRole>().Where(r => r is not (PartyRole.MainTank or PartyRole.OffTank) && LeaperIndex(r) < 0).ToList().IndexOf(role);
        return Bearing(t + new[] { 315f, 0f, 45f }[stack], DragonsongP2StrengthOfTheWardScenario.TowerRadius);
    }

    private int LeaperIndex(PartyRole role) => state.Leapers.OrderBy(r => r).ToList().IndexOf(role);

    private static Vector3 Behind(PartyRole role) => new((int)role % 2 == 0 ? -2 : 2, 0, 4);

    private static IAiMove ByRole(Func<PartyRole, Vector3?> at)
        => AiMove.Create(Enum.GetValues<PartyRole>().Select(role => at(role) is { } p ? new Vector2(p.X, p.Z) : (Vector2?)null).ToArray()).NaturalOrder();

    private static IAiMove Single(PartyRole role, Vector3 at) => AiMove.Single(role, new Vector2(at.X, at.Z));
}
