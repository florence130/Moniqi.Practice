using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrTrinityTargetsTests
{
    private static Rules.DsrEncounter Prepare(float at)
    {
        var encounter = new Rules.DsrEncounter(7) { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false };
        encounter.SelectPhase(Rules.Phase.P7DragonKing); encounter.SetPaused(false);
        Position(encounter);
        Until(encounter, at - 1);
        return encounter;
    }

    private static void Position(Rules.DsrEncounter encounter)
    {
        var positions = new[] { new Rules.Vec2(0, 1), new(0, -1), new(6, 0), new(12, 0), new(18, 0), new(-15, 0), new(0, 15), new(0, -15) };
        for (var slot = 0; slot < positions.Length; slot++) encounter.Party[slot].Position = positions[slot];
    }

    private static void Until(Rules.DsrEncounter encounter, float at)
    { while (encounter.Time < at) encounter.Advance(.05f); }

    [TestCase(71.5f)] [TestCase(75.5f)] [TestCase(96f)]
    public void FinalClosestNonTankDeterminesTheTargetAndActualCollateralHits(float at)
    {
        var encounter = Prepare(at);
        var hazard = encounter.Hazards.Single(h => h.ActionId == 28065 && Math.Abs(h.Resolve - at) < .01f);
        Assert.That(hazard.TargetSlot, Is.EqualTo(2));
        encounter.Party[2].Position = new(15, 0);
        encounter.Party[3].Position = new(5, 0);
        encounter.Party[4].Position = new(7, 0);
        Until(encounter, at + .05f);
        var release = encounter.Cues.Single(cue => cue.ActionId == 28065 && cue.Kind == "Resolve" && Math.Abs(cue.At - at) < .1f);
        Assert.That(release.TargetSlot, Is.EqualTo(3));
        Assert.That(release.ResolvedHitSlots, Is.EquivalentTo(new[] { 3, 4 }));
        Assert.That(hazard.Origin.X, Is.EqualTo(5));
        Assert.That(hazard.Origin.Y, Is.Zero);
        Assert.That(encounter.Failures.Any(failure => failure.Slot == 4 && failure.Reason == "三位一体·最近非坦克：分散重叠"), Is.True);
    }

    [TestCase(false)] [TestCase(true)]
    public void DeadTargetsAreExcludedAndNoLivingNonTankProducesNoFalseRelease(bool allNonTanksDead)
    {
        var encounter = Prepare(71.5f);
        encounter.Party[2].Alive = false;
        if (allNonTanksDead) foreach (var member in encounter.Party.Skip(3)) member.Alive = false;
        Until(encounter, 71.55f);
        var releases = encounter.Cues.Where(cue => cue.ActionId == 28065 && cue.Kind == "Resolve").ToArray();
        Assert.That(releases, Has.Length.EqualTo(allNonTanksDead ? 0 : 1));
        if (!allNonTanksDead)
        {
            Assert.That(releases[0].TargetSlot, Is.EqualTo(3));
            Assert.That(releases[0].ResolvedHitSlots, Is.EqualTo(new[] { 3 }));
        }
    }

    [Test]
    public void NativeReleaseUsesTheMovedTargetAndExactActualHitSetOnce()
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(.05f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var scenario = new DsrScenario(DsrStart.P7DragonKing, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 7)); Frame();
        Position(scenario.Encounter);
        for (var slot = 0; slot < 8; slot++)
        {
            var position = scenario.Encounter.Party[slot].Position;
            game.World.Party.Get(slot)!.SetPosition(new Vector3(position.X, 0, position.Y));
        }
        while (scenario.Encounter.Time < 70.5f) Frame();
        Assert.That(scenario.Encounter.Hazards.Single(h => h.ActionId == 28065).TargetSlot, Is.EqualTo(2));
        game.World.Party.Get(2)!.SetPosition(new Vector3(15, 0, 0));
        game.World.Party.Get(3)!.SetPosition(new Vector3(5, 0, 0));
        game.World.Party.Get(4)!.SetPosition(new Vector3(7, 0, 0));
        while (scenario.Encounter.Time < 72.1f) Frame();
        var release = fake.Timeline.Rows.Single(row => row["kind"] == "ability" && row["id"] == "28065");
        Assert.That(release["targets"].Split(' '), Is.EquivalentTo(new[] { 3, 4 }.Select(slot => game.World.Party.Get(slot)!.EntityId.ToString("X8"))));
    }
}
