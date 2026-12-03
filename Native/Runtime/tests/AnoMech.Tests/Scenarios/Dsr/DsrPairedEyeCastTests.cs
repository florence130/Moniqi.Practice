using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrPairedEyeCastTests
{
    [TestCase(26814, "complete")] [TestCase(26819, "complete")] [TestCase(26813, "complete")]
    [TestCase(26814, "left-dead")] [TestCase(26819, "left-dead")] [TestCase(26813, "left-dead")]
    [TestCase(26814, "right-dead")] [TestCase(26819, "right-dead")] [TestCase(26813, "right-dead")]
    [TestCase(26814, "cancel")] [TestCase(26819, "cancel")] [TestCase(26813, "cancel")]
    [TestCase(26814, "death-during-cast")] [TestCase(26819, "death-during-cast")] [TestCase(26813, "death-during-cast")]
    [TestCase(26814, "jump")] [TestCase(26819, "jump")] [TestCase(26813, "jump")]
    [TestCase(26813, "party-death")]
    public void BothLivingOriginalEyesCastOnSelfAndEachOwnOneRelease(int action, string operation)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(.025f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var scenario = new DsrScenario(DsrStart.P4Eyes, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 7)); Frame();
        var left = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x3141);
        var right = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x3142);
        var at = action == 26814 ? 30 : action == 26819 ? 56.2f : 79.1f;
        var duration = action == 26813 ? 6 : 3;
        AdvanceTo(at - .1f);
        if (operation == "left-dead") left.ApplyDamage(left.Health, 7, "original eye lifetime");
        if (operation == "right-dead") right.ApplyDamage(right.Health, 7, "original eye lifetime");
        AdvanceTo(at + .1f);
        var casts = fake.Timeline.Rows.Where(row => row["kind"] == "cast" && row["id"] == action.ToString()).ToArray();
        var expectedSources = new[] { left, right }.Where(actor => !actor.Dead).ToArray();
        Assert.That(casts.Select(row => row["actor"]), Is.EquivalentTo(expectedSources.Select(Id)));
        foreach (var cast in casts) Assert.That(cast["target"], Is.EqualTo(cast["actor"]));
        var cues = scenario.Encounter.Cues.Where(cue => cue.Kind == "CastStart" && cue.ActionId == action).ToArray();
        Assert.That(cues, Has.Length.EqualTo(expectedSources.Length));
        Assert.That(cues.All(cue => cue.TargetSlot == -1 && cue.Duration == duration && Math.Abs(cue.ReleaseAt - at - duration) < .001f), Is.True);
        if (operation == "jump")
        {
            game.StartScenario(new(new DsrScenario(DsrStart.P3Nidhogg, () => true), new LocalPartyProvider(), null, 0, 19)); Frame();
            for (var frame = 0; frame < 300; frame++) Frame();
            Assert.That(left.IsActive || right.IsActive, Is.False);
            Assert.That(Releases(), Is.Empty);
            return;
        }
        if (operation == "cancel") left.CancelCast(CastCancelReason.Interrupted);
        if (operation == "death-during-cast") left.ApplyDamage(left.Health, 7, "original cast owner dies");
        if (operation == "party-death") ((SimPartyNpc)game.World.Party.Get(7)!).OnKilled(false);
        AdvanceTo(at + duration - .1f);
        Assert.That(Releases(), Is.Empty);
        AdvanceTo(at + duration + .8f);
        var releases = Releases();
        expectedSources = expectedSources.Where(actor => !actor.Dead && !(operation == "cancel" && ReferenceEquals(actor, left))).ToArray();
        Assert.That(releases.Select(row => row["actor"]), Is.EquivalentTo(expectedSources.Select(Id)));
        foreach (var release in releases)
        {
            Assert.That(release["target"], Is.EqualTo(release["actor"]));
            var expectedHits = action == 26813
                ? game.World.Party.AllMembers().Where(actor => !actor.Dead).Select(actor => actor.EntityId.ToString("X8"))
                : new[] { release["actor"] };
            Assert.That(release["targets"].Split(' ', StringSplitOptions.RemoveEmptyEntries), Is.EquivalentTo(expectedHits));
            Assert.That(release["damage_type"], Is.Empty);
        }
        foreach (var end in scenario.Encounter.Cues.Where(cue => cue.Kind == "CastEnd" && cue.ActionId == action))
            Assert.That(cues.Single(cue => cue.CastInstanceId == end.CastInstanceId).ActorKey, Is.EqualTo(end.ActorKey));
        if (action == 26813)
        {
            var ruleHits = scenario.Encounter.Cues.Where(cue => cue.Kind == "Raidwide" && cue.ActionId == action).ToArray();
            var expectedRuleOwners = cues.Select(cue => cue.ActorKey).Where(key => key != "LeftEyeP4" || !left.Dead);
            Assert.That(ruleHits.Select(cue => cue.ActorKey), Is.EquivalentTo(expectedRuleOwners));
            Assert.That(ruleHits.All(cue => cue.NativeCastAlreadyPresented), Is.True);
            Assert.That(scenario.Encounter.Failures.Any(failure => failure.Reason.Contains("龙眼狂暴")), Is.False);
            AdvanceTo(92.4f);
            Assert.That(scenario.Encounter.Failures.Single(failure => failure.Reason.Contains("龙眼狂暴")).At, Is.EqualTo(92.3f).Within(.05f));
            Assert.That(Releases(), Has.Length.EqualTo(expectedSources.Length));
        }
        if (action == 26814 && operation == "complete")
        {
            Assert.That(scenario.Encounter.Hazards.Count(hazard => hazard.ContactOrb), Is.EqualTo(6), "Two original casts must not duplicate the six existing contact orbs.");
            Assert.That(scenario.Encounter.Party.Count(member => member.EyeColor == "Red"), Is.EqualTo(4));
            Assert.That(scenario.Encounter.Party.Count(member => member.EyeColor == "Blue"), Is.EqualTo(4));
        }

        static string Id(SimEnemy actor) => actor.EntityId.ToString("X8");
        Dictionary<string, string>[] Releases() => fake.Timeline.Rows.Where(row => row["kind"] == "ability" && row["id"] == action.ToString()).ToArray();
        void AdvanceTo(float time)
        {
            for (var frame = 0; frame < 4500 && scenario.Encounter.Time < time; frame++) Frame();
            Assert.That(scenario.Encounter.Time, Is.GreaterThanOrEqualTo(time));
        }
    }
}
