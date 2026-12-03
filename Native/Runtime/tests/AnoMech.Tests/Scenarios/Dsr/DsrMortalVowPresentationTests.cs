using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrMortalVowPresentationTests
{
    private static void Position(Rules.DsrEncounter encounter, int count)
    {
        foreach (var member in encounter.Party) member.Position = new(15, 15);
        encounter.Party[encounter.MortalVowHolder].Position = new(-3, 2);
        if (count > 0) encounter.Party[0].Position = new(1, 2);
        if (count > 1) encounter.Party[1].Position = new(-3, 6);
    }

    [TestCase(0, false)] [TestCase(1, false)] [TestCase(1, true)] [TestCase(2, false)]
    public void EveryDeadlinePresentsOneOriginalHelperBurstAtTheHolderWithActualRecipients(int count, bool atoned)
    {
        var encounter = new Rules.DsrEncounter(7) { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false };
        encounter.SelectPhase(Rules.Phase.P6Dragons); encounter.SetPaused(false);
        while (encounter.Time < 75) encounter.Advance(.05f);
        var holder = encounter.MortalVowHolder;
        Position(encounter, count);
        if (atoned) encounter.Party[0].AtonementUntil = encounter.Time + 30;
        while (encounter.Time < 76.9f) encounter.Advance(.05f);
        var cue = encounter.Cues.Single(cue => cue.ActionId == 27953 && cue.Kind == "Resolve");
        Assert.That(DsrActorSources.Oid(cue.ActorKey), Is.EqualTo(0x233C));
        Assert.That(cue.Position.X, Is.EqualTo(-3)); Assert.That(cue.Position.Y, Is.EqualTo(2));
        Assert.That(cue.ResolvedHitSlots, Is.EquivalentTo(Enumerable.Range(0, count)));
        Assert.That(encounter.MortalVowPasses, Is.EqualTo(count == 1 && !atoned ? 1 : 0));
        Assert.That(encounter.MortalVowHolder, Is.EqualTo(count == 1 && !atoned ? 0 : holder));
        Assert.That(encounter.Failures.Any(failure => failure.Reason.Contains("需唯一且无赎罪")), Is.EqualTo(count != 1 || atoned));
    }

    [TestCase(1)] [TestCase(2)]
    public void NativeSuccessfulAndFailedPassesBothReleaseOnceFromTheActualHelperLocation(int count)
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
        while (scenario.Encounter.Time < 75) Frame();
        Position(scenario.Encounter, count);
        for (var slot = 0; slot < 8; slot++)
        {
            var position = scenario.Encounter.Party[slot].Position;
            game.World.Party.Get(slot)!.SetPosition(new Vector3(position.X, 0, position.Y));
        }
        while (scenario.Encounter.Time < 77.5f) Frame();
        var helper = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x233C && actor.Position.X == -3 && actor.Position.Z == 2);
        Assert.That(helper.IsActive, Is.True);
        var release = fake.Timeline.Rows.Single(row => row["kind"] == "ability" && row["id"] == "27953");
        Assert.That(release["targets"].Split(' '), Is.EquivalentTo(Enumerable.Range(0, count).Select(slot => game.World.Party.Get(slot)!.EntityId.ToString("X8"))));
        Assert.That(scenario.Encounter.CoverageGaps.Any(gap => gap.Contains("Missing native source: MortalVow")), Is.False);
    }
}
