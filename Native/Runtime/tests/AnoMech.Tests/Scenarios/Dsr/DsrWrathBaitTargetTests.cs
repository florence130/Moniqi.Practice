using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrWrathBaitTargetTests
{
    [TestCase(1)] [TestCase(19)] [TestCase(73)] [TestCase(2026)]
    public void SourceSelectsEligibleRecipientsOnceAndEachGroundCastSnapshotsTheirCurrentPosition(int seed)
    {
        var e=Create(seed,true);Advance(e,60.3f);
        foreach(var member in e.Party){member.StatusStacks.Clear();member.StatusExpires.Clear();}
        var marked=e.PinnedWrathPlan!.Tethered.Append(e.PinnedWrathPlan.Defamation).ToArray();
        var vulnerable=Enumerable.Range(0,8).First(slot=>!marked.Contains(slot)&&!e.WrathLightningApplied.Contains(slot));
        e.ObserveStatus(vulnerable,2941,1,20);
        var additionalLightning=marked.First(slot=>!e.WrathLightningApplied.Contains(slot));e.ObserveStatus(additionalLightning,2833,1,20);
        Advance(e,60.5f);
        var green=e.Hazards.Single(h=>h.ActionId==27533).TargetSlot;
        Assert.That(marked,Does.Not.Contain(green));Assert.That(e.Party[green].Alive,Is.True);
        var observed=new HashSet<Hazard>();var puddles=new List<Hazard>();
        while(e.Time<71)
        {
            foreach(var member in e.Party)member.Position=new Vec2(member.Slot*20+e.Time,100+e.Time);
            e.Advance(.025f);
            foreach(var h in e.Hazards.Where(h=>h.ActionId is 25573 or 27537&&observed.Add(h)))
            {
                puddles.Add(h);Assert.That(h.BaitedSlot,Is.InRange(0,7));
                Assert.That(h.Origin.X,Is.EqualTo(e.Party[h.BaitedSlot].Position.X).Within(.001));
                Assert.That(h.Origin.Y,Is.EqualTo(e.Party[h.BaitedSlot].Position.Y).Within(.001));
            }
        }
        var liquid=puddles.Where(h=>h.ActionId==27537).ToArray();var altar=puddles.Where(h=>h.ActionId==25573).ToArray();
        Assert.That(liquid,Has.Length.EqualTo(5));Assert.That(altar,Has.Length.EqualTo(4));
        var liquidSlot=liquid.Select(h=>h.BaitedSlot).Distinct().Single();var altarSlot=altar.Select(h=>h.BaitedSlot).Distinct().Single();
        Assert.That(marked.Append(green),Does.Not.Contain(liquidSlot));Assert.That(liquidSlot,Is.Not.EqualTo(vulnerable));
        Assert.That(marked.Append(green),Does.Contain(altarSlot));Assert.That(altarSlot,Is.Not.EqualTo(additionalLightning));
        Assert.That(e.WrathLightningApplied,Does.Not.Contain(liquidSlot));Assert.That(e.WrathLightningApplied,Does.Not.Contain(altarSlot));
        Assert.That(liquid.Select(h=>h.Origin).Distinct().Count(),Is.EqualTo(5));
        Assert.That(altar.Select(h=>h.Origin).Distinct().Count(),Is.EqualTo(4));
        Assert.That(liquid.All(h=>!h.FollowTarget&&Math.Abs(h.Resolve-h.Start-1.1f)<.001f),Is.True);
        Assert.That(altar.All(h=>!h.FollowTarget&&Math.Abs(h.Resolve-h.Start-4)<.001f),Is.True);
    }

    [Test]
    public void SourceCannotFabricateAnEligibleTargetAndNeverRetargetsAfterTheOriginalRecipientDies()
    {
        var e=Create(19,true);Advance(e,60.3f);
        foreach(var m in e.Party){m.StatusStacks.Clear();m.StatusExpires.Clear();e.ObserveStatus(m.Slot,2833,1,20);}
        Advance(e,70.5f);Assert.That(e.Cues.Any(c=>c.ActionId is 25573 or 27537),Is.False);
        e=Create(19,true);Advance(e,60.3f);
        foreach(var m in e.Party){m.StatusStacks.Clear();m.StatusExpires.Clear();}
        Advance(e,63.5f);var first=e.Hazards.Where(h=>h.ActionId is 25573 or 27537).ToArray();
        Assert.That(first,Has.Length.EqualTo(2));Assert.That(first.Select(h=>h.BaitedSlot).Distinct().Count(),Is.EqualTo(2));
        foreach(var h in first){e.Party[h.BaitedSlot].Alive=false;e.Party[h.BaitedSlot].HP=0;}Advance(e,71);
        Assert.That(e.Cues.Count(c=>c.Kind=="Resolve"&&c.ActionId is 25573 or 27537),Is.EqualTo(2));
    }

    [Test]
    public void LegacyRetainsTheFourDifferentAltarSlotsAndSourceChangesDoNotMoveLaterRandomRolls()
    {
        foreach(var source in new[]{false,true})
        {
            var e=Create(19,source);Advance(e,60.3f);foreach(var m in e.Party){m.StatusStacks.Clear();m.StatusExpires.Clear();}
            var seen=new HashSet<Hazard>();var altar=new List<Hazard>();
            while(e.Time<71){e.Advance(.025f);foreach(var h in e.Hazards.Where(h=>h.ActionId==25573&&seen.Add(h)))altar.Add(h);}
            if(!source){Assert.That(altar,Has.Count.EqualTo(4));Assert.That(altar.All(h=>h.BaitedSlot==-1),Is.True);Assert.That(altar.Select(h=>h.Origin),Is.EqualTo(new[]{0,2,4,6}.Select(slot=>e.Party[slot].Position)));}
        }
        var legacy=Create(19,false);var next=Create(19,true);Advance(legacy,138.6f);Advance(next,138.6f);
        Assert.That(next.Party.Where(m=>m.Doom).Select(m=>m.Slot),Is.EqualTo(legacy.Party.Where(m=>m.Doom).Select(m=>m.Slot)));
    }

    [TestCase(false)] [TestCase(true)]
    public void PhaseSelectionAndRetryCancelTheRemainingGroundSnapshots(bool retry)
    {
        var e=Create(19,true);Advance(e,63.5f);
        if(retry)e.Retry();else e.SelectPhase(Phase.P6Dragons);
        e.SetPaused(false);Advance(e,10);
        Assert.That(e.Hazards.Any(h=>h.ActionId is 25573 or 27537),Is.False);
        Assert.That(e.Cues.Any(c=>c.ActionId is 25573 or 27537),Is.False);
    }

    [Test]
    public void GreenCanOverlapLightningButCannotSelectAnOriginalMarkedOrDeadPlayer()
    {
        var e=Create(19,true);Advance(e,60.3f);var marked=e.PinnedWrathPlan!.Tethered.Append(e.PinnedWrathPlan.Defamation).ToHashSet();
        var only=Enumerable.Range(0,8).First(slot=>!marked.Contains(slot));
        foreach(var m in e.Party.Where(m=>!marked.Contains(m.Slot)&&m.Slot!=only)){m.Alive=false;m.HP=0;}
        e.ObserveStatus(only,2833,1,20);Advance(e,60.5f);
        Assert.That(e.Hazards.Single(h=>h.ActionId==27533).TargetSlot,Is.EqualTo(only));
        Advance(e,70);Assert.That(e.Cues.Any(c=>c.ActionId==27537),Is.False);
    }

    [Test]
    public void MissingLivingGreenCandidateCreatesNoFabricatedBait()
    {
        var e=Create(19,true);Advance(e,60.3f);var marked=e.PinnedWrathPlan!.Tethered.Append(e.PinnedWrathPlan.Defamation).ToHashSet();
        foreach(var m in e.Party.Where(m=>!marked.Contains(m.Slot))){m.Alive=false;m.HP=0;}
        Advance(e,60.5f);Assert.That(e.Hazards.Any(h=>h.ActionId==27533),Is.False);
    }

    private static DsrEncounter Create(int seed,bool source)
    {
        var e=new DsrEncounter(seed,wrathProfile:WrathProfile.PinnedFirstTrio,sourcePureHeart:source){ProtectedPractice=true,TrainingAssist=false,EnableNominalAutoAttacks=false};
        e.SelectPhase(Phase.P5Thordan);e.SetPaused(false);return e;
    }
    private static void Advance(DsrEncounter e,float until){while(e.Time<until)e.Advance(Math.Min(.025f,until-e.Time));}
}
