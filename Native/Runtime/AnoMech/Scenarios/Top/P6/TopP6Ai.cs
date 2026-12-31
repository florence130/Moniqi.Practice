using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios.Top.P6WaveCannon2;
using static AnoMech.Core.Game.Party.PartyRole;

namespace AnoMech.Scenarios.Top.P6;

internal sealed class TopP6Ai : IScenarioAi<TopP6>
{
    public string Name => "Standard · 极限技与宇宙流星";
    private static readonly int[] Clocks = [0, 2, 6, 4, 5, 3, 7, 1];

    internal static int Clock(PartyRole role, bool meteor) => Clocks[(int)(meteor ? role switch
    {
        MainTank => PhysRangedDps,
        PhysRangedDps => MainTank,
        _ => role
    } : role)];

    // Clockwise from north. Unlimited rotates the entire route with the
    // first tell and reflects it when the sequence runs counterclockwise.
    internal static Vector2 Point(float eighths, float radius)
    {
        var angle = eighths * MathF.PI / 4;
        return new Vector2(MathF.Sin(angle), -MathF.Cos(angle)) * radius;
    }

    private static IAiMove Formation(Func<PartyRole, Vector2?> spot) =>
        AiMove.Create(Enum.GetValues<PartyRole>().Select(spot).ToArray()).NaturalOrder();

    private static IAiMove Autos(float direction, float stack) => Formation(role => role switch
    {
        MainTank => Point(direction + 4, 6),
        OffTank => Point(direction + 1, 14.5f),
        _ => Point(direction, stack)
    });

    private static IAiMove Dive(float direction) => Formation(role => role switch
    {
        MainTank => Point(direction + 2, 5.3f),
        OffTank => Point(direction - 2, 5.3f),
        _ => Point(direction, 10.5f)
    });

    internal static void Regroup(AiManager ai, float at, float deadline) =>
        ai.Move(at, () => AiMove.All(new(0, 3)), _ => deadline, 0, deadline, precise: true);

    public void Run(TopP6 phase, SimWorld world)
    {
        var ai = phase.Movement!;
        void Move(float at, float deadline, Func<IAiMove> formation) =>
            ai.Move(at, formation, _ => deadline, 0, deadline, precise: true);
        Move(11.95f, 15.6f, () => Autos(4, 3));
        // The first Dive lands with the group still southwest. The observed
        // tanks baited at (-4.9,-5.1) and (5,-0.4), ahead of the stack.
        Move(39.2f, 43, () => Formation(role => role switch
        {
            MainTank => new(-5, -5),
            OffTank => new(5, 0),
            _ => new(-9.2f, 9.2f)
        }));
        Move(43.75f, 49.4f, () => Autos(4, 3));
        Move(54.5f, 63.8f, () => AiMove.All(Vector2.Zero));
        // 31663 snapshots 2.7s after the last bait at +20. Keep both
        // exits clear until the snapshot has run, including at low frame rates.
        ai.Move(TopP6.FirstUnlimited + UnlimitedExit, () => Formation(role => Point(Clock(role, meteor: false), 9)),
            jitter: 0, sprint: true, precise: true);
        Move(82.75f, 88.2f, () => Formation(role => new Vector2(0, role.IsTank() ? 7 : 10)));
        Move(89.05f, 92.6f, () => Autos(4, 3));
        Move(122.85f, 126.4f, () => Autos(4, 3));
        Move(131.1f, 140.25f, () => AiMove.All(Vector2.Zero));
        // The melee pair can cast from the Dive stack. Do not issue another
        // movement order to either caster between the two limit breaks.
        Move(157.45f, 163.3f, () => Formation(role => role.IsTank() ?
            Autos(phase.SecondDiveDirection, 10.5f)[(int)role] : null));
        Move(168.15f, 175.8f, () => Formation(role =>
            world.Party.SwapJobSeat(role) == MeleeDpsA ? null : Vector2.Zero));
        Move(173.35f, 175.8f, () => AiMove.Single(world.Party.SwapJobSeat(MeleeDpsA), Vector2.Zero));
        Move(176.45f, 179.5f, () => Formation(role =>
            Point(Clock(world.Party.SwapJobSeat(role), meteor: true), 13.5f)));
        Move(182.55f, 187, () => Formation(role => world.Party.SwapJobSeat(role) is CasterDps or PhysRangedDps ?
            null : SecondSpread(world.Party.SwapJobSeat(role))));
        Move(189.1f, 191.85f, () => Formation(role => world.Party.SwapJobSeat(role) == PhysRangedDps ?
            null : Vector2.Zero));
        Move(194.25f, 198.6f, () => Formation(role => world.Party.SwapJobSeat(role) == PhysRangedDps ?
            null : Flares(world.Party, phase.Flares)[(int)role]));
        var ranged = world.Party.GetByJobSeat(PhysRangedDps);
        var job = ranged is SimPartyNpc bot ? bot.ClassJob : ranged?.Proxy?.ClassJob ?? 0;
        var rangedCast = Natives.Data.Action(LimitBreakHandler.ActionId(job, 3))?.CastSeconds ?? 4.5f;
        Move(TopP6.LastRangedStart + rangedCast + .1f, 198.6f, () => AiMove.Single(world.Party.SwapJobSeat(PhysRangedDps),
            Flares(world.Party, phase.Flares)[(int)world.Party.SwapJobSeat(PhysRangedDps)]));
        Move(200.1f, 206, () => AiMove.All(new(0, 3)));
    }

    internal static void Arrow(AiManager ai, TopP6WaveCannon2State state, bool withCannon)
    {
        if (withCannon)
        {
            // Existing lane geometry ends at N, S, W, E, SW, SE, NE, NW.
            // Assign the global spread here. The original exercise and its
            // network replay still use their own natural seat order.
            new TopP6WaveCannon2Ai().Schedule(state, ai,
                [MainTank, ShieldHealer, RegenHealer, OffTank, MeleeDpsA, MeleeDpsB, CasterDps, PhysRangedDps]);
            return;
        }
        // The first Arrow has no simultaneous proteans. MT stays in front
        // while the other seven work the southwest lane at waymark 3.
        void Move(float at, float point, float end) =>
            ai.Move(at, () => Formation(role => new(-point, role == MainTank ? -point : point)),
                _ => end, jitter: 0, arrivalTime: end, precise: true);
        Move(2.1f, 7.45f, 9.45f);
        // Stay outside the 7.5 ± 2.5 lane without outranging the boss.
        Move(10.15f, state.InFirst ? 3 : 11, 11.7f);
        Move(14.2f, 7.5f, 15.7f);
        Move(state.InFirst ? 18.15f : 16.15f, 3, state.InFirst ? 19.7f : 17.7f);
    }

    private const float UnlimitedExit = 23;

    internal static void Unlimited(AiManager ai, int first, int turn, bool second)
    {
        const float start = -1.5f;
        void Step(float at, float offset, float radius) =>
            ai.Move(at, () => AiMove.All(Point(first + turn * offset, radius)), jitter: 0, precise: true);
        Step(10.05f, start, 7);
        for (var i = 0; i < 5; ++i)
            Step(12 + 2 * i + (i % 2 == 0 ? .46f : .05f), start + .64f * i, 14);
        if (second)
            ai.Move(UnlimitedExit, () => Dive(first + 2 * turn), jitter: 0, precise: true);
    }

    internal static Vector2 SecondSpread(PartyRole seat) => seat switch
    {
        ShieldHealer => Point(Clock(seat, meteor: true), 1.25f),
        CasterDps or PhysRangedDps => Point(Clock(seat, meteor: true), 13.5f),
        _ => Point(Clock(seat, meteor: true), seat == RegenHealer ? 6.25f : 8.5f)
    };

    internal static Vector2 FlareStack(SimParty party, PartyRole[] marked) =>
        Point(marked.Contains(party.SwapJobSeat(PhysRangedDps)) ? 4 : 0, 13.5f);

    internal static IAiMove Flares(SimParty party, PartyRole[] marked)
    {
        var ranged = party.SwapJobSeat(PhysRangedDps);
        var north = marked.Contains(ranged);
        var polar = north ? ranged : marked[0];
        var sides = marked.Where(role => role != polar).ToArray();
        // The reference DRG stayed at 16.4 on the west edge during 31668.
        // Mirror that radius for other melee users while keeping the stack opposite.
        float Radius(PartyRole role, float outer) => party.SwapJobSeat(role) is
            MainTank or OffTank or MeleeDpsA or MeleeDpsB ? 16.4f : outer;
        return Formation(role => role == polar ? Point(north ? 0 : 4, Radius(role, 18.5f)) :
            role == sides[0] ? Point(6, Radius(role, 18)) : role == sides[1] ? Point(2, Radius(role, 18)) :
            FlareStack(party, marked));
    }
}
