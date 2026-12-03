using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrHallowedPlumeTargetsTests
{
    private static void Choose(Rules.DsrEncounter encounter, bool far, float at)
        => encounter.Timeline.Single(e => e.Kind == "CastStart" && Math.Abs(e.At - (at < 100 ? 59.6f : 127.8f)) < .01f).ChosenAction = far ? 27940 : 27939;

    private static void Position(Rules.DsrEncounter encounter, bool reversed)
    { foreach (var member in encounter.Party) member.Position = new(reversed ? 12 - member.Slot * 4 : member.Slot * 4 - 16, 0); }

    [TestCase(false, 68.1f)] [TestCase(true, 68.1f)]
    [TestCase(false, 136.3f)] [TestCase(true, 136.3f)]
    public void BothPlumeTargetsFollowTheFinalAnnouncedNearOrFarOrder(bool far, float at)
    {
        var encounter = new Rules.DsrEncounter(7) { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false };
        encounter.SelectPhase(Rules.Phase.P6Dragons); encounter.SetPaused(false);
        Choose(encounter, far, at); Position(encounter, false);
        while (encounter.Time < at - 1) encounter.Advance(.05f);
        var plumes = encounter.Hazards.Where(h => h.ActionId == 27945 && Math.Abs(h.Resolve - at) < .01f).ToArray();
        Assert.That(plumes.Select(h => h.TargetSlot), Is.EquivalentTo(far ? new[] { 0, 1 } : new[] { 6, 7 }));
        Position(encounter, true);
        while (encounter.Time < at + .05f) encounter.Advance(.05f);
        var releases = encounter.Cues.Where(cue => cue.ActionId == 27945 && cue.Kind == "Resolve" && Math.Abs(cue.At - at) < .1f).ToArray();
        Assert.That(releases.Select(cue => cue.TargetSlot), Is.EquivalentTo(far ? new[] { 6, 7 } : new[] { 0, 1 }));
        Assert.That(releases.Select(cue => string.Join(",", cue.ResolvedHitSlots)), Is.EquivalentTo(far ? new[] { "5,6,7", "4,5,6,7" } : new[] { "0,1,2", "0,1,2,3" }));
        Assert.That(plumes.All(h => h.Radius == 10), Is.True);
    }

    [TestCase(false)] [TestCase(true)]
    public void ADeadBaitIsReplacedByTheNextLivingPlayer(bool far)
    {
        var encounter = new Rules.DsrEncounter(7) { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false };
        encounter.SelectPhase(Rules.Phase.P6Dragons); encounter.SetPaused(false);
        Choose(encounter, far, 68.1f); Position(encounter, false);
        while (encounter.Time < 67) encounter.Advance(.05f);
        encounter.Party[far ? 0 : 7].Alive = false;
        while (encounter.Time < 68.2f) encounter.Advance(.05f);
        var releases = encounter.Cues.Where(cue => cue.ActionId == 27945 && cue.Kind == "Resolve").ToArray();
        Assert.That(releases.Select(cue => cue.TargetSlot), Is.EquivalentTo(far ? new[] { 1, 2 } : new[] { 5, 6 }));
        Assert.That(releases.SelectMany(cue => cue.ResolvedHitSlots), Does.Not.Contain(far ? 0 : 7));
    }

    [TestCase(false)] [TestCase(true)]
    public void NativeNearAndFarPlumesReleaseTheMovedTargetsAndActualHitsOnlyOnce(bool far)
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
        Choose(scenario.Encounter, far, 68.1f);
        void SetNativePositions(bool reversed)
        {
            Position(scenario.Encounter, reversed);
            foreach (var member in scenario.Encounter.Party)
                game.World.Party.Get(member.Slot)!.SetPosition(new Vector3(member.Position.X, 0, member.Position.Y));
        }
        SetNativePositions(false);
        while (scenario.Encounter.Time < 67) Frame();
        SetNativePositions(true);
        while (scenario.Encounter.Time < 68.8f) Frame();
        var rows = fake.Timeline.Rows.Where(row => row["kind"] == "ability" && row["id"] == "27945").ToArray();
        var slots = far ? new[] { new[] { 5, 6, 7 }, new[] { 4, 5, 6, 7 } } : new[] { new[] { 0, 1, 2 }, new[] { 0, 1, 2, 3 } };
        Assert.That(rows, Has.Length.EqualTo(2));
        Assert.That(rows.Select(row => row["targets"].Split(' ')[0]), Is.EquivalentTo((far ? new[] { 6, 7 } : new[] { 0, 1 }).Select(slot => game.World.Party.Get(slot)!.EntityId.ToString("X8"))));
        Assert.That(rows.Select(row => string.Join(" ", row["targets"].Split(' ').Order())), Is.EquivalentTo(slots.Select(hit => string.Join(" ", hit.Select(slot => game.World.Party.Get(slot)!.EntityId.ToString("X8")).Order()))));
    }
}
