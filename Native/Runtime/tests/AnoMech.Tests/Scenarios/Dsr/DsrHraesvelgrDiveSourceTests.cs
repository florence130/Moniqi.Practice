using System.Globalization;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrHraesvelgrDiveSourceTests
{
    [TestCase(false)] [TestCase(true)]
    public void WrothDiveUsesTheOwnedHraesvelgrEntranceAndOriginalCastWindowOrCancelsOnJump(bool jump)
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
        var light = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x3145);
        var dark = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x3144);
        while (scenario.Encounter.Time < 87.5f) Frame();
        var line = scenario.Encounter.Hazards.Single(h => h.ActionId == 27967 && !h.IsWildCharge);
        Assert.That(line.Resolve, Is.EqualTo(93.2f)); Assert.That(line.Origin.X, Is.EqualTo(-30)); Assert.That(line.Origin.Y, Is.Zero);
        Assert.That(line.Length, Is.EqualTo(80)); Assert.That(line.HalfWidth, Is.EqualTo(11));
        Assert.That(light.Position, Is.EqualTo(new Vector3(-30, 0, 0)));
        Assert.That(light.Rotation, Is.EqualTo(MathF.PI / 2).Within(.01f));
        Assert.That(light.MoveDestination, Is.Null); Assert.That(light.Targetable, Is.True);
        Assert.That(scenario.Encounter.FindActor("HraesvelgrP6").Position.X, Is.EqualTo(-30));
        while (scenario.Encounter.Time < 88.5f) Frame();
        Assert.That(light.Proxy!.IsCasting, Is.True); Assert.That(light.Proxy.CastActionId, Is.EqualTo(27967));
        Assert.That(light.Proxy.TotalCastTime, Is.GreaterThan(4.5f));
        Assert.That(dark.Proxy!.IsCasting, Is.True); Assert.That(dark.Proxy.CastActionId, Is.EqualTo(27974));
        if (jump)
        {
            game.StartScenario(new(new DsrScenario(DsrStart.P3Nidhogg, () => true), new LocalPartyProvider(), null, 0, 19)); Frame();
            for (var frame = 0; frame < 120; frame++) Frame();
            Assert.That(light.IsActive, Is.False);
            Assert.That(fake.Timeline.Rows.Any(row => row["kind"] == "ability" && row["id"] == "27967"), Is.False);
            Assert.That(fake.Timeline.Rows.Any(row => row["kind"] == "ability" && row["id"] == "27974"), Is.False);
            return;
        }
        while (scenario.Encounter.Time < 93.8f) Frame();
        var cast = fake.Timeline.Rows.Single(row => row["kind"] == "cast" && row["id"] == "27967");
        var release = fake.Timeline.Rows.Single(row => row["kind"] == "ability" && row["id"] == "27967");
        Assert.That(cast["actor"], Is.EqualTo(light.EntityId.ToString("X8"))); Assert.That(release["actor"], Is.EqualTo(cast["actor"]));
        var global = game.World.Coordinates.ToGlobal(new Vector3(-30, 0, 0));
        foreach (var row in new[] { cast, release })
        {
            Assert.That(float.Parse(row["x"], CultureInfo.InvariantCulture), Is.EqualTo(global.X).Within(.01f));
            Assert.That(float.Parse(row["z"], CultureInfo.InvariantCulture), Is.EqualTo(global.Z).Within(.01f));
        }
        var cue = scenario.Encounter.Cues.Single(cue => cue.ActionId == 27967 && cue.Kind == "Resolve");
        Assert.That(release["targets"].Split(' ', StringSplitOptions.RemoveEmptyEntries), Is.EquivalentTo(cue.ResolvedHitSlots.Select(slot => game.World.Party.Get(slot)!.EntityId.ToString("X8"))));
        Assert.That(game.World.Children.OfType<SimEnemy>().Count(actor => actor.BNpcBaseId == 0x3145), Is.EqualTo(1));
        var firstStack = scenario.Encounter.Cues.Single(cue => cue.ActionId == 27974 && cue.Kind == "Resolve");
        var firstStackRelease = fake.Timeline.Rows.Single(row => row["kind"] == "ability" && row["id"] == "27974");
        Assert.That(firstStack.At, Is.EqualTo(93.1f).Within(.06f));
        Assert.That(firstStackRelease["actor"], Is.EqualTo(dark.EntityId.ToString("X8")));
        Assert.That(firstStackRelease["targets"].Split(' ', StringSplitOptions.RemoveEmptyEntries),
            Is.EquivalentTo(firstStack.ResolvedHitSlots.Select(slot => game.World.Party.Get(slot)!.EntityId.ToString("X8"))));
    }

    [Test]
    public void NormalMovementAvoidsTheLineAndRetainsTheSubsequentEightPlayerStack()
    {
        var encounter = new Rules.DsrEncounter(7) { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false };
        encounter.SelectPhase(Rules.Phase.P6Dragons); encounter.SetPaused(false);
        while (encounter.Time < 85.5f) encounter.Advance(.05f);
        foreach (var member in encounter.Party) member.Position = new(0, 0);
        while (encounter.Time < 95)
        {
            var goals = DsrMechanicAi.Plan(encounter);
            foreach (var member in encounter.Party)
            {
                var offset = goals[member.Slot] - member.Position;
                encounter.MovePlayer(member.Slot, offset.Normalized * Math.Min(offset.Length, .3f));
            }
            encounter.Advance(.05f);
        }
        Assert.That(encounter.Failures.Where(failure => failure.At >= 85.5f &&
            (failure.Reason.StartsWith("圣龙俯冲") || failure.Reason.StartsWith("死亡轮回连击"))), Is.Empty);
        var line = encounter.Cues.Single(cue => cue.ActionId == 27967 && cue.Kind == "Resolve");
        Assert.That(line.ResolvedHitSlots, Is.Empty);
        var stack = encounter.Cues.Single(cue => cue.ActionId == 27975 && cue.Kind == "Resolve" && cue.At < 95);
        Assert.That(stack.ResolvedHitSlots, Is.EquivalentTo(Enumerable.Range(0, 8)));
    }
}
