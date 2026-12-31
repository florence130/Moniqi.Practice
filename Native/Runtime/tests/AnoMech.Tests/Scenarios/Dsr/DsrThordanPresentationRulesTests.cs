using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrThordanPresentationRulesTests
{
    [TestCase(1)] [TestCase(19)] [TestCase(73)]
    public void SanctityBossAndGazeUseTheSameEdgePositionAwayFromTheConfiguredEye(int seed)
    {
        var encounter = Create(seed); encounter.GazeEyeIndex = 2;
        Advance(encounter, 101);
        Assert.That(encounter.FindActor("BossP2").Position, Is.EqualTo(new Vec2()));
        Advance(encounter, 109);
        var boss = encounter.FindActor("BossP2");
        Assert.That(encounter.SourceSanctityThordanPosition, Is.Not.Null);
        Assert.That(boss.Position, Is.EqualTo(encounter.SourceSanctityThordanPosition.Value));
        Assert.That(boss.Position.Length, Is.EqualTo(25).Within(.001f));
        Assert.That(Vec2.Distance(boss.Position.Normalized, encounter.GazeEyePosition.Normalized), Is.GreaterThan(.1f));
        Assert.That(Vec2.Dot(Vec2.Direction(boss.Facing), (boss.Position * -1).Normalized), Is.EqualTo(1).Within(.001f));
        Assert.That(encounter.Hazards.Single(h => h.ActionId == 25553).Origin, Is.EqualTo(boss.Position));
        Assert.That(encounter.Hazards.Single(h => h.ActionId == 25554).Origin, Is.EqualTo(encounter.GazeEyePosition));
        Assert.That(encounter.GazeEyeIndex, Is.EqualTo(2));
    }

    [Test]
    public void DepartureReturnAndWalkPlaceTheBossBeforeTheFollowingMechanics()
    {
        var encounter = Create(19); Advance(encounter, 117.1f);
        var departure = encounter.Cues.Single(cue => cue.Kind == "ThordanDeparture");
        Assert.That(departure.ActionId, Is.EqualTo(25540));
        Assert.That(encounter.SourceSanctityThordanPosition, Is.Not.Null);
        Assert.That(departure.Position, Is.EqualTo(encounter.SourceSanctityThordanPosition.Value));
        Advance(encounter, 151.3f);
        Assert.That(encounter.FindActor("BossP2").Position, Is.EqualTo(new Vec2(0, -19)));
        Advance(encounter, 171);
        var walk = encounter.Cues.Single(cue => cue.Kind == "ThordanWalkIn");
        Assert.That(walk.ActionId, Is.EqualTo(25535));
        var placement = encounter.Cues.Last(cue => cue.Kind == "ActorPlacement" && cue.ActorKey == "BossP2");
        Assert.That(encounter.Cues.IndexOf(placement), Is.LessThan(encounter.Cues.IndexOf(walk)));
        Assert.That(walk.Position, Is.EqualTo(new Vec2(0, -9)));
        Advance(encounter, 174.3f);
        Assert.That(encounter.SourceBroadSwings.Single().Origin, Is.EqualTo(new Vec2(0, -9)));
    }

    [Test]
    public void PlacementDoesNotConsumeTheMainRouteRandomnessAndRetryRecreatesIt()
    {
        var encounter = Create(19); var legacy = Create(19, false);
        Advance(encounter, 103); Advance(legacy, 103);
        var position = encounter.SourceSanctityThordanPosition;
        Assert.That(encounter.PinnedSanctityClockwise, Is.EqualTo(legacy.PinnedSanctityClockwise));
        encounter.Retry();
        Assert.That(encounter.SourceSanctityThordanPosition, Is.Null);
        encounter.SetPaused(false); Advance(encounter, 103);
        Assert.That(encounter.SourceSanctityThordanPosition, Is.EqualTo(position));
        encounter.SelectPhase(Phase.P3Nidhogg);
        Assert.That(encounter.SourceSanctityThordanPosition, Is.Null);
    }

    [Test]
    public void LegacyKeepsItsOriginalPositionAndDoesNotGainTheNewActions()
    {
        var encounter = Create(19, false); Advance(encounter, 171);
        Assert.That(encounter.FindActor("BossP2").Position, Is.EqualTo(new Vec2()));
        Assert.That(encounter.SourceSanctityThordanPosition, Is.Null);
        Assert.That(encounter.Cues.Any(cue => cue.Kind is "ThordanDeparture" or "ThordanWalkIn"), Is.False);
    }

    private static DsrEncounter Create(int seed, bool source = true)
    {
        var encounter = new DsrEncounter(seed, sanctityProfile: SanctityRouteProfile.PinnedAsuRoutes, sourcePureHeart: source)
            { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false };
        encounter.SelectPhase(Phase.P2Thordan); encounter.SetPaused(false); return encounter;
    }

    private static void Advance(DsrEncounter encounter, float at)
    {
        var remaining = 10000;
        while (encounter.Time < at) { Assert.That(remaining--, Is.Positive); encounter.Advance(.025f); }
    }
}
