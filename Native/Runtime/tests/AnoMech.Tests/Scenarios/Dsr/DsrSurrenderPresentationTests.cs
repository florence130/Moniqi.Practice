using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrSurrenderPresentationTests
{
    [TestCase("complete")] [TestCase("continued-hit")] [TestCase("jump")]
    [TestCase("restart")] [TestCase("overkill")]
    public void NativeHealthThresholdPresentsTheOwnedThordanSelfActionOnceWithoutChangingTheExistingWindow(string operation)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(.025f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var scenario = new DsrScenario(DsrStart.P5Thordan, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 7)); Frame();
        for (var frame = 0; frame < 1300 && scenario.Encounter.Time < 30; frame++) Frame();
        var encounter = scenario.Encounter;
        Assert.That(encounter.Time, Is.GreaterThanOrEqualTo(30));
        var boss = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x3143);
        boss.ApplyDamage(boss.Health - boss.MaxHealth * 4 / 100, 3571, "surrender threshold native readback"); Frame();
        Assert.That(encounter.Surrendered, Is.False); Assert.That(Releases(), Is.Empty);
        if (operation == "overkill")
        {
            boss.ApplyDamage(boss.Health, 3571, "existing P5 overkill failure"); Frame();
            Assert.That(encounter.Surrendered, Is.False);
            Assert.That(encounter.Failures.Any(failure => failure.Reason.Contains("托尔丹被击杀而未保留投降")), Is.True);
            Assert.That(Releases(), Is.Empty);
            return;
        }
        boss.ApplyDamage(boss.Health - boss.MaxHealth * 3 / 100, 3571, "surrender threshold native readback"); Frame();
        Assert.That(encounter.Surrendered, Is.True);
        var surrender = encounter.Cues.Single(cue => cue.ActionId == 26215 && cue.Kind == "Surrender");
        var source = boss.EntityId.ToString("X8");
        var release = Releases().Single();
        Assert.That(release["actor"], Is.EqualTo(source)); Assert.That(release["target"], Is.EqualTo(source));
        Assert.That(release["targets"], Is.EqualTo(source));
        var health = boss.Health;
        if (operation == "continued-hit")
        {
            boss.ApplyDamage(1, 3571, "preserve stop-attacking failure"); Frame();
            Assert.That(encounter.Failures.Any(failure => failure.Reason.Contains("投降后继续攻击")), Is.True);
            health--;
        }
        if (operation is "jump" or "restart")
        {
            var next = operation == "jump" ? DsrStart.P3Nidhogg : DsrStart.P5Thordan;
            var replacement = new DsrScenario(next, () => true);
            game.StartScenario(new(replacement, new LocalPartyProvider(), null, 0, 19)); Frame();
            for (var frame = 0; frame < 320; frame++) Frame();
            Assert.That(boss.IsActive, Is.False);
            Assert.That(replacement.CurrentPhaseId, Is.EqualTo(next.ToString()));
        }
        else
        {
            for (var frame = 0; frame < 250 && encounter.Time < surrender.At + 5.8f; frame++) Frame();
            Assert.That(encounter.Phase, Is.EqualTo(Rules.Phase.P5Thordan));
            Assert.That(boss.IsActive, Is.True); Assert.That(boss.Health, Is.EqualTo(health));
            for (var frame = 0; frame < 20 && encounter.Phase == Rules.Phase.P5Thordan; frame++) Frame();
            Assert.That(encounter.Phase, Is.EqualTo(Rules.Phase.P6Dragons));
            Assert.That(boss.IsActive, Is.False);
        }
        Assert.That(Releases(), Has.Length.EqualTo(1));

        Dictionary<string, string>[] Releases() => fake.Timeline.Rows.Where(row => row["kind"] == "ability" && row["id"] == "26215").ToArray();
    }

    [TestCase(false)] [TestCase(true)]
    public void ContinuedAttacksRetainTheExistingStrictOrProtectedFailure(bool protect)
    {
        var encounter = new Rules.DsrEncounter(7) { ProtectedPractice = protect, TrainingAssist = false, EnableNominalAutoAttacks = false };
        encounter.SelectPhase(Rules.Phase.P5Thordan); encounter.SetPaused(false);
        while (encounter.Time < 30) encounter.Advance(.025f);
        encounter.DamageBoss("BossP5", 97);
        var at = encounter.Time;
        encounter.DamageBoss("BossP5", .1f);
        Assert.That(encounter.Failed, Is.EqualTo(!protect));
        Assert.That(encounter.Failures.Any(failure => failure.Reason.Contains("投降后继续攻击")), Is.True);
        encounter.Advance(6.2f);
        Assert.That(encounter.PhaseComplete, Is.EqualTo(protect));
        Assert.That(encounter.Time >= at + 6, Is.EqualTo(protect));
        Assert.That(encounter.Cues.Count(cue => cue.ActionId == 26215), Is.EqualTo(1));
    }
}
