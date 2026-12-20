using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P1PureOfHeart;
using AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard;
using AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;
using AnoMech.Scenarios.Dragonsong.P45Rescue;
using AnoMech.Scenarios.Dragonsong.P5WrathOfTheHeavens;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongReportedRegressionTests
{
    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game;
        internal readonly IScenario Scenario;
        internal readonly List<string> Failures = [];

        internal Fixture(IScenario scenario, bool protect = true)
        {
            Game = new Game { GodMode = protect };
            Scenario = scenario;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
            Game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 2026));
            Game.World.Failed += (reason, _) => Failures.Add(reason);
            Step(0.05f);
        }

        internal void Step(float seconds)
        {
            for (var left = seconds; left > .0001f; left -= .05f) Fake.Frame(MathF.Min(.05f, left), Game.Tick);
        }
        internal SimEnemy Spear => Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.SpearOfTheFury);
        public void Dispose() => Game.Dispose();
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PrisonPullsTheLocalPlayerAndDoesNotKillMembersInsideTheCircle(bool rescue)
    {
        using var f = new Fixture(rescue ? new DragonsongP45RescueScenario() : new DragonsongP1PureOfHeartScenario(), protect: false);
        f.Game.Player!.SetPosition(new Vector3(8, 0, 0));
        f.Step(6);
        Assert.That(Vector3.Distance(f.Game.Player.Position, DragonsongP1PureOfHeartState.PrisonCenter), Is.LessThan(3));
        Assert.That(f.Game.World.Party.AllMembers().All(m => !m.Dead), Is.True);
        Assert.That(f.Failures, Is.Empty);
        var prison = f.Fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == ActionId.PlanarPrison);
        Assert.That(prison.Effect.Targets!.SelectMany(t => t.Effects ?? []).Any(entry => entry.Type == 0x22), Is.True);
        Assert.That(f.Fake.Timeline.Rows.Any(row => row["kind"] == "ac" && row["id"] == "0xF1"), Is.False);
    }

    [Test]
    public void AnUnkilledSpearSurvivesTheOldTimestampAndItsActualPierceReleaseFails()
    {
        using var f = new Fixture(new DragonsongP45RescueScenario());
        f.Step(52.5f);
        Assert.That(f.Spear.Dead, Is.False);
        Assert.That(f.Spear.Health, Is.EqualTo(f.Spear.MaxHealth));
        Assert.That(f.Scenario.CanComplete, Is.False);
        f.Step(4);
        Assert.That(f.Failures.Any(reason => reason.StartsWith("Pierce:")), Is.True);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == ActionId.HaurchefantRelief), Is.False);
    }

    [TestCase(42f)]
    [TestCase(49f)]
    public void PartyDamageKillsTheSpearAndAnchorsReliefAndCompletionToThatKill(float killAt)
    {
        using var f = new Fixture(new DragonsongP45RescueScenario());
        f.Step(killAt);
        Assert.That(f.Spear.ApplyDamage(f.Spear.Health, 7, source: f.Game.Player), Is.GreaterThan(0));
        f.Step(.5f);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == ActionId.HaurchefantRelief), Is.True);
        Assert.That(f.Scenario.CanComplete, Is.False);
        var shockwaves = f.Fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == ActionId.Shockwave);
        f.Step(13);
        Assert.That(f.Scenario.CanComplete, Is.True);
        Assert.That(f.Failures.Any(reason => reason.StartsWith("Pierce:")), Is.False);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == ActionId.Pierce), Is.False);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == ActionId.Shockwave), Is.EqualTo(shockwaves));
    }

    [TestCase(42f)]
    [TestCase(49f)]
    public void NaturalRescueHandoffUsesTheActualKillClockWithoutAnotherQuietTime(float killAt)
    {
        var run = new DragonsongRun([new DragonsongP45RescueScenario(), new DragonsongP5WrathOfTheHeavensScenario()]);
        using var f = new Fixture(run);
        f.Step(killAt);
        Assert.That(f.Spear.ApplyDamage(f.Spear.Health, 7, source: f.Game.Player), Is.GreaterThan(0));
        f.Step(12.95f);
        Assert.That(run.Current, Is.TypeOf<DragonsongP45RescueScenario>());
        f.Step(.25f);
        Assert.That(run.Current, Is.TypeOf<DragonsongP5WrathOfTheHeavensScenario>());
        Assert.That(f.Game.Player, Is.SameAs(f.Game.World.Party.Player));
    }

    [Test]
    public void ALateKillAfterPierceCannotTurnFailureIntoARescue()
    {
        using var f = new Fixture(new DragonsongP45RescueScenario());
        f.Step(56);
        Assert.That(f.Failures.Any(reason => reason.StartsWith("Pierce:")), Is.True);
        Assert.That(f.Spear.ApplyDamage(f.Spear.Health, 7, source: f.Game.Player), Is.GreaterThan(0));
        f.Step(15);
        Assert.That(f.Scenario.CanComplete, Is.False);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == ActionId.HaurchefantRelief), Is.False);
    }

    [Test]
    public void RescueStrategyBringsThePartyIntoSpearMeleeRangeAfterTheLastPuddle()
    {
        var checkedPositions = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP45RescueScenario), 0, 2026, new()
        {
            StopAt = 44,
            Probe = p =>
            {
                if (!p.Crossed(43.5f)) return;
                checkedPositions = true;
                Assert.That(p.World.Party.AllMembers().All(member => Vector3.Distance(member.Position, new Vector3(1, 0, 0)) < 3), Is.True);
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checkedPositions, Is.True);
    }

    [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)]
    [TestCase(4)] [TestCase(5)] [TestCase(6)] [TestCase(7)]
    public void NumericalRescueWaitingPositionKeepsMeleeRangeWithoutStealingConesOrEnteringPuddles(int playerSeat)
    {
        var checkedWaiting = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP45RescueScenario), 0, 2026 + playerSeat, new()
        {
            StopAt = 40.1f, PlayerRole = (PartyRole)playerSeat,
            Configure = config => config.DragonsongRealDamage = true,
            Probe = p =>
            {
                // This fixture isolates party movement; rescue healing is exercised separately with the source model.
                foreach (var ally in p.World.Children.OfType<SimEnemy>().Where(e => e.BNpcBaseId == BNpcBaseId.Haurchefant && e.IsActive && !e.Dead))
                    ally.ApplyHealing(ally.MaxHealth - ally.Health);
                if (!p.Crossed(15f)) return;
                checkedWaiting = true;
                var tank = p.World.Party.Get(PartyRole.MainTank)!;
                Assert.That(Vector3.Distance(tank.Position, DragonsongP1PureOfHeartState.Charibert), Is.InRange(3.1f, 3.9f));
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checkedWaiting, Is.True);
    }

    [Test]
    public void NumericalRescueCannotSendTanksBackToCharibertAfterTheSpearGather()
    {
        using var f = new Fixture(new DragonsongP45RescueScenario());
        // This fixture runs no strategy: after the prison (which pulls everyone in, protected or not)
        // releases, place the party where the gather leaves it, at its start spots around the spear.
        var start = f.Game.World.Party.AllMembers().ToDictionary(m => m, m => m.Position);
        f.Step(DragonsongP1PureOfHeartState.ReleaseAt + .5f);
        foreach (var (member, at) in start) member.TeleportTo(new Placement(at, member.Rotation));
        f.Step(45 - DragonsongP1PureOfHeartState.ReleaseAt - .5f);
        foreach (var member in f.Game.World.Party.AllMembers().OfType<SimPartyNpc>())
        {
            Assert.That(Vector3.Distance(member.Position, f.Spear.Position), Is.LessThanOrEqualTo(3 + member.HitboxRadius + f.Spear.HitboxRadius), member.Role.ToString());
            Assert.That(member.MoveDestination == null || Vector3.Distance(member.MoveDestination.Value, new Vector3(-1, 0, 0)) < .5f, Is.True, $"{member.Role}: {member.Position} -> {member.MoveDestination}");
        }
    }

    [Test]
    public void DeathOfTheHeavensHidesThordanThenRevealsTheSameActorAtHisEdgeCast()
    {
        using var f = new Fixture(new AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens.DragonsongP5DeathOfTheHeavensScenario());
        // Untargetable at 12.0 while his jump-out (4576) still plays; hidden once it has faded (8.96 + 4.6).
        f.Step(12.5f);
        var thordan = f.Game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == BNpcBaseId.KingThordanP5);
        var native = f.Fake.BattleCharas.ActorAt(thordan.Proxy!.Slot)!;
        Assert.That(thordan.Targetable, Is.False);
        Assert.That(f.Fake.Timeline.Rows.Any(row => row["kind"] == "ac" && row["actor"] == thordan.EntityId.ToString("X8") && row["id"] == "0x197" && row["p"] == "0x11E0"), Is.True);
        f.Step(1.5f);
        Assert.That(native.IsDrawObjectVisible, Is.False);
        native.HasDrawObject = true;
        native.IsModelReady = true;
        f.Step(8);
        Assert.That(native.IsDrawObjectVisible, Is.True);
        Assert.That(thordan.Casting.ActionId, Is.EqualTo(ActionId.LightningStorm));
        Assert.That(f.Game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == BNpcBaseId.KingThordanP5), Is.SameAs(thordan));
    }

    [Test]
    public void ThordansAutosSelectTheActualTankAsTheirNativeTarget()
    {
        using var f = new Fixture(new DragonsongP5WrathOfTheHeavensScenario());
        f.Step(21);
        var swings = f.Fake.BattleCharas.ActionEffects.Where(e => e.Effect.ActionId == 25531).ToArray();
        Assert.That(swings.Length, Is.GreaterThanOrEqualTo(2));
        foreach (var swing in swings)
        {
            Assert.That(swing.Effect.AnimationTarget, Is.EqualTo(f.Game.World.Party.Get(PartyRole.MainTank)!.GameObjectId));
            Assert.That(f.Fake.Timeline.Rows.Any(row => row["kind"] == "ac_target" && row["id"] == "0x32"
                && row["actor"] == swing.Source.ToString("X8")
                && row["target"] == f.Game.World.Party.Get(PartyRole.MainTank)!.EntityId.ToString("X8")), Is.True);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ThordansAutoCleavesPlayersInFrontOfTheBossOutToTenYalms(bool returning)
    {
        using var f = new Fixture(returning ? new DragonsongP5WrathOfTheHeavensScenario()
            : new DragonsongP2StrengthOfTheWardScenario { FromIntermission = true });
        var at = returning ? DragonsongAutoAttack.Times.P5Thordan[0] + DragonsongP5WrathOfTheHeavensScenario.IntroLead
                           : DragonsongAutoAttack.Times.P2Thordan[0];
        f.Step(at - .25f);
        var king = f.Game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId ==
            (returning ? BNpcBaseId.KingThordanP5 : BNpcBaseId.KingThordan));
        var party = f.Game.World.Party;
        var mt = party.Get(PartyRole.MainTank)!;
        var close = party.Get(PartyRole.RegenHealer)!;
        var edge = party.Get(PartyRole.ShieldHealer)!;
        var far = party.Get(PartyRole.OffTank)!;
        foreach (var actor in party.ActiveMembers()) actor.SetPosition(king.Position - Vector3.UnitX * 4);
        mt.SetPosition(king.Position + Vector3.UnitX * 5);
        close.SetPosition(king.Position + new Vector3(3.5f, 0, .3f));
        // A stationary second victim in the public exports was 5.47y away
        // and 40.35 degrees off-axis. The default 30-degree cone misses it.
        edge.SetPosition(king.Position + new Vector3(4.17f, 0, -3.54f));
        party.Get(PartyRole.MeleeDpsA)!.SetPosition(king.Position + new Vector3(2.8f, 0, 6.2f));
        far.SetPosition(king.Position + Vector3.UnitX * 11);
        party.Get(PartyRole.MeleeDpsB)!.SetPosition(king.Position + Vector3.UnitZ * 4);
        f.Step(.5f);
        var swing = f.Fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == DragonsongAutoAttack.Id.KingThordan);
        Assert.That(swing.Effect.AnimationTarget, Is.EqualTo(mt.GameObjectId));
        Assert.That(swing.Effect.Targets!.Select(t => t.Id), Is.EquivalentTo(new[] { mt.GameObjectId, close.GameObjectId, edge.GameObjectId }));
        Assert.That(swing.Effect.Targets!.All(t => t.Effects!.Any(e => e.Type == 3)), Is.True);
    }

    [Test]
    public void NidhoggAutoExtendsBeyondTheTankInAThreeYalmWideLine()
    {
        using var f = new Fixture(new DragonsongP3DiveFromGraceScenario());
        f.Step(DragonsongAutoAttack.Times.P3Nidhogg[0] - .25f);
        var boss = f.Game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.Nidhogg);
        var party = f.Game.World.Party;
        var tank = party.Get(PartyRole.MainTank)!;
        var clipped = party.Get(PartyRole.ShieldHealer)!;
        foreach (var actor in party.ActiveMembers()) actor.SetPosition(boss.Position - Vector3.UnitX * 4f);
        tank.SetPosition(boss.Position + Vector3.UnitX * 5f);
        clipped.SetPosition(boss.Position + new Vector3(14f, 0, 1.4f));
        party.Get(PartyRole.OffTank)!.SetPosition(boss.Position + new Vector3(12f, 0, -1.6f));
        f.Step(.5f);
        var swing = f.Fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == DragonsongAutoAttack.Id.Nidhogg);
        Assert.That(swing.Effect.AnimationTarget, Is.EqualTo(tank.GameObjectId));
        Assert.That(swing.Effect.Targets!.Select(t => t.Id), Is.EquivalentTo(new[] { tank.GameObjectId, clipped.GameObjectId }));
    }

    // User, 2026-11-13: P5 Thordan had no target and swung at empty space. Between swings the hold
    // keeps (re-sends) the main tank as his native target, so it is sent more often than he swings.
    [Test]
    public void ThordanHoldsHisTankBetweenSwings()
    {
        using var f = new Fixture(new DragonsongP5WrathOfTheHeavensScenario());
        f.Step(21);
        var thordan = f.Game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == BNpcBaseId.KingThordanP5);
        var tank = f.Game.World.Party.Get(PartyRole.MainTank)!.EntityId.ToString("X8");
        var swings = f.Fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 25531);
        var sent = f.Fake.Timeline.Rows.Count(row => row["kind"] == "ac_target" && row["id"] == "0x32"
            && row["actor"] == thordan.EntityId.ToString("X8") && row["target"] == tank);
        Assert.That(swings, Is.GreaterThanOrEqualTo(2));
        Assert.That(sent, Is.GreaterThanOrEqualTo(swings + 2));
    }

    // User, 2026-11-13: with invincibility on, the prison pulled nobody in. Protection blocks pushes,
    // not the pull that places everyone inside.
    [Test]
    public void ProtectedPartyIsStillPulledIntoThePrison()
    {
        using var f = new Fixture(new DragonsongP45RescueScenario(), protect: true);
        f.Step(6);
        foreach (var member in f.Game.World.Party.AllMembers())
            Assert.That(Vector3.Distance(DragonsongHelpers.Flat(member.Position), DragonsongP1PureOfHeartState.PrisonCenter),
                Is.LessThan(DragonsongP1PureOfHeartState.PrisonRadius), member.ToString());
    }

    [TestCase(2059708416)]
    [TestCase(2139149625)]
    [TestCase(841611327)] [TestCase(2028327117)]
    [TestCase(1044163479)] [TestCase(971836322)]
    [TestCase(2086753748)] [TestCase(932923675)]
    [TestCase(250002594)] [TestCase(888003247)]
    [TestCase(2007692264)] [TestCase(1100535335)]
    [TestCase(1609715562)] [TestCase(405776277)]
    [TestCase(975047652)]
    [TestCase(123111898)]
    public void P3BothTethersReachDistinctTanksBeforeSnapshotAndThePartySurvives(int seed)
    {
        var run = ScenarioRun.Execute(typeof(AnoMech.Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceScenario), 0, seed, new()
        {
            Probe = p =>
            {
                for (var at = 77; at <= 84; at++)
                    if (p.Crossed(at))
                    {
                        var links = p.World.Children.OfType<SimTether>().Where(t => t.IsActive && t.TetherId == TetherId.HolyShieldBash);
                        var tanks = new[] { PartyRole.MainTank, PartyRole.OffTank }.Select(role => p.World.Party.Get(role)!);
                        TestContext.Out.WriteLine($"t={at}: {string.Join("; ", links.Select(t => $"{t.A!.Position}->{(t.B as ISimPartyMember)?.Role}@{t.B!.Position}"))}; {string.Join("; ", tanks.Select(t => $"{(t as ISimPartyMember)!.Role}@{t.Position}->{t.MoveDestination}"))}");
                        if (at == 84)
                        {
                            var holders = links.Select(t => (t.B as ISimPartyMember)?.Role).ToArray();
                            Assert.That(holders, Is.EquivalentTo(new PartyRole?[] { PartyRole.MainTank, PartyRole.OffTank }));
                        }
                    }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
    }

    [TestCase(1764560972)] [TestCase(1909018553)]
    public void P3EarlierJumpAndStackKeepTheirExistingRayDodge(int seed)
    {
        var run = ScenarioRun.Execute(typeof(AnoMech.Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceScenario), 0, seed);
        Assert.That(run.Passed, Is.True, run.ToString);
    }

    [Test]
    public void AForcedSpearDeathCannotPretendThePartyRescuedHaurchefant()
    {
        using var f = new Fixture(new DragonsongP45RescueScenario());
        f.Step(42);
        f.Spear.Defeat();
        f.Step(24);
        Assert.That(f.Scenario.CanComplete, Is.False);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == ActionId.HaurchefantRelief), Is.False);
    }
}
