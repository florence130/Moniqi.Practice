using System.Globalization;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrBossAutoAttackTests
{
    [Test]
    public void SourceP2PlanKeepsReferenceIntervalsRelativeToTheMatchingMechanicCasts()
    {
        var encounter = new DsrEncounter(19, sourcePureHeart: true);
        encounter.SelectPhase(Phase.P2Thordan);
        var plan = DsrBossAutoAttackScene.Plan(encounter);
        Assert.That(plan.Select(node => node.At), Is.EqualTo(new[] { 3.23f, 6.35f, 73.56f }).Within(.001));
        Assert.That(plan.All(node => node.ActorKey == "BossP2" && node.ActionId == 25531), Is.True);
        encounter.SelectPhase(Phase.P1Knights);
        Assert.That(DsrBossAutoAttackScene.Plan(encounter), Is.Empty);
    }

    [Test]
    public void ThreeSourceP2AttacksUseTheVisibleBossAndItsTargetWithoutDamageOrCastPackets()
    {
        using var f = new Fixture(true); f.Advance(75);
        var packets = f.Fake.BattleCharas.ActionEffects.Where(packet => packet.Effect.ActionId == 25531).ToArray();
        Assert.That(packets, Has.Length.EqualTo(3));
        Assert.That(packets.All(packet => packet.Source == f.Boss.EntityId), Is.True);
        var rows = f.Fake.Timeline.Rows.Where(row => row["kind"] == "ability" && row["id"] == "25531").ToArray();
        Assert.That(rows.Select(row => float.Parse(row["t"], CultureInfo.InvariantCulture)),
            Is.EqualTo(new[] { 3.23f, 6.35f, 73.56f }).Within(.026));
        foreach (var packet in packets)
        {
            Assert.That(packet.Effect.AnimationTarget, Is.Not.Null);
            Assert.That(packet.Effect.Targets, Has.Count.EqualTo(1));
            Assert.That(packet.Effect.Targets![0].Id, Is.EqualTo(packet.Effect.AnimationTarget!.Value));
            Assert.That(packet.Effect.Targets[0].Effects!.All(entry => entry.Type == 0x1B), Is.True);
            Assert.That(packet.Effect.AnimationTarget.Value.ObjectId, Is.Not.EqualTo(f.Boss.EntityId));
        }
        Assert.That(f.Fake.Timeline.Rows.Any(row => row["kind"] == "cast" && row["id"] == "25531"), Is.False);
        Assert.That(f.Scenario.Encounter.CoverageGaps, Does.Contain(DsrBossAutoAttackScene.CoverageGap));
    }

    [Test]
    public void LegacyP2DoesNotGainSourceAutoAttackNodes()
    {
        using var f = new Fixture(false); f.Advance(10);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(packet => packet.Effect.ActionId == 25531), Is.False);
    }

    [Test]
    public void AnExistingMechanicCastSuppressesDueAutosWithoutCancellingOrReplayingThem()
    {
        using var f = new Fixture(true); f.Advance(2.9f);
        f.Boss.Cast(new EnemyAction(25544) { Cast = new() { CastSecondsOverride = 4 } }, f.Boss);
        f.Advance(6.5f);
        Assert.That(f.Boss.IsCasting, Is.True);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(packet => packet.Effect.ActionId == 25531), Is.False);
        f.Advance(7.5f);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(packet => packet.Effect.ActionId == 25531), Is.False);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count(packet => packet.Effect.ActionId == 25544), Is.EqualTo(1));
    }

    [Test]
    public void AnUnreadyVisibleBossMissesItsOriginalNodeWithoutBorrowingAHelperOrLateReplay()
    {
        using var f = new Fixture(true);
        f.Fake.BattleCharas.Find(f.Boss.EntityId)!.IsModelReady = false;
        f.Advance(4);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(packet => packet.Effect.ActionId == 25531), Is.False);
        f.Fake.BattleCharas.Find(f.Boss.EntityId)!.IsModelReady = true;
        f.Advance(7);
        var packet = f.Fake.BattleCharas.ActionEffects.Single(packet => packet.Effect.ActionId == 25531);
        Assert.That(packet.Source, Is.EqualTo(f.Boss.EntityId));
    }

    [Test]
    public void JumpingToP1ClearsTheRemainingP2AutoNodes()
    {
        using var f = new Fixture(true); f.Advance(7);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count(packet => packet.Effect.ActionId == 25531), Is.EqualTo(2));
        f.Game.StartScenario(new(new DsrScenario(DsrStart.P1Knights, () => true, profileSet: DsrProfileSet.PinnedDevelopment),
            new LocalPartyProvider(), null, 0, 19));
        for (var i = 0; i < 3000; ++i) f.Frame();
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count(packet => packet.Effect.ActionId == 25531), Is.EqualTo(2));
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal readonly DsrScenario Scenario;
        internal SimEnemy Boss => Game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x313C);
        internal Fixture(bool source)
        {
            Fake.BattleCharas.Player.ClassJob = 24;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
            Scenario = new(DsrStart.P2Thordan, () => true,
                profileSet: source ? DsrProfileSet.PinnedDevelopment : DsrProfileSet.Independent);
            Fake.Timeline.Clock = () => Scenario.Encounter?.Time ?? 0;
            Game.StartScenario(new(Scenario, new LocalPartyProvider(), null, 0, 19)); Frame();
            Fake.BattleCharas.Find(Boss.EntityId)!.IsModelReady = true;
            foreach (var npc in Game.World.Party.AllMembers().OfType<SimPartyNpc>()) npc.AiEnabled = false;
        }
        internal void Advance(float at)
        {
            var budget = 6000;
            while (Scenario.Encounter.Time < at) { Assert.That(budget--, Is.Positive); Frame(); }
        }
        internal void Frame() => Fake.Frame(.025f, Game.Tick);
        public void Dispose() => Game.Dispose();
    }
}
