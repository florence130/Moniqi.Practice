using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrKnightCastOwnershipTests
{
    [TestCase(17.4f, "complete")]
    [TestCase(22.5f, "complete")]
    [TestCase(55f, "complete")]
    [TestCase(81.3f, "complete")]
    [TestCase(98.5f, "complete")]
    [TestCase(17.4f, "cancel")]
    [TestCase(22.5f, "cancel")]
    [TestCase(55f, "cancel")]
    [TestCase(81.3f, "cancel")]
    [TestCase(98.5f, "cancel")]
    [TestCase(17.4f, "jump")]
    [TestCase(22.5f, "jump")]
    [TestCase(55f, "jump")]
    [TestCase(81.3f, "jump")]
    [TestCase(98.5f, "jump")]
    public void OriginalKnightCastOwnsOneReleaseAndItsActualRecipients(float startAt, string operation)
        => RunNativeCast(startAt, operation, 7);

    [TestCase(1)] [TestCase(2)] [TestCase(3)] [TestCase(4)]
    public void LateDimensionBranchesUseTheOriginalOwnedCast(int seed) => RunNativeCast(98.5f, "complete", seed);

    private static void RunNativeCast(float startAt, string operation, int seed)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(.025f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var scenario = new DsrScenario(DsrStart.P1Knights, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, seed)); Frame();
        AdvanceTo(startAt + .1f);
        var cue = scenario.Encounter.Cues.Single(c => c.Kind == "CastStart" && Math.Abs(c.At - startAt) < .05f);
        var source = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == cue.SourceActorOID);
        var cast = fake.Timeline.Rows.Last(row => row["kind"] == "cast" && row["id"] == cue.ActionId.ToString());
        Assert.That(cue.TargetSlot, Is.EqualTo(cue.ActionId == 25309 ? 2 : -1));
        Assert.That(cast["target"], Is.EqualTo(cue.ActionId == 25309 ? Id(2) : source.EntityId.ToString("X8")));
        var previous = Releases().Length;
        if (operation == "jump")
        {
            game.StartScenario(new(new DsrScenario(DsrStart.P3Nidhogg, () => true), new LocalPartyProvider(), null, 0, 19)); Frame();
            for (var frame = 0; frame < 260; frame++) Frame();
            Assert.That(source.IsActive, Is.False);
            Assert.That(Releases(), Has.Length.EqualTo(previous));
            return;
        }
        if (operation == "cancel") source.CancelCast(CastCancelReason.Interrupted);
        AdvanceTo(cue.ReleaseAt - .1f);
        Assert.That(cue.AssociatedHazard, Is.Not.Null);
        var hazard = cue.AssociatedHazard;
        Assert.That(hazard.NativeCastAlreadyPresented, Is.True);
        Assert.That(hazard.Resolve, Is.EqualTo(cue.ReleaseAt).Within(.001f));
        var origin = hazard.Origin;
        for (var slot = 0; slot < 8; slot++) Set(slot, origin.X + 100, origin.Y + 100);
        var hitDistance = hazard.Shape == Rules.Shape.Donut ? 10 : 1;
        Set(2, origin.X + hitDistance, origin.Y);
        Set(3, origin.X + hitDistance + 1, origin.Y);
        ((SimPartyNpc)game.World.Party.Get(7)!).OnKilled(false);
        AdvanceTo(cue.ReleaseAt + .05f);
        var resolved = scenario.Encounter.Cues.Single(c => c.Kind == "Resolve" && c.ActionId == cue.ActionId && Math.Abs(c.At - cue.ReleaseAt) < .1f);
        var expectedSlots = cue.ActionId == 25308 ? Enumerable.Range(0, 7).ToArray() : new[] { 2, 3 };
        Assert.That(resolved.ResolvedHitSlots, Is.EquivalentTo(expectedSlots));
        Assert.That(resolved.NativeCastAlreadyPresented, Is.True);
        for (var slot = 0; slot < 7; slot++) Set(slot, 200, 200);
        AdvanceTo(cue.ReleaseAt + .8f);
        var releases = Releases().Skip(previous).ToArray();
        if (operation == "cancel")
        {
            Assert.That(releases, Is.Empty, "The hazard cannot resurrect the cancelled original cast.");
            return;
        }
        Assert.That(releases, Has.Length.EqualTo(1));
        Assert.That(releases[0]["actor"], Is.EqualTo(cast["actor"]));
        Assert.That(releases[0]["target"], Is.EqualTo(cast["target"]));
        Assert.That(releases[0]["targets"].Split(' ', StringSplitOptions.RemoveEmptyEntries), Is.EquivalentTo(expectedSlots.Select(Id)));
        Assert.That(releases[0]["damage_type"], Is.Empty);
        Assert.That(scenario.Encounter.Cues.Single(c => c.Kind == "CastEnd" && c.CastInstanceId == cue.CastInstanceId).ActionId, Is.EqualTo(cue.ActionId));

        string Id(int slot) => game.World.Party.Get(slot)!.EntityId.ToString("X8");
        void Set(int slot, float x, float z) => game.World.Party.Get(slot)!.SetPosition(new Vector3(x, 0, z));
        Dictionary<string, string>[] Releases() => fake.Timeline.Rows.Where(row => row["kind"] == "ability" && row["id"] == cue.ActionId.ToString()).ToArray();
        void AdvanceTo(float at)
        {
            for (var frame = 0; frame < 5000 && scenario.Encounter.Time < at; frame++) Frame();
            Assert.That(scenario.Encounter.Time, Is.GreaterThanOrEqualTo(at));
        }
    }

    [Test]
    public void LateEmptyFullUsesOneBranchWithItsOriginalGeometryAndHitAnchor()
    {
        var selected = new HashSet<int>();
        for (var seed = 1; seed <= 20; seed++)
        {
            var encounter = new Rules.DsrEncounter(seed) { ProtectedPractice = true, EnableNominalAutoAttacks = false };
            encounter.SelectPhase(Rules.Phase.P1Knights); encounter.SetPaused(false);
            while (encounter.Time < 104) encounter.Advance(.025f);
            var cast = encounter.Cues.Single(cue => cue.Kind == "CastStart" && Math.Abs(cue.At - 98.5f) < .05f);
            var hazard = cast.AssociatedHazard;
            Assert.That(hazard, Is.Not.Null);
            selected.Add(cast.ActionId);
            Assert.That(cast.AssociatedHazard, Is.SameAs(hazard));
            Assert.That(hazard.ActionId, Is.EqualTo(cast.ActionId));
            Assert.That(cast.Duration, Is.EqualTo(5));
            Assert.That(cast.ReleaseAt, Is.EqualTo(103.5f));
            Assert.That(hazard.Shape, Is.EqualTo(cast.ActionId == 25306 ? Rules.Shape.Donut : Rules.Shape.Circle));
            Assert.That(hazard.Radius, Is.EqualTo(cast.ActionId == 25306 ? 70 : 6));
            Assert.That(hazard.InnerRadius, Is.EqualTo(cast.ActionId == 25306 ? 6 : 0));
            Assert.That(encounter.Cues.Count(cue => cue.Kind == "Resolve" && cue.ActionId == 25308 && Math.Abs(cue.At - 59) < .05f), Is.EqualTo(1));
            var retained = new Rules.DsrEncounter(seed) { ProtectedPractice = true, EnableNominalAutoAttacks = false };
            retained.SelectPhase(Rules.Phase.P1Knights);
            retained.Timeline.RemoveAll(entry => entry.Kind == "CastStart" && entry.At == 98.5f);
            retained.SetPaused(false);
            while (retained.Time < 104) retained.Advance(.025f);
            Assert.That(cast.ActionId, Is.EqualTo(retained.Cues.Single(cue => cue.Kind == "Resolve" && Math.Abs(cue.At - 103.5f) < .05f).ActionId), "Adding the missing cast must not reroll the retained seeded branch.");
        }
        Assert.That(selected, Is.EquivalentTo(new[] { 25306, 25307 }));
    }
}
