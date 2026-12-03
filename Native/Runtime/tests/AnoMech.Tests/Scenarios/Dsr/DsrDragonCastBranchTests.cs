using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrDragonCastBranchTests
{
    [TestCase(false, 27955, 27957, 0)] [TestCase(false, 27955, 27956, 27963)] [TestCase(false, 27954, 27957, 27964)]
    [TestCase(true, 27955, 27957, 0)] [TestCase(true, 27955, 27956, 27963)] [TestCase(true, 27954, 27957, 27964)]
    public void BothDragonAnnouncementsDetermineTheSharedOrSoloTankMechanic(bool second, int darkId, int lightId, int coneId)
    {
        var encounter = new Rules.DsrEncounter(7) { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false };
        encounter.SelectPhase(Rules.Phase.P6Dragons); encounter.SetPaused(false);
        var group = second ? "P6Wyrmsbreath2" : "P6Wyrmsbreath1";
        encounter.Timeline.Single(e => e.Kind == "CastStart" && e.Group == group && e.ActorKey == "NidhoggP6").ChosenAction = darkId;
        encounter.Timeline.Single(e => e.Kind == "CastStart" && e.Group == group && e.ActorKey == "HraesvelgrP6").ChosenAction = lightId;
        var at = second ? 155.9f : 35.4f;
        while (encounter.Time < at - 1) encounter.Advance(.1f);
        Assert.That(encounter.Cues.Any(cue => cue.Kind == "CastStart" && cue.ActorKey == "NidhoggP6" && cue.ActionId == darkId), Is.True);
        Assert.That(encounter.Cues.Any(cue => cue.Kind == "CastStart" && cue.ActorKey == "HraesvelgrP6" && cue.ActionId == lightId), Is.True);
        var tankActions = encounter.Hazards.Where(hazard => hazard.ActionId is 27961 or 27962 or 27963 or 27964 or 27965).ToArray();
        Assert.That(tankActions.Select(hazard => hazard.ActionId), Is.EquivalentTo(coneId == 0 ? new[] { 27961, 27962 } : new[] { coneId, 27965 }));
        if (coneId == 0) Assert.That(tankActions.All(hazard => hazard.TankOnly && hazard.RequiredCount == 2 && hazard.MaxCount == 2), Is.True);
    }

    [TestCase(27939, 27941, false)] [TestCase(27940, 27941, true)]
    [TestCase(27942, 27944, false)] [TestCase(27943, 27944, true)]
    public void HallowedWingsAndPlumesFollowTheAnnouncedLeftRightNearFarBranch(int castId, int wingId, bool far)
    {
        var encounter = new Rules.DsrEncounter(7) { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false };
        encounter.SelectPhase(Rules.Phase.P6Dragons); encounter.SetPaused(false);
        var cast = encounter.Timeline.Single(e => e.Kind == "CastStart" && Math.Abs(e.At - 59.6f) < .01f);
        cast.ChosenAction = castId;
        foreach (var member in encounter.Party) member.Position = new(member.Slot * 4 - 16, 0);
        while (encounter.Time < 65.5f) encounter.Advance(.1f);
        Assert.That(encounter.Cues.Single(cue => cue.Kind == "CastStart" && cue.At > 59 && cue.At < 60).ActionId, Is.EqualTo(castId));
        var wings = encounter.Hazards.Single(hazard => hazard.ActionId is 27941 or 27944);
        Assert.That(wings.ActionId, Is.EqualTo(wingId));
        var plumeTargets = encounter.Hazards.Where(hazard => hazard.ActionId == 27945).Select(hazard => hazard.TargetSlot).ToArray();
        Assert.That(plumeTargets, Is.EquivalentTo(far ? new[] { 0, 1 } : new[] { 6, 7 }));
    }

    [TestCase(99.5f, 106f, 27947, 27948, 2)] [TestCase(99.5f, 106f, 27949, 27950, 1)]
    [TestCase(129.8f, 136.3f, 27947, 27948, 2)] [TestCase(129.8f, 136.3f, 27949, 27950, 1)]
    public void HotWingTailUsesOneBranchForBossAndFullHelperCasts(float castAt, float resolvesAt, int castId, int helperId, int count)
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
        scenario.Encounter.Timeline.Single(e => e.Kind == "CastStart" && Math.Abs(e.At - castAt) < .01f).ChosenAction = castId;
        while (scenario.Encounter.Time < castAt + .2f) Frame();
        var hazards = scenario.Encounter.Hazards.Where(hazard => hazard.ActionId == helperId && Math.Abs(hazard.Resolve - resolvesAt) < .01f).ToArray();
        Assert.That(hazards, Has.Length.EqualTo(count));
        Assert.That(hazards.All(hazard => hazard.NativeCastAlreadyPresented), Is.True);
        var helpers = game.World.Children.OfType<SimEnemy>().Where(actor => actor.Proxy is { IsCasting: true } proxy && proxy.CastActionId == helperId).ToArray();
        Assert.That(helpers, Has.Length.EqualTo(count));
        Assert.That(helpers.All(actor => actor.BNpcBaseId == 0x233C && actor.Proxy!.TotalCastTime > 6.1f), Is.True);
        Assert.That(scenario.Encounter.Cues.Any(cue => cue.Kind == "CastStart" && cue.ActorKey == "NidhoggP6" && cue.ActionId == castId && Math.Abs(cue.At - castAt) < .1f), Is.True);
        while (scenario.Encounter.Time < resolvesAt + .5f) Frame();
        Assert.That(fake.Timeline.Rows.Count(row => row["kind"] == "ability" && row["id"] == helperId.ToString() && float.Parse(row["t"], System.Globalization.CultureInfo.InvariantCulture) > castAt), Is.EqualTo(count));
    }
}
