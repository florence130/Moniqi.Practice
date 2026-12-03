using System.Globalization;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrFirstCauterizeSourceTests
{
    [TestCase(1)] [TestCase(7)] [TestCase(19)]
    public void FirstDiveSnapsTheOwnedRuleActorAndUsesItForTheFullCastAndSingleRelease(int seed)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(.05f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var scenario = new DsrScenario(DsrStart.P6Dragons, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, seed)); Frame();
        var actor = game.World.Children.OfType<SimEnemy>().Single(a => a.BNpcBaseId == 0x3144);
        while (scenario.Encounter.Time < 61.3f) Frame();
        var dive = scenario.Encounter.Hazards.Single(h => h.ActionId == 27966 && !h.IsWildCharge);
        var ruleActor = scenario.Encounter.FindActor("NidhoggP6");
        Assert.That(dive.Resolve, Is.EqualTo(68.1f));
        Assert.That(dive.Origin.X, Is.EqualTo(-11).Or.EqualTo(11)); Assert.That(dive.Origin.Y, Is.EqualTo(-34));
        Assert.That(dive.Length, Is.EqualTo(80)); Assert.That(dive.HalfWidth, Is.EqualTo(11));
        Assert.That(ruleActor.Position.X, Is.EqualTo(dive.Origin.X)); Assert.That(ruleActor.Position.Y, Is.EqualTo(dive.Origin.Y));
        Assert.That(actor.Position.X, Is.EqualTo(dive.Origin.X)); Assert.That(actor.Position.Z, Is.EqualTo(dive.Origin.Y));
        Assert.That(actor.MoveDestination, Is.Null, "The source enters via the existing scene snap API, not a late6m/s walk.");
        Assert.That(actor.Targetable, Is.False, "The original targetability timeline is retained.");
        while (scenario.Encounter.Time < 63.4f) Frame();
        Assert.That(actor.Proxy!.IsCasting, Is.True); Assert.That(actor.Proxy.CastActionId, Is.EqualTo(27966));
        Assert.That(actor.Proxy.TotalCastTime, Is.GreaterThan(4.5f));
        Assert.That(dive.NativeCastAlreadyPresented, Is.True);
        while (scenario.Encounter.Time < 68.8f) Frame();
        var cast = fake.Timeline.Rows.Single(row => row["kind"] == "cast" && row["id"] == "27966");
        var release = fake.Timeline.Rows.Single(row => row["kind"] == "ability" && row["id"] == "27966");
        Assert.That(cast["actor"], Is.EqualTo(actor.EntityId.ToString("X8")));
        Assert.That(release["actor"], Is.EqualTo(cast["actor"]));
        var global = game.World.Coordinates.ToGlobal(new Vector3(dive.Origin.X, 0, dive.Origin.Y));
        foreach (var row in new[] { cast, release })
        {
            Assert.That(float.Parse(row["x"], CultureInfo.InvariantCulture), Is.EqualTo(global.X).Within(.01f));
            Assert.That(float.Parse(row["z"], CultureInfo.InvariantCulture), Is.EqualTo(global.Z).Within(.01f));
        }
        Assert.That(scenario.Encounter.Cues.Count(cue => cue.ActionId == 27966 && cue.Kind == "Resolve"), Is.EqualTo(1));
        Assert.That(game.World.Children.OfType<SimEnemy>().Count(a => a.BNpcBaseId == 0x3144), Is.EqualTo(1));
    }
}
