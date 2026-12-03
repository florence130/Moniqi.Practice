using System.Globalization;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrThordanMotionTests
{
    [Test]
    public void TheSameBossMovesToTheGazeEdgeThenReturnsNorthAndWalksInBeforeBroadSwing()
    {
        using var f = new Fixture(); f.Advance(106);
        var source = f.Scenario.Encounter.SourceSanctityThordanPosition!.Value;
        Assert.That(f.Boss.Position, Is.EqualTo(new Vector3(source.X, 0, source.Y)));
        Assert.That(f.Boss.Position.Length(), Is.EqualTo(25).Within(.01));
        var gaze = f.Fake.Timeline.Rows.Single(row => row["kind"] == "cast" && row["id"] == "25552");
        Assert.That(gaze["target"], Is.EqualTo(f.Boss.EntityId.ToString("X8")));
        f.Advance(118);
        var gazeVisual = f.Fake.BattleCharas.ActionEffects.Single(packet => packet.Effect.ActionId == 25552);
        Assert.That(gazeVisual.Effect.AnimationTarget!.Value.ObjectId, Is.EqualTo(f.Boss.EntityId));
        Assert.That(gazeVisual.Effect.Targets!.Select(target => target.Id.ObjectId), Is.EqualTo(new[] { f.Boss.EntityId }));
        var departure = f.Fake.BattleCharas.ActionEffects.Single(packet => packet.Effect.ActionId == 25540);
        Assert.That(departure.Source, Is.EqualTo(f.Boss.EntityId));
        Assert.That(departure.Effect.Position, Is.EqualTo(DsrZone.Instance.Origin + new Vector3(source.X, 0, source.Y)));
        f.Advance(152);
        Assert.That(f.Boss.Position, Is.EqualTo(new Vector3(0, 0, -19)));
        Assert.That(f.Fake.BattleCharas.ActionEffects.Single(packet => packet.Effect.ActionId == 25532).Source,
            Is.EqualTo(f.Boss.EntityId));
        f.Advance(175);
        Assert.That(f.Boss.Position, Is.EqualTo(new Vector3(0, 0, -9)));
        var rows = f.Fake.Timeline.Rows.ToList();
        var walk = rows.Single(row => row["kind"] == "ability" && row["id"] == "25535");
        Assert.That(walk["actor"], Is.EqualTo(f.Boss.EntityId.ToString("X8")));
        Assert.That(float.Parse(walk["z"], CultureInfo.InvariantCulture), Is.EqualTo(91).Within(.01));
        var cast = rows.First(row => row["kind"] == "cast" && row["id"] is "25536" or "25537");
        Assert.That(rows.IndexOf(walk), Is.LessThan(rows.IndexOf(cast)));
        Assert.That(f.Fake.BattleCharas.ActionEffects.Single(packet => packet.Effect.ActionId == 25535).Effect.Targets, Is.Empty);
    }

    [Test]
    public void LeavingBeforeTheGazeMovementDoesNotSendAnOldBossDepartureLater()
    {
        using var f = new Fixture(); f.Advance(100); f.Game.Leave();
        for (var i = 0; i < 2000; ++i) f.Frame();
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(packet => packet.Effect.ActionId is 25540 or 25535), Is.False);
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal readonly DsrScenario Scenario;
        internal SimEnemy Boss => Game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x313C);
        internal Fixture()
        {
            Fake.BattleCharas.Player.ClassJob = 24;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
            Scenario = new(DsrStart.P2Thordan, () => true, profileSet: DsrProfileSet.PinnedDevelopment);
            Fake.Timeline.Clock = () => Scenario.Encounter?.Time ?? 0;
            Game.StartScenario(new(Scenario, new LocalPartyProvider(), null, 0, 19)); Frame();
            foreach (var npc in Game.World.Party.AllMembers().OfType<SimPartyNpc>()) npc.AiEnabled = false;
        }
        internal void Advance(float at)
        {
            var budget = 9000;
            while (Scenario.Encounter.Time < at) { Assert.That(budget--, Is.Positive); Frame(); }
        }
        internal void Frame()
        {
            foreach (var actor in Game.World.Children.OfType<SimEnemy>())
                if (Fake.BattleCharas.Find(actor.EntityId) is { } native && actor.BNpcBaseId != 0x233C) native.IsModelReady = true;
            Fake.Frame(.025f, Game.Tick);
        }
        public void Dispose() => Game.Dispose();
    }
}
