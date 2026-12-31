using AnoMech.Core.Game.Party;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P2SanctityMeteors;
using AnoMech.Scenarios.Dragonsong.P2SanctityOfTheWard;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Tests.NegativeRun;

namespace AnoMech.Tests;

public class DragonsongP2SanctityMeteorsScenarioTests
{
    [TestCase(true, PartyRole.ShieldHealer, 2026)]
    [TestCase(true, PartyRole.OffTank, 2026)]
    [TestCase(true, PartyRole.ShieldHealer, 7)]
    [TestCase(true, PartyRole.OffTank, 37)]
    [TestCase(true, PartyRole.ShieldHealer, 907)]
    [TestCase(false, PartyRole.ShieldHealer, 2026)]
    public void WhiteBallsLeadToFourVisiblePairsBeforeAnyMarkedPairMoves(bool continuous, PartyRole second, int seed)
    {
        var meteors = new DragonsongP2SanctityMeteorsScenario();
        var duty = new DragonsongRun(continuous ? [new DragonsongP2SanctityOfTheWardScenario(), meteors] : [meteors]);
        duty.ConfigureTargets([
            new() { mechanic = "p2.meteor", seat = (int)PartyRole.MainTank, choice = "yes" },
            new() { mechanic = "p2.meteor", seat = (int)second, choice = "yes" }
        ]);
        float? start = null;
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongRun), 0, seed, new()
        {
            CreateScenario = () => duty, PlayerRole = PartyRole.MainTank, StopAt = continuous ? 42 : 15,
            Probe = p =>
            {
                if (duty.Current != meteors) return;
                start ??= continuous ? p.Time : 0;
                var before = p.Crossed(start.Value + 1.3f);
                var marked = p.Crossed(start.Value + 2f);
                var swapped = p.Crossed(start.Value + 5.4f);
                if (!before && !marked && !swapped) return;
                Assert.That(p.Member(PartyRole.MainTank)!.HasStatus(StatusId.Prey), Is.EqualTo(!before));
                var swap = swapped && second == PartyRole.ShieldHealer;
                int[] points = [0, swap ? 1 : 2, 3, swap ? 2 : 1];
                for (var i = 0; i < 4; i++)
                {
                    var support = p.Member((PartyRole)i)!.Position;
                    var dps = p.Member((PartyRole)(i + 4))!.Position;
                    var centre = Bearing(points[i] * 90, 9.5f);
                    Assert.That(Vector3.Distance((support + dps) / 2, centre), Is.LessThan(.25), $"Pair {i} at {p.Time}: {support} / {dps}");
                    var across = points[i] % 2 == 0 ? Vector3.UnitX : Vector3.UnitZ;
                    Assert.That(Vector3.Dot(support - dps, across), Is.GreaterThan(2));
                }
                checks++;
            },
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(3));
    }

    [Test]
    public void AManualTankKeepsItsPositionWhileTheOtherPairsLineUp()
    {
        var checkedLineup = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP2SanctityMeteorsScenario), 0, 2026, new()
        {
            PlayerRole = PartyRole.MainTank, StopAt = 2f,
            Takeovers = [new(0f, new(4, -8))],
            Probe = p =>
            {
                if (!p.Crossed(1.9f)) return;
                Assert.That(p.Member(PartyRole.MainTank)!.Position, Is.EqualTo(new Vector3(4, 0, -8)));
                Assert.That(p.Member(PartyRole.MainTank)!.MoveDestination, Is.Null);
                Assert.That(Vector3.Distance(p.Member(PartyRole.MeleeDpsA)!.Position, new(-1.25f, 0, -9.5f)), Is.LessThan(.1f));
                checkedLineup = true;
            }
        });
        Assert.That(run.Passed && checkedLineup, Is.True, run.ToString);
    }

    [TestCase(PartyRole.ShieldHealer, 90, 2026)]
    [TestCase(PartyRole.MainTank, 0, 37)]
    [TestCase(PartyRole.OffTank, 180, 907)]
    public void MarkedRegenHealerStaysInsideThroughFaithAndSoaksOppositeTower(PartyRole second, int bearing, int seed)
    {
        var duty = new DragonsongRun([new DragonsongP2SanctityMeteorsScenario()]);
        duty.ConfigureTargets([
            new() { mechanic = "p2.meteor", seat = (int)PartyRole.RegenHealer, choice = "yes" },
            new() { mechanic = "p2.meteor", seat = (int)second, choice = "yes" }
        ]);
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongRun), 0, seed, new()
        {
            CreateScenario = () => duty, PlayerRole = PartyRole.MeleeDpsA, StopAt = 26.85f,
            BeforeScenario = _ => Plugin.Game.GodMode = true,
            Configure = config => config.DragonsongRealDamage = false,
            Probe = p =>
            {
                var healer = p.Member(PartyRole.RegenHealer)!;
                if (p.Time is >= 13.35f and <= 26.69f)
                    Assert.That(p.World.IsOutsideArena(healer.Position), Is.False, $"H1 at {p.Time}s: {healer.Position}");
                if (p.Crossed(23f))
                {
                    Assert.That(healer.HasConfirmedKnockbackImmunity, Is.True);
                    checks++;
                }
                if (!p.Crossed(26.63f)) return;
                Assert.That(Vector3.Distance(healer.Position, Bearing(bearing, 18)), Is.LessThan(3));
                foreach (var tower in DragonsongP2SanctityMeteorsScenario.LastTowerSpots())
                    Assert.That(p.World.Party.ActiveMembers().Count(m => Vector3.Distance(m.Position, tower) <= 3), Is.EqualTo(1));
                checks++;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(2));
    }

    [TestCase(false, PartyRole.MeleeDpsA)]
    [TestCase(true, PartyRole.MeleeDpsA)]
    [TestCase(true, PartyRole.MeleeDpsB)]
    [TestCase(true, PartyRole.OffTank)]
    public void LongClockwiseRunKeepsTheOppositeCardinalForTheSeventhCometCarrier(bool numerical, PartyRole player)
    {
        var seed = Enumerable.Range(0, 5000).First(i =>
        {
            var state = new DragonsongP2SanctityMeteorsState(new AnoMech.Scenarios.Rng(i));
            return state.OuterTowers.Contains(330) && !state.OuterTowers.Contains(0) &&
                state.OuterTowers.Contains(210) && !state.OuterTowers.Contains(150) && !state.OuterTowers.Contains(180);
        });
        var duty = new AnoMech.Scenarios.Dragonsong.DragonsongRun([new DragonsongP2SanctityMeteorsScenario()]);
        duty.ConfigureTargets([
            new() { mechanic = "p2.meteor", seat = (int)PartyRole.MeleeDpsA, choice = "yes" },
            new() { mechanic = "p2.meteor", seat = (int)PartyRole.MeleeDpsB, choice = "yes" }
        ]);
        var checks = 0;
        var run = ScenarioRun.Execute(duty.GetType(), 0, seed, new()
        {
            CreateScenario = () => duty, PlayerRole = player, StopAt = 26.85f,
            Configure = config => config.DragonsongRealDamage = numerical,
            Probe = p =>
            {
                if (numerical)
                {
                    p.World.PrepareEnemyDamageAbsorption = (_, _) => new(0, () => true, _ => true, _ => { }, _ => { });
                    var fight = DragonsongFight.Of(p.World)!;
                    fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
                    if (p.Crossed(22.25f))
                    {
                        var plan = fight.RoomPlan(p.World);
                        foreach (var (role, actor) in p.World.Party.FilledSlots())
                            if (plan.ShouldResist(role)) actor.RegisterKnockbackImmunity(plan, () => p.Time < 25f);
                    }
                }
                if (p.Crossed(13.3f))
                {
                    Assert.That(Vector3.Distance(p.Member(PartyRole.MeleeDpsA)!.Position, Bearing(330, 18)), Is.LessThan(3));
                    Assert.That(Vector3.Distance(p.Member(PartyRole.MeleeDpsB)!.Position, Bearing(210, 18)), Is.LessThan(3));
                    checks++;
                }
                if (!p.Crossed(26.63f)) return;
                Assert.That(Vector3.Distance(p.Member(PartyRole.MeleeDpsA)!.Position, Bearing(180, 18)), Is.LessThan(3));
                Assert.That(Vector3.Distance(p.Member(PartyRole.MeleeDpsB)!.Position, Bearing(0, 18)), Is.LessThan(3));
                foreach (var spot in Enumerable.Range(0, 8).Select(i => Bearing(i * 45, 18)))
                    Assert.That(p.World.Party.AllMembers().Count(m => Vector3.Distance(m.Position, spot) < 3), Is.EqualTo(1));
                checks++;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(2));
    }

    [TestCase(0)] [TestCase(90)] [TestCase(180)] [TestCase(270)]
    public void CardinalStormShareKeepsTheBaitAndClearsIceWithObservedLocalTravel(int bearing)
    {
        var tower = Bearing(bearing, 20);
        var bait = DragonsongP2SanctityMeteorsMoguAi.StormShare(bearing, false, tower);
        var share = DragonsongP2SanctityMeteorsMoguAi.StormShare(bearing, true, tower);
        Assert.That(bait.Length(), Is.EqualTo(11.5f).Within(.01));
        Assert.That(share.Length() + .5f, Is.LessThan(15));
        Assert.That(Vector3.Distance(share, bait), Is.LessThan(7));
        foreach (var fire in new[] { 45, 135, 225, 315 })
            Assert.That(Vector3.Distance(share, Bearing(fire, 12)), Is.GreaterThan(7.5));
        var atIce = share + Vector3.Normalize(tower - share) * 4.6f;
        Assert.That(Vector3.Distance(atIce, bait), Is.GreaterThan(7));
        Assert.That(DragonsongP2SanctityMeteorsMoguAi.StormShare(bearing, true, Bearing(bearing + 30, 20)), Is.EqualTo(bait));
        Assert.That(DragonsongP2SanctityMeteorsMoguAi.StormShare(bearing, true, Vector3.Zero), Is.EqualTo(bait));
    }

    [TestCase(1f, false)]
    [TestCase(16.5f, false)]
    [TestCase(24.5f, false)]
    [TestCase(1f, true)]
    [TestCase(16.5f, true)]
    [TestCase(24.5f, true)]
    public void RestartAndLeaveRetireAllOriginalComets(float at, bool leave)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.PacketSpawnFrames = (10, 15);
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.GodMode = true;
        var scenario = new DragonsongP2SanctityMeteorsScenario();
        game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 2026));
        for (var frame = 0; frame < (int)(at * 60); frame++) fake.Frame(1f / 60f, game.Tick);
        var original = game.World.Children.OfType<SimEnemy>().Where(e => e.BNpcBaseId == BNpcBaseId.HolyComet).ToArray();
        Assert.That(original, Has.Length.EqualTo(14));
        if (leave) game.Leave(); else game.Reset();
        for (var frame = 0; frame < 120; frame++) fake.Frame(1f / 60f, game.Tick);
        Assert.That(original.All(e => !e.IsActive), Is.True);
        var emitted = fake.BattleCharas.ActionEffects.Count;
        for (var frame = 0; frame < 1800; frame++) fake.Frame(1f / 60f, game.Tick);
        Assert.That(fake.BattleCharas.ActionEffects.Count, Is.EqualTo(emitted), "Cancelled drops must not replay after teardown.");
        game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 37));
        for (var frame = 0; frame < 16 * 60; frame++) fake.Frame(1f / 60f, game.Tick);
        Assert.That(game.World.Children.OfType<SimEnemy>().Count(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.HolyComet), Is.EqualTo(14));
        Assert.That(fake.BattleCharas.ActionEffects.Skip(emitted).Count(e => e.Effect.ActionId == ActionId.HolyCometAoe), Is.EqualTo(2));
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void AHumanReceivesTheSixteenYalmPushUnlessImmune(bool protectedPractice, bool immune)
    {
        var checkedPush = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP2SanctityMeteorsScenario), 0, 2026, new()
        {
            PlayerRole = PartyRole.CasterDps,
            BeforeScenario = _ => Plugin.Game.GodMode = protectedPractice,
            Takeovers = [new(23.4f, new(0, -2))],
            StopAt = 26f,
            Probe = p =>
            {
                var player = p.Member(PartyRole.CasterDps)!;
                if (immune && p.Crossed(23f)) player.RegisterKnockbackImmunity(this, () => true);
                if (!p.Crossed(25.5f)) return;
                Assert.That(player.HasConfirmedKnockbackImmunity, Is.EqualTo(immune));
                Assert.That(Vector3.Distance(player.Position, new(0, 0, immune ? -2 : -18)), Is.LessThan(.05f));
                checkedPush = true;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checkedPush, Is.True);
    }

    [TestCase(2026)]
    [TestCase(37)]
    [TestCase(907)]
    public void ProtectedPartyStillSoaksAllEightFinalTowers(int seed)
    {
        var checkedTowers = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP2SanctityMeteorsScenario), 0, seed, new()
        {
            BeforeScenario = _ => Plugin.Game.GodMode = true,
            Probe = p =>
            {
                if (!p.Crossed(DragonsongP2SanctityMeteorsState.LastTowersAt - .05f)) return;
                foreach (var tower in DragonsongP2SanctityMeteorsScenario.LastTowerSpots())
                    Assert.That(p.World.Party.ActiveMembers().Count(m => Vector3.Distance(m.Position, tower) <= 3), Is.EqualTo(1), tower.ToString());
                checkedTowers = true;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checkedTowers, Is.True);
    }

    [TestCase(2026)]
    [TestCase(37)]
    [TestCase(907)]
    [TestCase(17)]
    [TestCase(98)]
    [TestCase(109)]
    [TestCase(288)]
    public void EveryCometUsesItsOwnModelAndTheLivePreyPosition(int seed)
    {
        var checkedEffects = 0;
        var sources = new HashSet<uint>();
        var run = ScenarioRun.Execute(typeof(DragonsongP2SanctityMeteorsScenario), 0, seed, new()
        {
            Probe = p =>
            {
                var fake = (FakeBattleCharas)Natives.BattleCharas;
                var hits = fake.ActionEffects.Where(x => x.Effect.ActionId == ActionId.HolyCometAoe).ToArray();
                foreach (var hit in hits.Skip(checkedEffects))
                {
                    var actor = p.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.EntityId == hit.Source);
                    Assert.That(actor.BNpcBaseId, Is.EqualTo(BNpcBaseId.HolyComet));
                    Assert.That(actor.SpawnConfig.Engaged, Is.False);
                    Assert.That(actor.Targetable, Is.False);
                    Assert.That(actor.EnemyListMode, Is.EqualTo(EnemyListMode.Never));
                    Assert.That(sources.Add(hit.Source), Is.True, "Each drop must retain its own actor.");
                    var prey = p.World.Party.ActiveMembers().Where(m => m.HasStatus(StatusId.Prey));
                    Assert.That(prey.Any(m => System.Numerics.Vector3.Distance(m.Position, actor.Position) < .2f), Is.True);
                    Assert.That(hit.Effect.Position, Is.EqualTo(p.World.Coordinates.ToGlobal(actor.Position)));
                    Assert.That(hit.Effect.Targets!.Any(t => t.Id == actor.GameObjectId), Is.True, "The model's self-target must reach the native response.");
                }
                checkedEffects = hits.Length;
                if (p.Crossed(1f)) Assert.That(p.World.Children.OfType<SimEnemy>()
                    .Count(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.HolyComet && e.Position.Y < -100), Is.EqualTo(14));
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checkedEffects, Is.EqualTo(14));
        Assert.That(((FakeBattleCharas)Natives.BattleCharas).Live, Is.Zero, "Run teardown retires every comet.");
    }

    // Staying on the storm spot: the ice zone forms there, and the tower that player owned stays empty.
    [Test]
    public void StayingOnTheStormSpotDiesToIceThenTheEmptyTowerWipes()
        => Negative<DragonsongP2SanctityMeteorsScenario>(PartyRole.CasterDps)
            .FreezeAt(9.0f)
            .ShouldDieOfStatus(StatusId.Frostbite, PartyRole.CasterDps)
            .ShouldKill(ActionId.EternalConviction, AllBut(PartyRole.CasterDps));
}
