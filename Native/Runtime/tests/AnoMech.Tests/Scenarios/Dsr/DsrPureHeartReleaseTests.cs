using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrPureHeartReleaseTests
{
    [TestCase(DsrStart.P1PureHeart, "complete")]
    [TestCase(DsrStart.P1PureHeart, "party-death")]
    [TestCase(DsrStart.P1PureHeart, "cancel")]
    [TestCase(DsrStart.P1PureHeart, "jump")]
    [TestCase(DsrStart.P4Rescue, "complete")]
    [TestCase(DsrStart.P4Rescue, "party-death")]
    [TestCase(DsrStart.P4Rescue, "ally-death")]
    [TestCase(DsrStart.P4Rescue, "cancel")]
    [TestCase(DsrStart.P4Rescue, "jump")]
    public void OriginalCharibertCastReleasesOnceWithLivingRaidwideRecipientsOrCancels(DsrStart start, string operation)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(.025f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var scenario = new DsrScenario(start, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 7)); Frame();
        var caster = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x313B);
        var ally = game.World.Children.OfType<SimEnemy>().SingleOrDefault(actor => actor.BNpcBaseId == 0x333D);
        var end = start == DsrStart.P1PureHeart ? 39.5f : 55.3f;
        AdvanceTo(30);
        var castCue = scenario.Encounter.Cues.Single(cue => cue.ActionId == 25316 && cue.Kind == "CastStart");
        Assert.That(castCue.ReleaseAt, Is.EqualTo(end).Within(.001f));
        Assert.That(castCue.CastInstanceId, Is.Positive);
        Assert.That(castCue.TargetSlot, Is.EqualTo(-1));
        var cast = fake.Timeline.Rows.Single(row => row["kind"] == "cast" && row["id"] == "25316");
        Assert.That(cast["actor"], Is.EqualTo(caster.EntityId.ToString("X8")));
        Assert.That(cast["target"], Is.EqualTo(cast["actor"]), "The original raidwide casts on its source, not MT.");
        Assert.That(Releases(), Is.Empty);
        if (operation == "jump")
        {
            game.StartScenario(new(new DsrScenario(DsrStart.P3Nidhogg, () => true), new LocalPartyProvider(), null, 0, 19)); Frame();
            for (var frame = 0; frame < 1200; frame++) Frame();
            Assert.That(caster.IsActive, Is.False);
            Assert.That(Releases(), Is.Empty);
            return;
        }
        if (operation == "party-death") ((SimPartyNpc)game.World.Party.Get(7)!).OnKilled(false);
        if (operation == "ally-death") ally!.ApplyDamage(ally.Health, 26971, "PureHeart recipient lifetime");
        if (operation == "cancel") caster.CancelCast(CastCancelReason.Interrupted);
        AdvanceTo(end - .1f);
        Assert.That(Releases(), Is.Empty);
        AdvanceTo(end + .8f);
        var endCue = scenario.Encounter.Cues.Single(cue => cue.ActionId == 25316 && cue.Kind == "CastEnd");
        Assert.That(endCue.CastInstanceId, Is.EqualTo(castCue.CastInstanceId));
        Assert.That(scenario.Encounter.Cues.Single(cue => cue.ActionId == 25316 && cue.Kind == "Raidwide").NativeCastAlreadyPresented, Is.True);
        if (operation == "cancel")
        {
            Assert.That(Releases(), Is.Empty, "The terminal rule cue cannot resurrect a cancelled native cast.");
            return;
        }
        var release = Releases().Single();
        Assert.That(release["actor"], Is.EqualTo(cast["actor"]));
        Assert.That(release["target"], Is.EqualTo(cast["actor"]));
        var expected = game.World.Party.AllMembers().Where(actor => !actor.Dead).Select(actor => actor.EntityId.ToString("X8"))
            .Concat(ally is { Dead: false } ? new[] { ally.EntityId.ToString("X8") } : Array.Empty<string>());
        Assert.That(release["targets"].Split(' ', StringSplitOptions.RemoveEmptyEntries), Is.EquivalentTo(expected));
        Assert.That(scenario.Encounter.Failures.Any(failure => failure.Reason.Contains("20%训练阈值")), Is.True,
            "Native presentation must not remove the retained uncalibrated training check.");

        Dictionary<string, string>[] Releases() => fake.Timeline.Rows.Where(row => row["kind"] == "ability" && row["id"] == "25316").ToArray();
        void AdvanceTo(float at)
        {
            for (var frame = 0; frame < 2500 && scenario.Encounter.Time < at; frame++) Frame();
            Assert.That(scenario.Encounter.Time, Is.GreaterThanOrEqualTo(at));
        }
    }

    [TestCase(Rules.Phase.P1PureHeart, 39.5f)] [TestCase(Rules.Phase.P4Rescue, 55.3f)]
    public void ExistingPureHeartPassThresholdAndEndRemainUnchanged(Rules.Phase phase, float at)
    {
        var encounter = new Rules.DsrEncounter(7) { ProtectedPractice = true, EnableNominalAutoAttacks = false, EnableNominalRescueDamage = false };
        encounter.SelectPhase(phase); encounter.SetPaused(false);
        while (encounter.Time < 25) encounter.Advance(.025f);
        encounter.DamageBoss("SerCharibert", 80);
        while (encounter.Time < at + .1f) encounter.Advance(.025f);
        Assert.That(encounter.Failures.Any(failure => failure.Reason.Contains("20%训练阈值")), Is.False);
        Assert.That(encounter.Cues.Single(cue => cue.Kind == "CastEnd" && cue.ActionId == 25316).At, Is.EqualTo(at).Within(.05f));
    }
}
