using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard;
using AnoMech.Scenarios.Dragonsong.P5WrathOfTheHeavens;
using AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using AnoMech.Scenarios.Dragonsong.P2SanctityMeteors;

namespace AnoMech.Tests;

public class DragonsongPresentationTests
{
    [Test]
    public void SanctityShowsTheFourFireAndFourIceZonesThenClearsThem()
    {
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP2SanctityMeteorsScenario), 0, 2026, new()
        {
            Probe = p =>
            {
                var props = p.World.Children.OfType<SimEventObject>().Where(o => o.IsActive).ToArray();
                if (p.Crossed(12))
                {
                    Assert.That(props.Count(o => o.EObjRowId == DragonsongConstants.EObjId.Fire), Is.EqualTo(4));
                    Assert.That(props.Count(o => o.EObjRowId == DragonsongConstants.EObjId.Ice), Is.EqualTo(4));
                    checks++;
                }
                if (p.Crossed(DragonsongP2SanctityMeteorsState.VoidzonesEndAt + .5f))
                { Assert.That(props, Is.Empty); checks++; }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(2));
    }

    [Test]
    public void WrothShowsFourAkhMornPoolsAndClearsThemAtTheDangerBoundary()
    {
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP6WrothFlamesScenario), 0, 2026, new()
        {
            Probe = p =>
            {
                var count = p.World.Children.OfType<SimEventObject>().Count(o => o.IsActive && o.EObjRowId == DragonsongConstants.EObjId.AkhMorn);
                if (p.Crossed(20)) { Assert.That(count, Is.EqualTo(4)); checks++; }
                if (p.Crossed(29.5f)) { Assert.That(count, Is.Zero); checks++; }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(2));
    }

    [Test]
    public void WrathShowsHazardsOnlyDuringTheirExistingDangerWindows()
    {
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP5WrathOfTheHeavensScenario), 0, 2026, new()
        {
            Probe = p =>
            {
                var props = p.World.Children.OfType<SimEventObject>().Where(o => o.IsActive).ToArray();
                if (p.Crossed(DragonsongP5WrathOfTheHeavensScenario.IntroLead + 43)) { Assert.That(props.Count(o => o.EObjRowId == DragonsongConstants.EObjId.Twister), Is.EqualTo(8)); checks++; }
                if (p.Crossed(DragonsongP5WrathOfTheHeavensScenario.IntroLead + 53)) { Assert.That(props.Count(o => o.EObjRowId == DragonsongConstants.EObjId.LiquidHeaven), Is.EqualTo(5)); checks++; }
                if (p.Crossed(DragonsongP5WrathOfTheHeavensScenario.IntroLead + 60))
                {
                    Assert.That(props, Is.Empty);
                    Assert.That(p.World.Children.OfType<SimEnemy>().Any(e => e.IsActive && e.BNpcBaseId == DragonsongConstants.BNpcBaseId.SerCharibert), Is.False);
                    checks++;
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(3));
    }

    [Test]
    public void DeathShowsTheCleansePuddlesAndRemovesThem()
    {
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP5DeathOfTheHeavensScenario), 0, 2026, new()
        {
            Probe = p =>
            {
                var props = p.World.Children.OfType<SimEventObject>().Where(o => o.IsActive).ToArray();
                if (p.Crossed(37.5f))
                { Assert.That(props.Count(o => o.EObjRowId == DragonsongConstants.EObjId.WingsOfSalvation), Is.EqualTo(4)); checks++; }
                if (p.Crossed(DragonsongP5DeathOfTheHeavensState.CleansesEndAt + .5f))
                { Assert.That(props, Is.Empty); checks++; }
                if (p.Crossed(45.2f))
                {
                    var remaining = p.World.Children.OfType<SimEnemy>().Where(e => e.IsActive).Select(e => e.BNpcBaseId);
                    Assert.That(remaining, Does.Not.Contain(DragonsongConstants.BNpcBaseId.SerCharibert));
                    Assert.That(remaining, Does.Not.Contain(DragonsongConstants.BNpcBaseId.SerNoudenet));
                    Assert.That(remaining, Does.Not.Contain(DragonsongConstants.BNpcBaseId.Vidofnir));
                    checks++;
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(3));
    }

    [TestCase(AnoMech.Core.Game.Party.PartyRole.PhysRangedDps)]
    [TestCase(AnoMech.Core.Game.Party.PartyRole.CasterDps)]
    public void StrengthSpreadDepartsWhenTheLancesAppear(AnoMech.Core.Game.Party.PartyRole role)
    {
        var cue = DragonsongP2StrengthOfTheWardScenario.IntroLead + DragonsongP2StrengthOfTheWardState.KnightsLandAt;
        System.Numerics.Vector3? start = null;
        var observed = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP2StrengthOfTheWardScenario), 0, 63, new()
        {
            PlayerRole = role, StopAt = cue + 2f,
            Probe = p =>
            {
                var member = p.World.Party.Get(role)!;
                if (p.Crossed(cue - .2f)) start = member.Position;
                if (!p.Crossed(cue + 1.25f)) return;
                observed = true;
                Assert.That(start.HasValue, Is.True);
                Assert.That(System.Numerics.Vector3.Distance(member.Position, start!.Value), Is.GreaterThan(3f));
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(observed, Is.True);
    }

    [TestCase(197, AnoMech.Core.Game.Party.PartyRole.MainTank)]
    [TestCase(212, AnoMech.Core.Game.Party.PartyRole.CasterDps)]
    public void DeathOfTheHeavensClearsTheMarkedSeatsAfterKnockback(int mask, AnoMech.Core.Game.Party.PartyRole local)
    {
        var roles = Enum.GetValues<AnoMech.Core.Game.Party.PartyRole>();
        var marked = roles.Where(r => (mask & (1 << (int)r)) != 0).ToArray();
        var observed = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP5DeathOfTheHeavensScenario), 0, mask, new()
        {
            PlayerRole = local, StopAt = 44.5f,
            Overrides = o => ((DragonsongP5DeathOfTheHeavensStateOverrides)o).Dooms = marked,
            Probe = p =>
            {
                if (p.Crossed(32f)) Assert.That(marked.All(r => p.World.Party.Get(r)!.HasStatus(DragonsongConstants.StatusId.Doom)), Is.True);
                if (!p.Crossed(43.4f)) return;
                observed = true;
                Assert.That(roles.All(r => p.World.Party.Get(r) is { } member && member.IsAlive() && !member.HasStatus(DragonsongConstants.StatusId.Doom)), Is.True);
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(observed, Is.True);
    }

    [Test]
    public void ConvictionKnightRetainsItsRealModel()
    {
        var checkedModel = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP2StrengthOfTheWardScenario), 0, 2026, new()
        {
            Probe = p =>
            {
                if (!p.Crossed(42 + DragonsongP2StrengthOfTheWardScenario.IntroLead)) return;
                var actor = p.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == DragonsongConstants.BNpcBaseId.SerHermenost);
                Assert.That(actor.SpawnConfig.Visibility, Is.EqualTo(SpawnVisibility.HiddenUntilShown));
                checkedModel = true;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checkedModel, Is.True);
    }

    [Test]
    public void DiveFromGraceDrakesStayOffstageDuringTowerCastsAndLandAtResolution()
    {
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(AnoMech.Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceScenario), 0, 2026, new()
        {
            StopAt = AnoMech.Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceState.FourTowersAt + 1f,
            Probe = p =>
            {
                var drakes = p.World.Children.OfType<SimEnemy>()
                    .Where(e => e.IsActive && e.BNpcBaseId == DragonsongConstants.BNpcBaseId.NidhoggDrake).ToArray();
                if (p.Crossed(AnoMech.Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceState.TowersAt[0] - 1.2f))
                {
                    Assert.That(drakes.All(d => d.Position.Y <= -900f && !d.InEnemyList), Is.True);
                    checks++;
                }
                if (p.Crossed(AnoMech.Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceState.TowersAt[0] + 0.1f))
                {
                    Assert.That(drakes.Count(d => MathF.Abs(d.Position.Y) < 1f && d.InEnemyList), Is.EqualTo(3));
                    checks++;
                }
                if (p.Crossed(AnoMech.Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceState.FourTowersAt - 2.0f))
                {
                    Assert.That(drakes.All(d => d.Position.Y <= -900f && !d.InEnemyList), Is.True);
                    checks++;
                }
                if (p.Crossed(AnoMech.Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceState.FourTowersAt + 0.1f))
                {
                    Assert.That(drakes.Count(d => MathF.Abs(d.Position.Y) < 1f && d.InEnemyList), Is.EqualTo(4));
                    checks++;
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(4));
    }

    [Test]
    public void DragonKingRevealsAtPhaseStartWithoutLongInvisibleLeadInTimeline()
    {
        var run = ScenarioRun.Execute(typeof(AnoMech.Scenarios.Dragonsong.P7DragonKing.DragonsongP7Scenario), 0, 2026, new()
        {
            StopAt = 2f,
            Probe = p =>
            {
                var fake = (FakeBattleCharas)AnoMech.Core.Native.Interfaces.Natives.BattleCharas;
                foreach (var actor in p.World.Children.OfType<SimEnemy>())
                    if (actor.Proxy is { } proxy && fake.ActorAt(proxy.Slot) is { } native)
                    { native.HasDrawObject = true; native.IsModelReady = true; }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        var rows = ((FakeBattleCharas)AnoMech.Core.Native.Interfaces.Natives.BattleCharas).Timeline.Rows;
        Assert.That(rows.Any(r => r["kind"] == "ac" && r["id"] == "0x197" && r["p"].StartsWith("0x11D1")), Is.False);
        Assert.That(rows.Any(r => r["kind"] == "ac" && r["id"] == "0x24"), Is.True);
    }
}
