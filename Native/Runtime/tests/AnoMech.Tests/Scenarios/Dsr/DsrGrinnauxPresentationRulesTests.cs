using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrGrinnauxPresentationRulesTests
{
    [Test]
    public void TeleportStartsFromTheOldPositionAndPlacementPrecedesTheFirstSlashCast()
    {
        var encounter = Create(); Advance(encounter, 35.8f);
        var teleport = encounter.Cues.Single(cue => cue.ActionId == 25321);
        Assert.That(teleport.Kind, Is.EqualTo("GrinnauxTeleport"));
        Assert.That(teleport.SourceActorOID, Is.EqualTo(0x313A));
        Assert.That(teleport.Position, Is.EqualTo(new Vec2()));
        Assert.That(teleport.ReleaseAt, Is.EqualTo(37.9f));
        Assert.That(encounter.FindActor("SerGrinnaux").Position, Is.EqualTo(new Vec2(5, 0)));
        Assert.That(encounter.SourceGrinnauxRelocating, Is.True);
        Advance(encounter, 38);
        var placement = encounter.Cues.Single(cue => cue.Kind == "ActorPlacement" && cue.ActorKey == "SerGrinnaux");
        var cast = encounter.Cues.Single(cue => cue.Kind == "CastStart" && cue.ActionId == 25302);
        Assert.That(encounter.Cues.IndexOf(placement), Is.LessThan(encounter.Cues.IndexOf(cast)));
        Assert.That(encounter.FindActor("SerGrinnaux").Position, Is.EqualTo(new Vec2()));
        Assert.That(encounter.SourceGrinnauxRelocating, Is.False);
        Advance(encounter, 42);
        Assert.That(encounter.Hazards.Where(h => h.ActionId is 25303 or 25582).All(h => h.Origin.Length < .001f), Is.True);
    }

    [Test]
    public void TheSecondSlashHasItsOwnVisualBeforeItsOriginalDamageCue()
    {
        var encounter = Create(); Advance(encounter, 52);
        var visual = encounter.Cues.Single(cue => cue.ActionId == 25365);
        var second = encounter.Cues.Where(cue => cue.Kind == "Resolve" && cue.ActionId == 25582).Last();
        Assert.That(visual.Kind, Is.EqualTo("GrinnauxSecondSlash"));
        Assert.That(visual.SourceActorOID, Is.EqualTo(0x313A));
        Assert.That(visual.Position, Is.EqualTo(new Vec2()));
        Assert.That(visual.At, Is.EqualTo(49.9f).Within(.03f));
        Assert.That(visual.ReleaseAt, Is.EqualTo(51.1f));
        Assert.That(second.At - visual.At, Is.EqualTo(1.2f).Within(.03f));
        Assert.That(encounter.Cues.Count(cue => cue.Kind == "Resolve" && cue.ActionId is 25303 or 25582), Is.EqualTo(10));
    }

    [Test]
    public void RetryAndPhaseChangeClearRelocationWithoutReplayingOldActions()
    {
        var encounter = Create(); Advance(encounter, 35.8f);
        Assert.That(encounter.SourceGrinnauxRelocating, Is.True);
        encounter.Retry();
        Assert.That(encounter.SourceGrinnauxRelocating, Is.False);
        Assert.That(encounter.Cues.Select(cue => cue.Kind), Is.EqualTo(new[] { "Phase" }));
        encounter.SetPaused(false); Advance(encounter, 35.8f);
        Assert.That(encounter.Cues.Count(cue => cue.ActionId == 25321), Is.EqualTo(1));
        encounter.SelectPhase(Phase.P2Thordan); encounter.SetPaused(false); Advance(encounter, 52);
        Assert.That(encounter.SourceGrinnauxRelocating, Is.False);
        Assert.That(encounter.Cues.Any(cue => cue.Kind is "GrinnauxTeleport" or "GrinnauxSecondSlash"), Is.False);
    }

    [Test]
    public void LegacyProfileKeepsItsOriginalPlacementAndVisualSelection()
    {
        var encounter = Create(false); Advance(encounter, 52);
        Assert.That(encounter.FindActor("SerGrinnaux").Position, Is.EqualTo(new Vec2(5, 0)));
        Assert.That(encounter.Cues.Any(cue => cue.ActionId is 25321 or 25365), Is.False);
        Assert.That(encounter.SourceGrinnauxRelocating, Is.False);
    }

    [Test]
    public void ACoarseAdvanceKeepsPlacementButMarksQueuedVisualsPastTheirPresentationDeadline()
    {
        var encounter = Create();
        for (var frame = 0; frame < 4; ++frame) encounter.Advance(10);
        var teleport = encounter.Cues.Single(cue => cue.ActionId == 25321);
        Assert.That(encounter.Time, Is.GreaterThan(teleport.ReleaseAt));
        Assert.That(encounter.SourceGrinnauxRelocating, Is.False);
        Assert.That(encounter.FindActor("SerGrinnaux").Position, Is.EqualTo(new Vec2()));
        encounter.Advance(10); encounter.Advance(3);
        var second = encounter.Cues.Single(cue => cue.ActionId == 25365);
        Assert.That(encounter.Time, Is.GreaterThan(second.ReleaseAt));
    }

    private static DsrEncounter Create(bool source = true)
    {
        var encounter = new DsrEncounter(19, sourcePureHeart: source)
            { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false };
        encounter.SetPaused(false); return encounter;
    }

    private static void Advance(DsrEncounter encounter, float at)
    {
        var remaining = 6000;
        while (encounter.Time < at) { Assert.That(remaining--, Is.Positive); encounter.Advance(.025f); }
    }
}
