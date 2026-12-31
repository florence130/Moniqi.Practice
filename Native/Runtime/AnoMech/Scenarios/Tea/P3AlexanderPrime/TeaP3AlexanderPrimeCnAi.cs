using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Core.Game.Party.PartyRole;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea.P3AlexanderPrime;

public sealed class TeaP3AlexanderPrimeCnAi : IScenarioAi<TeaP3AlexanderPrimeState>
{
    public string Name => "CN 鱼子酱";
    public string Group => "国服";
    private TeaP3AlexanderPrimeState state = null!;
    private SimWorld world = null!;
    private float origin;
    private Vector2 launch;
    private float Elapsed => world.Events.Elapsed - origin;
    private int OddSide => state.BruteJusticeNorthWest ? -1 : 1;
    private PartyRole Number(int number) => state.Numbers[number - 1];
    private static Vector2 Flat(Vector3 pos) => new(pos.X, pos.Z);
    private Vector2 Inception(float x, float north) => new(x, state.AlexanderPrimeNorth ? -north : north);
    private readonly Dictionary<PartyRole, int> crystalPlaces = [];
    private PartyRole JumpBait => state.RestrainingOrderTank;

    public void Run(TeaP3AlexanderPrimeState stateParam, SimWorld worldParam)
    {
        state = stateParam;
        world = worldParam;
        origin = world.Events.Elapsed;
        At(origin == 0 ? .3f : 1.1f, () => FormUp(MainTank));
        Provoke(21.1f, OffTank);
        At(22.6f, () => FormUp(OffTank));
        At(32f, GroupAtCenter);
        At(36.8f, PlaceInception);
        At(43f, () => SplitCrossedLines(1));
        At(44.3f, () => SplitCrossedLines(-1));
        At(47.95f, () =>
        {
            for (var index = 0; index < state.OrbHolders.Count; index++) WaitForContact(index);
        });
        At(49.18f, EscapeCrystals);
        At(65.25f, () => MoveAll(r => Inception(((int)r % 4 - 1.5f) * 1.3f, r.IsTank() ? -7f : -3f)));
        At(72.4f, () => launch = state.Objects.TrueHeart is { } heart ? Flat(heart.Position) : Vector2.Zero);
        At(72.95f, FollowHeart);
        At(80.4f, BaitSwords);
        At(88.48f, () =>
        {
            foreach (var role in PerRole.All.Where(r => r != JumpBait)) Center(role);
        });
        At(89.56f, () => Center(JumpBait));
        At(91.6f, () => FormUp(OffTank));
        Provoke(93.4f, OffTank);
        Provoke(112.1f, MainTank);
        At(113.6f, () => FormUp(MainTank));
        At(123.5f, GroupAtCenter);
        PlanWormhole();
        At(161.2f, SplitEnumeration);
        At(166.25f, () => FormUp(MainTank));
        Provoke(169.4f, MainTank);
        At(194.9f, () => Stack(new(2.6f, 6)));
        At(199.2f, FollowAdds);
    }

    private void FormUp(PartyRole holding) => MoveAll(role => role == holding ? new(0, -6f) :
        role.IsTank() ? new(6.2f, 1.6f) : new(((int)role % 3 - 1) * 1.3f, 5.6f + (int)role / 3));

    private void PlaceInception()
    {
        crystalPlaces.Clear();
        var available = state.CrystalHolders.ToList();
        for (var index = 0; available.Count > 0; index++)
        {
            var place = CrystalPoint(index);
            var nearest = available.MinBy(role => world.Party.Get(role) is { } member
                ? Vector2.DistanceSquared(Flat(member.Position), place) : float.MaxValue);
            crystalPlaces[nearest] = index;
            available.Remove(nearest);
        }
        foreach (var (role, index) in crystalPlaces) Move(role, CrystalPoint(index));
        YieldOccupiedCrystals();
        for (var k = 0; k < state.OrbHolders.Count; ++k)
            if (state.Objects.Plasmaspheres[k] is { } orb)
                Move(state.OrbHolders[k], Inception(-MathF.Sign(orb.Position.X) * 13.1f, 13.1f));
    }

    private Vector2 CrystalPoint(int index) => Inception(index % 2 == 0 ? -5.35f : 5.35f, index < 2 ? -17.6f : -7f);

    private void YieldOccupiedCrystals()
    {
        if (Elapsed >= 48.95f) return;
        foreach (var human in state.CrystalHolders)
        {
            if (world.Party.Get(human) is not { } member || !member.IsAlive() || world.Party.IsBotDriven(member)) continue;
            var position = Flat(member.Position);
            var occupied = crystalPlaces.MinBy(pair => Vector2.DistanceSquared(position, CrystalPoint(pair.Value)));
            if (occupied.Key == human || Vector2.Distance(position, CrystalPoint(occupied.Value)) > 4.5f ||
                world.Party.Get(occupied.Key) is not { } other || !world.Party.IsBotDriven(other)) continue;
            var vacated = crystalPlaces[human];
            crystalPlaces[human] = occupied.Value;
            crystalPlaces[occupied.Key] = vacated;
            Move(occupied.Key, CrystalPoint(vacated), sprint: true);
            Move(human, CrystalPoint(occupied.Value));
        }
        world.Events.Add(.16f, YieldOccupiedCrystals);
    }

    private void SplitCrossedLines(int destinationSide)
    {
        var prime = Inception(0, 21.5f);
        var candidates = state.Objects.Plasmaspheres.Select((orb, k) => (orb, k))
            .Where(p => p.orb != null && MathF.Sign(p.orb.SpawnConfig.Placement.Position.X) == -destinationSide)
            .ToArray();
        if (candidates.Length != 2) return;
        var near = candidates.MinBy(p => Vector2.DistanceSquared(Flat(p.orb!.SpawnConfig.Placement.Position), prime));
        Move(state.OrbHolders[near.k], new(destinationSide * 18.45f, 0));
    }

    private void EscapeCrystals()
    {
        foreach (var role in state.CrystalHolders)
            ApproachFlames(role, Inception((crystalPlaces[role] % 2 == 0 ? -1 : 1) * .85f, 16.8f));
    }

    private void WaitForContact(int index)
    {
        var role = state.OrbHolders[index];
        if (world.Party.Get(role) is not { } member || !member.IsAlive()) return;
        var orb = state.Objects.Plasmaspheres[index];
        var popped = state.Commands?.OrbPopped(index) ?? (orb is { Dead: true } ||
            orb is { IsActive: true } && Vector3.Distance(member.Position, orb.Position) <= 1);
        if (!popped)
        {
            if (Elapsed < 55.2f) world.Events.Add(.08f, () => WaitForContact(index));
            return;
        }
        var point = Flat(member.Position);
        if (point.X < 0) ApproachFlames(role, Inception(-13, 13));
        else if (role.IsTank()) ApproachFlames(role, Inception(0, 11.5f), Inception(-12.2f, 8.8f));
        else if (point.X > 16) ApproachFlames(role, Inception(13.1f, 13.1f), Inception(0, 18));
        else ApproachFlames(role, Inception(0, 18));
    }

    private void ApproachFlames(PartyRole role, params Vector2[] path)
    {
        var next = 0;
        void Advance()
        {
            if (Elapsed > 60.2f || world.Party.Get(role) is not { } member || !member.IsAlive()) return;
            if (next > 0 && Vector2.Distance(Flat(member.Position), path[next - 1]) > .65f && Elapsed < 57.2f)
            {
                world.Events.Add(.1f, Advance);
                return;
            }
            if (next < path.Length && Elapsed < 57.2f)
            {
                Move(role, path[next++], sprint: true);
                world.Events.Add(.1f, Advance);
                return;
            }
            if (role.IsTank() && Elapsed < 56.1f)
            {
                world.Events.Add(56.1f - Elapsed, Advance);
                return;
            }
            var destination = role switch
            {
                MainTank => Inception(-18.15f, 0),
                OffTank => Inception(-17.35f, -7.7f),
                _ => Inception(-13f + ((int)role % 3 - 1) * .5f, 13f + ((int)role / 3 - 1) * .5f)
            };
            Move(role, destination, sprint: true);
        }
        Advance();
    }

    private void FollowHeart()
    {
        if (state.Objects.TrueHeart is not { IsActive: true } heart || !heart.ShowsStatus(StatusId.EnigmaCodexHeart) ||
            (Flat(heart.Position) - launch).LengthSquared() < .01f)
        {
            if (Elapsed < 75.9f) world.Events.Add(.1f, FollowHeart);
            return;
        }
        var direction = Vector2.Normalize(Flat(heart.Position) - launch);
        var projection = Vector2.Dot(launch, direction);
        var north = Vector2.Normalize(launch + direction * (MathF.Sqrt(projection * projection + 21.5f * 21.5f - launch.LengthSquared()) - projection));
        var right = new Vector2(-north.Y, north.X);
        foreach (var role in PerRole.All)
        {
            var left = role.IsTank() || role == state.SharedSentence;
            var offset = role == MainTank ? -.8f : role == OffTank ? .8f : left ? 0f : ((int)role - 4.5f) * .38f;
            Move(role, (left ? -17.6f : 17.6f) * right + offset * north, sprint: true);
        }
        TeaInceptionAi.ScheduleSentence(world, state, Elapsed, -right, (role, point) => Move(role, point));
    }

    private void BaitSwords()
    {
        Move(RegenHealer, new(0, -1.2f), sprint: true);
        Move(ShieldHealer, new(0, 2.15f), sprint: true);
        Move(state.RestrainingOrderDps, new(-3.1f, 0), sprint: true);
        Move(JumpBait, new(18.8f, 0), sprint: true);
        foreach (var role in state.AggravatedAssault.Append(JumpBait == OffTank ? MainTank : OffTank).Append(state.SharedSentence))
            Move(role, new(7.6f + .22f * ((int)role % 3), .3f * ((int)role % 4 - 1.5f)), sprint: true);
    }

    private void PlanWormhole()
    {
        At(125.85f, () => Stack(new(12.9f * OddSide, -12.9f)));
        At(132.85f, () =>
        {
            MoveNumber(1, 9.35f, -9.35f, outward: true);
            MoveNumber(2, 13.2f, -13.2f);
            MoveNumber(3, 13.65f, 13.25f, outward: true);
            MoveNumber(4, 12.4f, 12.4f);
            MoveNumber(5, 16.7f, .4f);
            MoveNumber(6, 18.55f, .5f);
            MoveNumber(7, 17.65f, 2.15f);
            MoveNumber(8, 18.05f, 2.2f);
        });
        Resist(138.45f, 1, 2);
        At(140.8f, () =>
        {
            MoveNumber(1, 13.3f, -13.3f, outward: true);
            Soak(5, 1);
            Soak(6, 1);
            WaitAtWall(7);
            WaitAtWall(8);
        });
        At(142.08f, () => MoveNumber(4, 13.65f, 13.25f));
        Resist(142.65f, 3, 4);
        At(146.36f, () => WaitAtWall(3));
        At(146.73f, () =>
        {
            MoveNumber(5, 13.1f, -13.1f, outward: true);
            MoveNumber(6, 13.1f, -13.1f);
            Soak(7, 2);
            Soak(8, 2);
            WaitAtWall(1);
            WaitAtWall(2);
        });
        Resist(146.95f, 5, 6);
        At(147.8f, () => WaitAtWall(4));
        At(150.97f, () =>
        {
            MoveNumber(7, 13.65f, 13.25f, outward: true);
            MoveNumber(8, 13.65f, 13.25f);
        });
        Resist(151.25f, 7, 8);
        At(152.12f, () => { Center(Number(5)); Center(Number(6)); });
        At(152.35f, () => { Soak(1, 3); Soak(2, 3); });
        At(155.15f, () => { Center(Number(1)); Center(Number(2)); });
        At(156.28f, GroupAtCenter);
    }

    private void MoveNumber(int number, float distance, float z, bool outward = false)
    {
        var side = number % 2 == 1 ? OddSide : -OddSide;
        Move(Number(number), new(side * distance, z), sprint: true, facing: outward ? MathF.Atan2(side, MathF.Sign(z)) : null);
    }

    private void WaitAtWall(int number)
    {
        var side = number % 2 == 1 ? OddSide : -OddSide;
        var z = side * (state.PuddlesMirrored ? -1 : 1);
        MoveNumber(number, 18.6f, number switch { 1 or 2 => -1.5f, 3 or 4 => 1.4f, _ => -z * 2.3f });
    }

    private void Soak(int number, int wave)
    {
        var side = number % 2 == 1 ? OddSide : -OddSide;
        var z = side * (state.PuddlesMirrored ? -1 : 1);
        switch (wave)
        {
            case 1: MoveNumber(number, 17.4f, z < 0 ? -4.8f : 1.1f); break;
            case 2: MoveNumber(number, 15.8f, z * 3.55f); break;
            case 3: MoveNumber(number, 11.5f, z * 4f); break;
        }
    }

    private void SplitEnumeration()
    {
        var marked = state.Enumerations.Order().ToArray();
        Move(marked[0], new(0, 5));
        Move(MainTank, new(-.9f, 5.9f));
        Move(OffTank, new(.9f, 5.9f));
        Move(marked[1], new(0, -5));
        Move(RegenHealer, new(-.9f, -5.9f));
        Move(ShieldHealer, new(.9f, -5.9f));
        var free = TeaP3AlexanderPrimeState.Dps.Except(marked).ToArray();
        Move(free[0], new(-6, 0));
        Move(free[1], new(6, 0));
    }

    private void FollowAdds()
    {
        if (Elapsed > 275) return;
        if (state.Objects.CruiseChaser is { Targetable: true }) { world.Events.Add(.2f, FollowAdds); return; }
        Stack(new(-2.6f, 6));
        WaitForJustice();
    }

    private void WaitForJustice()
    {
        if (Elapsed > 275) return;
        if (state.Objects.BruteJustice is { Targetable: true }) { world.Events.Add(.2f, WaitForJustice); return; }
        Stack(new(0, -3));
        WaitForJudgment();
    }

    private void WaitForJudgment()
    {
        if (Elapsed > 275) return;
        if (state.Objects.AlexanderPrime is { IsCasting: true, CastActionId: ActionId.DivineJudgment })
        {
            world.Events.Add(.15f, WaitForJudgment);
            return;
        }
        var cue = (state.Commands?.JudgmentAt ?? Elapsed) + TeaP3AlexanderPrimeScenario.FourSecondCue;
        world.Events.Add(MathF.Max(0, cue - Elapsed), () => state.Commands?.AttemptTankLimitBreak());
    }

    private void Provoke(float time, PartyRole tank) => At(time, () =>
        state.Commands?.Request(tank, TeaP3AlexanderPrimeScenario.Provoke, state.Objects.AlexanderPrime));

    private void Resist(float time, int odd, int even) => At(time, () =>
    {
        state.Commands?.Request(Number(odd), TeaP3AlexanderPrimeScenario.Resistance);
        state.Commands?.Request(Number(even), TeaP3AlexanderPrimeScenario.Resistance);
    });

    private void At(float time, Action action)
    {
        if (TeaP3AlexanderPrimePractice.Covers(state.Practice, time)) world.Events.Add(time, action);
    }

    private void GroupAtCenter() => Stack(Vector2.Zero);
    private void Center(PartyRole role) => Move(role, Flat(Geometry.OnCompass((int)role * 45, 1)));
    private void Stack(Vector2 point) => MoveAll(r => point + Flat(Geometry.OnCompass((int)r * 45, .35f)));
    private void MoveAll(Func<PartyRole, Vector2> positions)
    {
        foreach (var role in PerRole.All) Move(role, positions(role));
    }

    private void Move(PartyRole role, Vector2 point, bool sprint = false, float? facing = null)
    {
        if (world.Party.Get(role) is not { } member || !member.IsAlive()) return;
        var target = new Vector3(point.X, 0, point.Y);
        if (member is SimPlayer) world.Teaching.Point(role, target, null);
        if (!world.Party.IsBotDriven(member)) return;
        var speed = AiManager.TravelSpeed(world, member, Vector3.Distance(member.Position, target), sprint);
        if (facing != null) member.MoveTo(target, speed, facing);
        else member.MovePreciselyTo(target, speed);
    }
}
