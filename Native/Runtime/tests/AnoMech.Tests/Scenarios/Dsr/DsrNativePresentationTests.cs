using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dsr.Rules;
using AnoMech.Core.Game;

namespace AnoMech.Tests;

public sealed class DsrNativePresentationTests
{
    [Test]
    public void NativeAreaReleaseListsSnapshotTargetsWithoutInventedDamage()
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 19;
        var duty = new DsrControlDuty(game, () => true, () => true);
        void Frame() => fake.Frame(1f / 60f, game.Tick);
        duty.Enter(_ => { }); Frame(); duty.Start("P1Knights", 7, _ => { }); Frame();
        var scenario = (DsrScenario)game.ActiveScenario!;
        for (var slot = 0; slot < 8; slot++) game.World.Party.Get(slot)!.SetPosition(new System.Numerics.Vector3(slot < 2 ? slot : 15, 0, slot < 2 ? 0 : 15));
        scenario.Encounter.Hazards.Add(new Hazard { ActorKey = "Helper", ActionId = 25311, Shape = Shape.Circle,
            Origin = new(0, 0), Radius = 5, Resolve = scenario.Encounter.Time + .01f, Label = "snapshot test" });
        var expected = new[] { game.World.Party.Get(0)!.EntityId.ToString("X8"), game.World.Party.Get(1)!.EntityId.ToString("X8") };
        Frame();
        for (var slot = 0; slot < 8; slot++) game.World.Party.Get(slot)!.SetPosition(new System.Numerics.Vector3(15, 0, 15));
        for (var frame = 0; frame < 30; frame++) Frame();
        var release = fake.BattleCharas.Timeline.Rows.Single(row => row["kind"] == "ability" && row["id"] == "25311");
        Assert.That(release["targets"].Split(' '), Is.EquivalentTo(expected));
        Assert.That(release["damage_type"], Is.Empty);
        game.Leave(); Frame();
    }

    [Test]
    public void AuthoredPhaseCastEndsRetainTheirExactStartIdentity()
    {
        var matched = 0;
        foreach (var start in DsrDuty.Starts)
        {
            var encounter = new DsrEncounter(7, sanctityProfile: start.Profile) { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false };
            encounter.SelectPhase((Phase)start.Start); encounter.SetPaused(false);
            for (var second = 0; second < 250; second++) encounter.Advance(1);
            var starts = encounter.Cues.Where(cue => cue.Kind == "CastStart" && cue.CastInstanceId > 0).ToDictionary(cue => cue.CastInstanceId);
            foreach (var end in encounter.Cues.Where(cue => cue.Kind == "CastEnd" && cue.CastInstanceId > 0))
            {
                Assert.That(starts.TryGetValue(end.CastInstanceId, out var begun), Is.True, start.Id);
                Assert.That(end.ActorKey, Is.EqualTo(begun!.ActorKey), start.Id);
                Assert.That(end.ActionId, Is.EqualTo(begun.ActionId), start.Id);
                matched++;
            }
        }
        Assert.That(matched, Is.GreaterThan(60));
    }

    [Test]
    public void NativeEyeTetherAndStatusChangeTogetherAndAreRemovedOnJump()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 19;
        var duty = new DsrControlDuty(game, () => true, () => true);
        void Frame() => fake.Frame(1f / 60f, game.Tick);
        duty.Enter(_ => { }); Frame(); duty.Start("P4Eyes", 7, _ => { }); Frame();
        var scenario = (DsrScenario)game.ActiveScenario!;
        scenario.Encounter.Party[0].EyeColor = "Red"; Frame();
        var member = game.World.Party.Get(0)!;
        Assert.That(member.HasTetherInSlot0(52), Is.True);
        Assert.That(member.ActiveStatusSnapshot.Any(s => s.StatusId == 2775), Is.True);
        scenario.Encounter.Party[0].EyeColor = "Blue"; Frame();
        Assert.That(member.HasTetherInSlot0(51), Is.True);
        Assert.That(member.ActiveStatusSnapshot.Any(s => s.StatusId == 2775), Is.False);
        Assert.That(member.ActiveStatusSnapshot.Any(s => s.StatusId == 2776), Is.True);
        duty.Jump("P3Nidhogg", 8, _ => { }); Frame();
        member = game.World.Party.Get(0)!;
        Assert.That(member.HasTetherInSlot0(51), Is.False);
        Assert.That(member.ActiveStatusSnapshot.Any(s => s.StatusId is 2775 or 2776), Is.False);
        game.Leave(); Frame();
    }

    [Test]
    public void SameSourceSameActionInstancesCompleteIndependently()
    {
        var casts = new DsrCastInstances<object>();
        var first = new Cue { Kind = "CastStart", ActorKey = "Helper", ActionId = 28060, CastInstanceId = 1 };
        var second = new Cue { Kind = "CastStart", ActorKey = "Helper", ActionId = 28060, CastInstanceId = 2 };
        casts.Begin(first, new()); casts.Begin(second, new());
        first.Kind = "CastEnd"; second.Kind = "CastEnd";
        Assert.That(casts.Complete(second), Is.True);
        Assert.That(casts.Complete(second), Is.True);
        Assert.That(casts.Complete(first), Is.True);
    }

    [Test]
    public void ResolveDoesNotConsumeAnUnrelatedCastAndCancelIsSourceScoped()
    {
        var casts = new DsrCastInstances<object>();
        var a = new object(); var b = new object();
        casts.Begin(new Cue { ActorKey = "Boss", ActionId = 1, CastInstanceId = 1 }, a);
        casts.Begin(new Cue { ActorKey = "Helper", ActionId = 1, CastInstanceId = 2 }, b);
        Assert.That(casts.Complete(new Cue { Kind = "Resolve", ActorKey = "Boss", ActionId = 1, CastInstanceId = 1 }), Is.False);
        Assert.That(casts.Cancel("Boss"), Is.EqualTo(new[] { a }));
        Assert.That(casts.Cancel("Helper"), Is.EqualTo(new[] { b }));
        Assert.That(casts.Complete(new Cue { Kind = "CastEnd", ActorKey = "Boss", ActionId = 1, CastInstanceId = 1 }), Is.True);
    }

    [Test]
    public void EyeSwapChangesNativeSourceAndColourStatus()
    {
        var encounter = new DsrEncounter(7); encounter.SelectPhase(Phase.P4Eyes);
        encounter.Party[0].EyeColor = "Red";
        var red = DsrPresentation.Plan(encounter, 0);
        Assert.That(red.TetherActor, Is.EqualTo("LeftEyeP4"));
        Assert.That(red.TetherId, Is.EqualTo(52));
        Assert.That(red.Statuses, Does.Contain((ushort)2775));
        encounter.Party[0].EyeColor = "Blue";
        var blue = DsrPresentation.Plan(encounter, 0);
        Assert.That(blue.TetherActor, Is.EqualTo("RightEyeP4"));
        Assert.That(blue.Statuses, Does.Not.Contain((ushort)2775));
        Assert.That(blue.Statuses, Does.Contain((ushort)2776));
    }

    [Test]
    public void EyeContactSwapsOnceAndCannotBounceWhileLocked()
    {
        var encounter = new DsrEncounter(7); encounter.SelectPhase(Phase.P4Eyes);
        encounter.Party[0].EyeColor = "Red"; encounter.Party[1].EyeColor = "Blue";
        encounter.Party[0].Position = encounter.Party[1].Position = new(0, 0);
        encounter.SetPaused(false); encounter.Advance(.05f);
        Assert.That(encounter.Party[0].EyeColor, Is.EqualTo("Blue"));
        Assert.That(encounter.Party[1].EyeColor, Is.EqualTo("Red"));
        encounter.Advance(1);
        Assert.That(encounter.Party[0].EyeColor, Is.EqualTo("Blue"));
        Assert.That(DsrPresentation.Plan(encounter, 0).Statuses, Does.Contain((ushort)2777));
    }

    [Test]
    public void ChainPairProducesOneTetherAndMatchingMarkers()
    {
        var encounter = new DsrEncounter(7);
        encounter.Party[0].Pair = 4; encounter.Party[4].Pair = 0;
        encounter.Party[0].Status = encounter.Party[4].Status = "天火连线 3";
        var first = DsrPresentation.Plan(encounter, 0); var second = DsrPresentation.Plan(encounter, 4);
        Assert.That(first.TetherSlot, Is.EqualTo(4));
        Assert.That(first.TetherId, Is.EqualTo(9));
        Assert.That(second.TetherId, Is.Zero);
        Assert.That(first.Icon, Is.EqualTo(283));
        Assert.That(second.Icon, Is.EqualTo(first.Icon));
    }

    [Test]
    public void SkywardMarkerOnlyFollowsItsUnresolvedTarget()
    {
        var encounter = new DsrEncounter(7); encounter.SelectPhase(Phase.P5Thordan);
        var leap = new Hazard { ActionId = 29346, TargetSlot = 3 };
        encounter.Hazards.Add(leap);
        Assert.That(DsrPresentation.Plan(encounter, 3).Icon, Is.EqualTo(14));
        Assert.That(DsrPresentation.Plan(encounter, 4).Icon, Is.Zero);
        leap.Resolved = true;
        Assert.That(DsrPresentation.Plan(encounter, 3).Icon, Is.Zero);
    }
}


