using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Tea;
using static AnoMech.Scenarios.Tea.TeaArena;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Tests;

// Check the guide's roles and landmarks independently of the route's waypoint functions.
internal sealed class TeaRobotGuideProbe(int seed)
{
    private static readonly ushort[] Colors = [2222, 2223, 2138, 2137];
    private static readonly ushort[] Judgments = [2224, 2225, 2140, 2139];
    private static readonly int[] Seats = [0, 1, 2, 3, 4, 5, 6, 7];
    private static readonly int[] WaterDps = [4, 6, 7];
    private Vector2[] center = [];
    private float[] headings = [];
    private int waterTwo, north, south;
    private int[] first = [];
    private int[] seekers = [];
    private Vector2[] waiting = [];
    private int[] donors = [];
    internal int Checks { get; private set; }

    internal void Sample(ScenarioProbe probe)
    {
        var party = probe.World.Party;
        SimCharacter Member(int seat) => party.Get(seat)!;
        Vector2 P(int seat) => Flat(Member(seat));
        int Color(int seat) => Array.FindIndex(Colors, id => Member(seat).HasStatus(id));
        int Required(int seat) => Array.FindIndex(Judgments, id => Member(seat).HasStatus(id));
        SimEnemy[] Active(uint id) => probe.World.Children.OfType<SimEnemy>()
            .Where(m => m.IsActive && m.BNpcBaseId == id).ToArray();
        int[] Inside(int holder) => Seats.Where(i => Within(P(i), P(holder), 8)).ToArray();
        void Check(bool pass, string reason) =>
            Assert.That(pass, Is.True, $"Seed {seed} at {probe.Time:F2}s {reason}");
        if (probe.Crossed(21.8f))
        {
            center = Seats.Select(P).ToArray();
            first = Seats.Where(i => Color(i) >= 0).ToArray();
            seekers = Seats.Except(first).ToArray();
            Check(first is [0, 1, 2, 3] or [4, 5, 6, 7], "starting decree group");
            int[] clockwise = [0, 4, 3, 7, 1, 5, 2, 6];
            for (var lane = 0; lane < 8; lane++)
                Check(Within(center[clockwise[lane]], Clock(lane * 45, 3.4f), .4f), $"center lane {lane}");
            Checks++;
        }
        if (probe.Crossed(23.5f))
        {
            var wheels = Active(BNpcBaseId.SteamChakram);
            Check(wheels.Length == 2 && (Flat(wheels[0]) + Flat(wheels[1])).Length() < .1f, "opposite wheels");
            headings = wheels.Select(wheel => wheel.Rotation).ToArray();
            foreach (var wheel in wheels)
                Check(center.Any(start => MathF.Cos(Heading(Flat(wheel), start) - wheel.Rotation) > .99999f), "initial bait");
            Checks++;
        }
        if (probe.Crossed(29))
        {
            var wheels = Active(BNpcBaseId.SteamChakram);
            for (var i = 0; i < 2; i++)
                Check(MathF.Cos(wheels[i].Rotation - headings[i]) > .99999f, "wheel must not retarget");
            var axis = Vector2.Normalize(Flat(wheels[0]));
            var safe = new Vector2(-axis.Y, axis.X);
            Check(Seats.All(i => Math.Abs(Vector2.Dot(P(i), safe)) > 14), "outside wheel lane");
            Check(Seats.Count(i => Vector2.Dot(P(i), safe) > 0) == 4, "four per side");
            if (Math.Abs(axis.Y) < .01f)
                Check(new[] { 6, 0, 4, 3 }.All(i => P(i).Y < 0), "east-west wheels require D3 MT D1 H2 north");
            Checks++;
        }
        if (probe.Crossed(50.9f) || probe.Crossed(80.35f) || probe.Crossed(109.8f))
        {
            var wet = Seats.Single(i => Member(i).HasStatus(2142));
            var thunder = Seats.Single(i => Member(i).HasStatus(2143));
            if (probe.Time < 60)
            {
                Check(wet is 2 or 3 && thunder >= 4 && Within(P(wet), new(-13.75f, 0), 1), "water one at D");
                Assert.That(Inside(wet), Is.EquivalentTo(WaterDps.Append(wet).Except([thunder])));
                Assert.That(Inside(thunder), Is.EquivalentTo(new[] { thunder, 5 - wet }));
            }
            else if (probe.Time < 90)
            {
                waterTwo = wet;
                Assert.That(Inside(wet), Is.EquivalentTo(WaterDps));
                Assert.That(Inside(thunder), Is.EquivalentTo(new[] { 2, 3 }));
                Check(Within(P(wet), new(17.1f, 0), .8f), "second water between 3 and 4");
            }
            else
            {
                Assert.That(Inside(wet), Is.EquivalentTo(WaterDps.Except([waterTwo]).Append(5 - thunder)));
                Assert.That(Inside(thunder), Is.EquivalentTo(new[] { waterTwo, thunder }));
                Check(P(thunder).X < -5 && P(wet).X > 16, "thunder west, water east");
            }
            Checks++;
        }
        if (probe.Crossed(59.4f) || probe.Crossed(61.45f))
        {
            var origin = Flat(Active(BNpcBaseId.BruteJustice).Single());
            Assert.That(Seats.OrderByDescending(i => Vector2.DistanceSquared(P(i), origin)).Take(2),
                Is.EquivalentTo(new[] { 6, 7 }));
            Check(probe.Time < 60 ? P(6).Y > 16 && P(7).X > 12 && P(7).Y > 7 :
                P(6).X > 9 && Within(P(6), P(7), 4), "bait fire first, then mines");
            Checks++;
        }
        if (probe.Crossed(66.4f))
        {
            north = P(6).Y < 0 ? 6 : 7;
            south = 13 - north;
            Check(P(4).Y < P(2).Y && P(5).Y > P(3).Y && P(south).Y > 0, "split counters");
            Check(Within(P(north), P(4), 5) && Within(P(north), P(2), 5) &&
                Within(P(south), P(5), 5) && Within(P(south), P(3), 5), "ranged fill separate groups");
            Checks++;
        }
        if (probe.Crossed(72.9f))
        {
            Check(Color(0) == Color(4) && Color(1) == Color(5) &&
                Color(north) == Color(2) && Color(south) == Color(3), "same counter partners on pass two");
            Checks++;
        }
        if (probe.Crossed(94.35f))
        {
            foreach (var half in new[] { first, seekers })
                Assert.That(half.Select(Required), Is.EquivalentTo(new[] { 0, 1, 2, 3 }));
            Check(Seats.All(i => Member(i).HasStatus(1035)), "all eight penalties");
            waiting = first.Select(P).ToArray();
            donors = seekers.Select(i => first.Single(j => Color(j) == Required(i))).ToArray();
            Checks++;
        }
        if (probe.Crossed(99.95f))
        {
            for (var index = 0; index < 4; index++)
            {
                Check(Within(P(first[index]), waiting[index], .25f), "poison stays");
                Check(Within(P(seekers[index]), P(donors[index]), 1.25f), "vaccine seeks matching poison");
            }
            Checks++;
        }
        if (probe.Crossed(122.25f) || probe.Crossed(128.1f))
        {
            var ice = Flat(Active(BNpcBaseId.GelidGaol).Single());
            if (probe.Time < 123)
                Check(P(1).Y > ice.Y && MathF.Abs(P(1).X - ice.X) < 1, "ST waits south until wind starts");
            else
            {
                foreach (var i in Seats)
                    Check(Color(i) == Required(i) && MathF.Abs(P(i).X - ice.X) < .5f && P(i).Y < ice.Y, "cover and color");
                var rows = Seats.OrderByDescending(i => P(i).Y).Select(Color);
                Assert.That(rows, Is.EqualTo(new[] { 0, 0, 1, 1, 2, 2, 3, 3 }));
            }
            Checks++;
        }
        if (probe.Crossed(148.5f))
        {
            Check(Within(P(0), P(1), 3) && P(0).X < -12 && P(0).Y > 0, "tanks at D");
            Check(Seats.Skip(2).Where(i => i != 6).All(i => !Within(P(i), P(0), 3)), "punch only on tanks");
            foreach (var robot in new[] { BNpcBaseId.BruteJustice, BNpcBaseId.CruiseChaser })
            {
                var boss = Flat(Active(robot).Single());
                Check(boss.X < -8 && Vector2.Dot(P(0) - boss, P(2) - boss) < 0,
                    $"party behind robot {robot} at {boss}");
            }
            Checks++;
        }
        if (probe.Crossed(155.85f))
        {
            Check(P(6).X > 14 && Seats.Where(i => i != 6).All(i => P(i).X < -16), "D3 baits jump alone");
            Checks++;
        }
    }
}
