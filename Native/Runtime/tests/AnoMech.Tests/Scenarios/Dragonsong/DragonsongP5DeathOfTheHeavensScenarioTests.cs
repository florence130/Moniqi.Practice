using System;
using System.Numerics;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Tests.NegativeRun;

namespace AnoMech.Tests;

// Ser Guerrique west, King Thordan east, test eye west. Dooms: tanks and healers. Lightning Storm: MT north 12.6y, OT south 13.5y, H1 north-east, H2
// south-east; D1 north 20y, D2 south 20y, ranged north-west, caster south-west. Playstation: circles
// MT (3) and OT (9), triangles H1 (4:30) and D1 (10:30), squares H2 (7:30) and D2 (1:30), crosses
// ranged (6) and caster (12).
public class DragonsongP5DeathOfTheHeavensScenarioTests
{
    [TestCase(-1, -1)] [TestCase(-1, 1)] [TestCase(1, -1)] [TestCase(1, 1)]
    public void SteeredDeathTwisterKeepsMovingAcrossTheSnapshotAndStaysOutsideTheRing(int side, int northSouth)
    {
        var knight = new Vector3(side * 9, 0, 0);
        foreach (var far in new[] { false, true })
        {
            var spread = new Vector3(far ? -side * 15.7f : 0f, 0, northSouth * (far ? 12.7f : 20f));
            var exit = DragonsongP5DeathOfTheHeavensAi.MovingTwisterExit(spread, side);
            var delta = exit - spread;
            foreach (var speed in new[] { 3.4f, 4.3f, 6.5f, 8.3f })
            foreach (var delay in new[] { 0f, .2f, .329f })
            {
                Vector3 At(float clock) => spread + Vector3.Normalize(delta) * Math.Clamp(
                    (clock - DragonsongP5DeathOfTheHeavensAi.SteeredTwisterDeparture - delay) * speed, 0, delta.Length());
                var dropped = At(DragonsongP5DeathOfTheHeavensState.TwisterSnapshotAt);
                var armed = At(DragonsongP5DeathOfTheHeavensState.TwistersActiveAt);
                Assert.That(Vector3.Distance(dropped, armed), Is.GreaterThan(2f));
                for (var i = 0; i <= 16; i++)
                    Assert.That(Vector3.Distance(knight, Vector3.Lerp(spread, exit, i / 16f)), Is.GreaterThan(far ? 24f : 18f));
            }
        }
    }

    [Test]
    public void DeathTrioRollsFourCardinalsAndKeepsAllThreeChargeAxesDistinct()
    {
        var rolls = Enumerable.Range(0, 128).Select(seed => new DragonsongP5DeathOfTheHeavensState(new(seed))).ToArray();
        Assert.That(rolls.Select(s => s.GuerriqueBearing).Distinct(), Is.EquivalentTo(new[] { 0f, 90f, 180f, 270f }));
        foreach (var s in rolls)
        {
            Assert.That(s.DarkscaleBearing % 180f, Is.EqualTo(s.GuerriqueBearing % 180f));
            Assert.That(new[] { s.DarkscaleBearing, s.SpearBearing, s.DiveBearing }.Select(a => a % 180f).Distinct().Count(), Is.EqualTo(3));
            Assert.That(new[] { s.DarkscaleBearing, s.VidofnirBearing, s.ThordanBearing, s.EyeBearing }.Distinct().Count(), Is.EqualTo(4));
        }
    }

    [TestCase(1)] [TestCase(2)] [TestCase(3)] [TestCase(4)] [TestCase(5)] [TestCase(6)] [TestCase(7)] [TestCase(8)]
    public void RolledTrioPartySurvivesThroughTheCleanse(int seed)
    {
        var run = ScenarioRun.Execute(typeof(DragonsongP5DeathOfTheHeavensScenario), 0, seed, new() { StopAt = 43.6f });
        Assert.That(run.Passed, Is.True, run.ToString);
    }

    private static void Fixed(DragonsongP5DeathOfTheHeavensStateOverrides o)
    {
        o.GuerriqueEast = false;
        o.ThordanBearing = 90f;
        o.EyeBearing = 270f;
        o.Dooms = [PartyRole.MainTank, PartyRole.OffTank, PartyRole.RegenHealer, PartyRole.ShieldHealer];
        o.Shapes = new System.Collections.Generic.Dictionary<PartyRole, PlaystationShape>
        {
            [PartyRole.MainTank] = PlaystationShape.Circle, [PartyRole.OffTank] = PlaystationShape.Circle,
            [PartyRole.RegenHealer] = PlaystationShape.Triangle, [PartyRole.MeleeDpsA] = PlaystationShape.Triangle,
            [PartyRole.ShieldHealer] = PlaystationShape.Square, [PartyRole.MeleeDpsB] = PlaystationShape.Square,
            [PartyRole.PhysRangedDps] = PlaystationShape.Cross, [PartyRole.CasterDps] = PlaystationShape.Cross,
        };
    }

    [Test]
    public void SalvationLandsAtFourMarkedLocationsAndEachPoolCanBeConsumedOnce()
    {
        Vector3[] marked = [];
        Vector3[] baits = [];
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP5DeathOfTheHeavensScenario), 0, 2026, new()
        {
            StopAt = 38.5f,
            PlayerRole = PartyRole.MainTank,
            Overrides = o => Fixed((DragonsongP5DeathOfTheHeavensStateOverrides)o),
            Probe = p =>
            {
                var pools = p.World.Children.OfType<SimEventObject>().Where(o => o.IsActive && o.EObjRowId == DragonsongConstants.EObjId.WingsOfSalvation).ToArray();
                var mt = p.Member(PartyRole.MainTank)!;
                var ot = p.Member(PartyRole.OffTank)!;
                var clear = p.Member(PartyRole.MeleeDpsA)!;
                var fake = (FakeBattleCharas)Natives.BattleCharas;
                var impacts = fake.ActionEffects.Where(x => x.Effect.ActionId == ActionId.WingsOfSalvationAoe).ToArray();
                if (p.Crossed(26.08f))
                {
                    var unmarked = p.World.Party.ActiveMembers().Where(m => !m.HasStatus(StatusId.Doom)).ToArray();
                    foreach (var m in unmarked)
                    {
                        m.StopMoving();
                        m.SetPosition(m.Position + new Vector3(.45f, 0, .25f));
                    }
                    baits = unmarked.Select(m => m.Position).ToArray();
                }
                if (p.Crossed(26.3f))
                {
                    var casts = p.World.Children.OfType<SimEnemy>().Where(e => e.IsCasting && e.Casting.ActionId == ActionId.WingsOfSalvationAoe).ToArray();
                    Assert.That(casts.Length, Is.EqualTo(4));
                    marked = casts.Select(e => e.Casting.TargetLocation!.Value).ToArray();
                    Assert.That(marked, Is.EquivalentTo(baits));
                    Assert.That(marked.Distinct().Count(), Is.EqualTo(4));
                    Assert.That(casts.All(e => e.Casting.TargetId == null && Math.Abs(e.Casting.Total - 9.7f) < .01f), Is.True);
                    checks++;
                }
                if (p.Crossed(35.9f))
                {
                    Assert.That(impacts, Is.Empty);
                    Assert.That(pools, Is.Empty);
                    checks++;
                }
                if (p.Crossed(36.2f))
                {
                    Assert.That(impacts.Length, Is.EqualTo(4));
                    Assert.That(marked.All(at => impacts.Count(i => Vector3.Distance(p.World.Coordinates.ToLocal(i.Effect.Position), at) < .001f) == 1), Is.True);
                    Assert.That(mt.HasStatus(StatusId.Doom), Is.True);
                    Assert.That(pools, Is.Empty);
                    checks++;
                }
                if (p.Crossed(36.8f))
                {
                    Assert.That(pools.Length, Is.EqualTo(4));
                    Assert.That(mt.HasStatus(StatusId.Doom), Is.True);
                    mt.StopMoving(); mt.SetPosition(marked[0]);
                    clear.StopMoving(); clear.SetPosition(marked[1]);
                    checks++;
                }
                if (p.Crossed(37.2f))
                {
                    Assert.That(mt.HasStatus(StatusId.Doom), Is.False);
                    Assert.That(ot.HasStatus(StatusId.Doom), Is.True);
                    Assert.That(pools.Length, Is.EqualTo(2));
                    Assert.That(pools.Any(o => Vector3.Distance(o.Position, marked[0]) < .01f), Is.False);
                    Assert.That(pools.Any(o => Vector3.Distance(o.Position, marked[1]) < .01f), Is.False);
                    ot.StopMoving(); ot.SetPosition(marked[2]);
                    checks++;
                }
                if (p.Crossed(38.45f))
                {
                    Assert.That(ot.HasStatus(StatusId.Doom), Is.False);
                    Assert.That(pools.Length, Is.EqualTo(1));
                    checks++;
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(6));
    }

    [Test]
    public void SharingALightningStormSpotKillsBoth()
        => Negative<DragonsongP5DeathOfTheHeavensScenario>(PartyRole.MeleeDpsA)
            .Overrides<DragonsongP5DeathOfTheHeavensStateOverrides>(Fixed)
            .TeleportAt(25.5f, to: new Vector2(0, -13.5f))
            .ShouldKill(ActionId.LightningStormAoe, PartyRole.MeleeDpsA, PartyRole.MainTank);

    [Test]
    public void StayingOnYourTwisterDies()
        => Negative<DragonsongP5DeathOfTheHeavensScenario>(PartyRole.OffTank)
            .Overrides<DragonsongP5DeathOfTheHeavensStateOverrides>(Fixed)
            .FreezeAt(26.6f)
            .ShouldKill(ActionId.Twister, PartyRole.OffTank);

    // D1 stops after its sidestep, 20.5y from Ser Guerrique: ring 4 (18-24y) takes it.
    [Test]
    public void NotSteppingInBehindRingThreeDiesToRingFour()
        => Negative<DragonsongP5DeathOfTheHeavensScenario>(PartyRole.MeleeDpsA)
            .Overrides<DragonsongP5DeathOfTheHeavensStateOverrides>(Fixed)
            .FreezeAt(27.4f)
            .ShouldKill(ActionId.HeavyImpactFirst + 3, PartyRole.MeleeDpsA);

    // The main tank faces the eye outside the west edge.
    [Test]
    public void FacingTheEyeDies()
        => Negative<DragonsongP5DeathOfTheHeavensScenario>(PartyRole.MainTank)
            .Overrides<DragonsongP5DeathOfTheHeavensStateOverrides>(Fixed)
            .TeleportAt(39.0f, to: new Vector2(2.5f, 0), facing: -MathF.PI / 2)
            .ShouldKill(ActionId.DragonsGazeAoe, PartyRole.MainTank);

    // Keep the caster at a right angle to the ranged through the push. Moving
    // back after stretching the chain past 32y cannot restore a broken tether.
    [Test]
    public void UnbrokenChainKillsBothEnds()
        => Negative<DragonsongP5DeathOfTheHeavensScenario>(PartyRole.CasterDps)
            .Overrides<DragonsongP5DeathOfTheHeavensStateOverrides>(Fixed)
            .TeleportAt(38.8f, to: new Vector2(0, -2.5f), facing: MathF.PI)
            .TeleportAt(41.3f, to: new Vector2(0, -5))
            .At(41.6f, p => Assert.That(p.Member(PartyRole.CasterDps)!.HasStatus(StatusId.BurningChains), Is.True))
            .ShouldKill(ActionId.HolyChain, PartyRole.CasterDps, PartyRole.PhysRangedDps);
}
