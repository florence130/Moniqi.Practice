using System.Globalization;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrDragonReturnStateTests
{
    [TestCase(16.9f, false, false)] [TestCase(17.1f, true, true)]
    [TestCase(58f, false, true)] [TestCase(79.7f, false, true)] [TestCase(79.9f, true, true)]
    [TestCase(82.9f, true, false)] [TestCase(84.2f, true, true)]
    [TestCase(161.1f, false, false)] [TestCase(162.4f, true, true)]
    public void BothDragonTargetabilityFollowsTheExistingEventsAndKnownLaterCast(float at, bool darkTargetable, bool lightTargetable)
    {
        var encounter = new Rules.DsrEncounter(7) { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false };
        encounter.SelectPhase(Rules.Phase.P6Dragons); encounter.SetPaused(false);
        while (encounter.Time < at) encounter.Advance(.05f);
        Assert.That(encounter.FindActor("NidhoggP6").Targetable, Is.EqualTo(darkTargetable));
        Assert.That(encounter.FindActor("HraesvelgrP6").Targetable, Is.EqualTo(lightTargetable));
    }

    [TestCase("NidhoggP6", 79.8f, -21f)] [TestCase("HraesvelgrP6", 115.1f, 21f)]
    public void LaterNormalCastRestoresTheKnownHomeStateWithoutInventingAnEarlierReturn(string key, float at, float homeX)
    {
        var encounter = new Rules.DsrEncounter(7) { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false };
        encounter.SelectPhase(Rules.Phase.P6Dragons); encounter.SetPaused(false);
        while (encounter.Time < at - .5f) encounter.Advance(.05f);
        var actor = encounter.FindActor(key); actor.Position = new(-30, -34); actor.Targetable = false;
        while (encounter.Time < at - .1f) encounter.Advance(.05f);
        Assert.That(actor.Targetable, Is.False); Assert.That(actor.Position.Y, Is.EqualTo(-34));
        while (encounter.Time < at + .1f) encounter.Advance(.05f);
        Assert.That(actor.Targetable, Is.True); Assert.That(actor.Position.X, Is.EqualTo(homeX)); Assert.That(actor.Position.Y, Is.Zero);
        Assert.That(encounter.Cues.Any(cue => cue.Kind == "ActorPlacement" && cue.ActorKey == key && Math.Abs(cue.At - at) < .1f), Is.True);
    }

    [TestCase(45.8f)] [TestCase(115.1f)]
    public void BothAkhAfahCastsAndTheirActualStacksUseTheirOwnedDragonsInTheSameGroup(float at)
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
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 7)); Frame();
        while (scenario.Encounter.Time < at - .5f) Frame();
        if (at > 100)
        {
            var stale = scenario.Encounter.FindActor("HraesvelgrP6"); stale.Position = new(-30, 0); stale.Targetable = false;
            Frame();
        }
        while (scenario.Encounter.Time < at + .3f) Frame();
        foreach (var (key, action, oid, x) in new[] { ("NidhoggP6", 27971, 0x3144u, -21f), ("HraesvelgrP6", 27969, 0x3145u, 21f) })
        {
            var actor = game.World.Children.OfType<SimEnemy>().Single(a => a.BNpcBaseId == oid);
            Assert.That(actor.Targetable, Is.True); Assert.That(actor.Position.X, Is.EqualTo(x)); Assert.That(actor.Position.Z, Is.Zero);
            Assert.That(actor.Proxy!.IsCasting, Is.True); Assert.That(actor.Proxy.CastActionId, Is.EqualTo(action));
            Assert.That(scenario.Encounter.CurrentCast(key).Group, Is.EqualTo("P6AkhAfah"));
            var cast = fake.Timeline.Rows.Last(row => row["kind"] == "cast" && row["id"] == action.ToString());
            Assert.That(cast["actor"], Is.EqualTo(actor.EntityId.ToString("X8")));
            var global = game.World.Coordinates.ToGlobal(new Vector3(x, 0, 0));
            Assert.That(float.Parse(cast["x"], CultureInfo.InvariantCulture), Is.EqualTo(global.X).Within(.01f));
            Assert.That(float.Parse(cast["z"], CultureInfo.InvariantCulture), Is.EqualTo(global.Z).Within(.01f));
        }
        while (scenario.Encounter.Time < at + 9) Frame();
        foreach (var (action, oid) in new[] { (27972, 0x3144u), (27970, 0x3145u) })
        {
            var actor = game.World.Children.OfType<SimEnemy>().Single(a => a.BNpcBaseId == oid);
            var release = fake.Timeline.Rows.Last(row => row["kind"] == "ability" && row["id"] == action.ToString());
            Assert.That(release["actor"], Is.EqualTo(actor.EntityId.ToString("X8")));
        }
    }
}
