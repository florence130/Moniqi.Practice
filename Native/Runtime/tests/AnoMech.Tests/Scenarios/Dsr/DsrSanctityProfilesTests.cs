using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrSanctityProfilesTests
{
    [TestCase(1)] [TestCase(19)] [TestCase(2026)] [TestCase(343446667)] [TestCase(8675309)]
    public void PinnedRoutesUseBothOriginalFourPointPathsAndDoNotShiftOtherRandomDecisions(int seed)
    {
        var legacy=Run(seed,SanctityRouteProfile.LegacyPractice);var pinned=Run(seed,SanctityRouteProfile.PinnedAsuRoutes);
        Assert.That(legacy.Encounter.PinnedSanctityClockwise,Is.Null);
        Assert.That(pinned.Encounter.PinnedSanctityRoutes,Has.Count.EqualTo(2));
        var sign=pinned.Encounter.PinnedSanctityClockwise!.Value?1f:-1f;
        Vec2[] expected=[new(5*sign,0),new(0,21),new(-19.4f*sign,-8),new(14.8f*sign,-14.8f)];
        var routes=pinned.Encounter.PinnedSanctityRoutes;
        Assert.That(routes[0].Oid,Is.EqualTo(0x3139));Assert.That(routes[1].Oid,Is.EqualTo(0x3158));
        for(var i=0;i<4;i++)
        {
            Assert.That(Vec2.Distance(routes[0].Points[i],expected[i]),Is.LessThan(.0001));
            Assert.That(Vec2.Distance(routes[1].Points[i],expected[i]*-1),Is.LessThan(.0001));
        }
        var charges=pinned.Hazards.Where(h=>h.ActionId==25570).ToArray();Assert.That(charges,Has.Length.EqualTo(6));
        foreach(var route in routes)
        {
            var own=charges.Where(h=>h.ActorKey==route.ActorKey).ToArray();Assert.That(own,Has.Length.EqualTo(3));
            for(var i=0;i<3;i++)
            {
                Assert.That(Vec2.Distance(own[i].Origin,route.Points[i]),Is.LessThan(.0001));
                Assert.That(Vec2.Distance(own[i].Origin+Vec2.Direction(own[i].Facing)*own[i].Length,route.Points[i+1]),Is.LessThan(.0001));
                Assert.That(own[i].Resolve,Is.EqualTo(109.9f+i*2.1f).Within(.001));Assert.That(own[i].HalfWidth,Is.EqualTo(3));
            }
        }
        Assert.That(pinned.Hazards.Count(h=>h.ActionId==25295),Is.EqualTo(18));
        Assert.That(pinned.Hazards.Where(h=>h.ActionId is not (25570 or 25295)).Select(Key),Is.EqualTo(legacy.Hazards.Where(h=>h.ActionId is not (25570 or 25295)).Select(Key)),"The earlier one-time choice must not shift targets, meteor/tower geometry, or later broad-swing branches.");
        Assert.That(pinned.Hazards.Where(h=>h.ActionId==25570).Select(Key),Is.Not.EqualTo(legacy.Hazards.Where(h=>h.ActionId==25570).Select(Key)));
    }

    [Test]
    public void TheProfilesProduceDifferentRealChargeCollisionChecksRatherThanOnlyMetadata()
    {
        var legacy=Run(19,SanctityRouteProfile.LegacyPractice);var pinned=Run(19,SanctityRouteProfile.PinnedAsuRoutes);
        var old=legacy.Hazards.Where(h=>h.ActionId==25570&&Math.Abs(h.Resolve-109.9f)<.001).ToArray();
        var current=pinned.Hazards.Where(h=>h.ActionId==25570&&Math.Abs(h.Resolve-109.9f)<.001).ToArray();
        Assert.That(Enumerable.Range(-20,41).SelectMany(x=>Enumerable.Range(-20,41).Select(z=>new Vec2(x,z))).Any(p=>old.Any(h=>h.Contains(p))!=current.Any(h=>h.Contains(p))),Is.True);
    }

    [Test]
    public void SelectionIsExplicitDefaultLegacyAndRetryClearsOnlyTheCurrentRoll()
    {
        Assert.That(new DsrEncounter().SanctityProfile,Is.EqualTo(SanctityRouteProfile.LegacyPractice));
        Assert.That(DsrDuty.Starts.Count(p=>p.Id=="P2Thordan"),Is.EqualTo(1));
        Assert.That(DsrDuty.TryParsePreset("P2Thordan",out var phase,out var old),Is.True);Assert.That(phase,Is.EqualTo(DsrStart.P2Thordan));Assert.That(old,Is.EqualTo(SanctityRouteProfile.LegacyPractice));
        Assert.That(DsrDuty.TryParsePreset("P2Thordan:PinnedAsuRoutes",out phase,out var selected),Is.True);Assert.That(selected,Is.EqualTo(SanctityRouteProfile.PinnedAsuRoutes));
        Assert.That(DsrDuty.TryParsePreset("P2Thordan:pinnedasuroutes",out _,out _),Is.False);
        var run=Run(19,selected);var first=run.Encounter.PinnedSanctityClockwise;
        run.Encounter.Retry();Assert.That(run.Encounter.SanctityProfile,Is.EqualTo(selected));Assert.That(run.Encounter.PinnedSanctityClockwise,Is.Null);
        run.Encounter.SetPaused(false);run.Encounter.Advance(10);Assert.That(run.Encounter.PinnedSanctityClockwise,Is.Null);
        while(run.Encounter.Time<102)run.Encounter.Advance(.05f);Assert.That(run.Encounter.PinnedSanctityClockwise,Is.EqualTo(first));
    }

    private static string Key(Hazard h)=>FormattableString.Invariant($"{h.ActionId}|{h.Shape}|{h.TargetSlot}|{h.Start:R}|{h.Resolve:R}|{h.Origin.X:R}|{h.Origin.Y:R}|{h.Facing:R}|{h.Radius:R}|{h.HalfWidth:R}|{h.Length:R}");
    private static (DsrEncounter Encounter,List<Hazard> Hazards) Run(int seed,SanctityRouteProfile profile)
    {
        var e=new DsrEncounter(seed,sanctityProfile:profile){ProtectedPractice=true,TrainingAssist=false,EnableNominalAutoAttacks=false};e.SelectPhase(Phase.P2Thordan);e.SetPaused(false);
        var known=new HashSet<Hazard>();var hazards=new List<Hazard>();
        while(e.Time<197.1f){e.Advance(.05f);foreach(var h in e.Hazards.Where(known.Add))hazards.Add(h);}
        return(e,hazards);
    }
}
