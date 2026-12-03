using AnoMech.Scenarios.Dsr.Rules;
using AnoMech.Scenarios.Dsr;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AnoMech.Tests;

public sealed class DsrWrothSourceRulesTests
{
    [Test]
    public void BothUnmarkedPartnersMayExchangeTheirWhiteCircles()
    {
        var e=Prepare();Place(e,true);var before=e.Failures.Count;e.Advance(.4f);
        Assert.That(e.Failures.Skip(before).Where(f=>f.Reason.Contains("缠绕之炎")||f.Reason.Contains("散开之炎")),Is.Empty);
    }
    [TestCase(.05f)] [TestCase(.7f)]
    public void OriginalPartnerAssignmentRemainsLegalWithEitherFrameStep(float dt)
    {
        var e=Prepare();Place(e,false);var before=e.Failures.Count;e.Advance(dt);
        while(e.Time<107.1f)e.Advance(dt);
        Assert.That(e.Failures.Skip(before).Where(IsFlameFailure),Is.Empty);
        Assert.That(e.Cues.Count(c=>c.Kind=="Resolve"&&c.ActionId is 29739 or 29740),Is.EqualTo(6));
    }
    [Test]
    public void ASpreadHolderInsideAWhiteCircleIsRejectedWithItsActualHitStillRecorded()
    {
        var e=Prepare();Place(e,false);var stack=e.Hazards.First(h=>h.ActionId==29740);var spread=e.Hazards.First(h=>h.ActionId==29739);
        e.SetPlayerPosition(spread.TargetSlot,e.Party[stack.TargetSlot].Position);var before=e.Failures.Count;e.Advance(.4f);
        Assert.That(e.Failures.Skip(before).Any(f=>f.Slot==spread.TargetSlot&&f.Reason.Contains("散开状态")),Is.True);
        Assert.That(stack.ResolvedHitSlots,Does.Contain(spread.TargetSlot));
    }
    [TestCase(true)] [TestCase(false)]
    public void BothStacksRejectSharedSoakersEvenWhenTheFirstStrictFailureKillsThem(bool protect)
    {
        var e=Prepare();Place(e,false);var stacks=e.Hazards.Where(h=>h.ActionId==29740).ToArray();
        var slots=e.Party.Where(p=>(stacks[0].AllowedMask&(1<<p.Slot))!=0).Select(p=>p.Slot).ToArray();
        foreach(var slot in slots)e.SetPlayerPosition(slot,new Vec2(12,0));
        e.ProtectedPractice=protect;var before=e.Failures.Count;e.Advance(.4f);
        Assert.That(e.Failures.Skip(before).Count(f=>f.Reason.Contains("同时承接两个")),Is.EqualTo(4));
        Assert.That(stacks[0].ResolvedHitSlots,Is.EquivalentTo(slots));Assert.That(stacks[1].ResolvedHitSlots,Is.EquivalentTo(slots));
        Assert.That(e.Cues.Count(c=>c.Kind=="Resolve"&&c.ActionId is 29739 or 29740),Is.EqualTo(6));
        Assert.That(e.Failed,Is.EqualTo(!protect));
    }
    [TestCase(1)] [TestCase(3)]
    public void ExistingPracticeMinimumAndTwoPersonCapAreRetained(int count)
    {
        var e=Prepare();Place(e,false);var stack=e.Hazards.First(h=>h.ActionId==29740);var original=e.WrothNavigationMask(stack);
        var partner=e.Party.Single(p=>p.Slot!=stack.TargetSlot&&(original&(1<<p.Slot))!=0);
        if(count==1)e.SetPlayerPosition(partner.Slot,new Vec2(0,20));
        else{var other=e.Party.First(p=>(stack.AllowedMask&(1<<p.Slot))!=0&&(original&(1<<p.Slot))==0);e.SetPlayerPosition(other.Slot,e.Party[stack.TargetSlot].Position);}
        var before=e.Failures.Count;e.Advance(.4f);Assert.That(e.Failures.Skip(before).Any(f=>f.Reason.Contains("人数错误")),Is.True);
    }
    [Test]
    public void DeadHoldersCancelOnlyTheirOwnOriginalResolveAndRetryClearsTheOldEligibilityObjects()
    {
        var e=Prepare();Place(e,false);var h=e.Hazards.First(h=>h.ActionId==29740);e.Party[h.TargetSlot].Alive=false;e.Advance(.4f);
        Assert.That(e.Cues.Any(c=>c.Kind=="Resolve"&&ReferenceEquals(c.AssociatedHazard,h)),Is.False);
        Assert.That(e.Cues.Count(c=>c.Kind=="Resolve"&&c.ActionId is 29739 or 29740),Is.EqualTo(5));
        e.Retry();Assert.That(e.WrothNavigationMask(h),Is.EqualTo(h.AllowedMask));
    }
    [TestCase(1)] [TestCase(7)] [TestCase(19)] [TestCase(73)] [TestCase(2026)] [TestCase(343446667)]
    public void EligibilityDoesNotChangeOriginalAssignmentNavigationOrRandomSelection(int seed)
    {
        DsrEncounter Make(WrothFlameProfile profile){var e=new DsrEncounter(seed,wrothProfile:profile){ProtectedPractice=true,TrainingAssist=false,EnableNominalAutoAttacks=false};e.SelectPhase(Phase.P6Dragons);e.SetPaused(false);while(e.Time<100)e.Advance(.05f);return e;}
        var old=Make(WrothFlameProfile.LegacyPractice);var current=Make(WrothFlameProfile.PinnedWrothFlames);
        Assert.That(DsrWrothFlameRoles.Plan(current),Is.EquivalentTo(DsrWrothFlameRoles.Plan(old)));
        Assert.That(current.Hazards.Select(h=>(h.ActionId,h.Resolve,h.TargetSlot,h.Radius,h.Origin)),Is.EqualTo(old.Hazards.Select(h=>(h.ActionId,h.Resolve,h.TargetSlot,h.Radius,h.Origin))));
    }
    [TestCase(1,"990A5F483581EE748252CC2BAD25CA5A5D66C8369ADEA2D9BD9DA7A7C26CDEF8")]
    [TestCase(7,"1AC892F20AF63AAE52C846D773347A709A9DB4FEC73BB57D4B6472D3AD4D83C0")]
    [TestCase(19,"8679712F9745374D01564B30E2E79F1F1247B20581287E0AA476808F442E9F9F")]
    [TestCase(73,"830F27C6F24841CE25C4CEC47E3876CA9C86EF52A90FE160AC0E899F67721974")]
    [TestCase(2026,"414F9B0E0EBFCE44AF1F23CBC040B78F770C8279004A20A77C24D647883C8529")]
    [TestCase(343446667,"3F83F3E2501B865DBE7057941A4C68352A35DB3270A38E8F648C223B253468D0")]
    public void EntireLegacyP6HazardTraceMatchesFrozen62IncludingInterleavedRandomChoices(int seed,string expected)
    {
        var e=new DsrEncounter(seed){ProtectedPractice=true,TrainingAssist=false,EnableNominalAutoAttacks=false};e.SelectPhase(Phase.P6Dragons);e.SetPaused(false);
        var known=new HashSet<Hazard>();var rows=new List<string>();
        string V(object v)=>v is float f?f.ToString("R",CultureInfo.InvariantCulture):Convert.ToString(v,CultureInfo.InvariantCulture)!;
        while(e.Time<202){e.Advance(.05f);foreach(var h in e.Hazards.Where(known.Add))rows.Add(string.Join('|',new object[]{h.ActionId,h.Shape,h.Start,h.Resolve,h.TargetSlot,h.Origin.X,h.Origin.Y,h.Facing,h.RequiredCount,h.AllowedMask,h.MaxCount}.Select(V)));}
        Assert.That(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(';',rows)))),Is.EqualTo(expected));
    }
    internal static bool IsFlameFailure(Failure f)=>f.Reason.Contains("缠绕之炎")||f.Reason.Contains("散开之炎");
    internal static DsrEncounter Prepare()
    {
        var e=new DsrEncounter(2026,wrothProfile:WrothFlameProfile.PinnedWrothFlames){ProtectedPractice=true,TrainingAssist=false,EnableNominalAutoAttacks=false};
        e.SelectPhase(Phase.P6Dragons);e.SetPaused(false);while(e.Time<106.7f)e.Advance(.05f);
        foreach(var h in e.Hazards.Where(h=>h.ActionId is not(29739 or 29740)))h.Resolved=true;
        return e;
    }
    internal static void Place(DsrEncounter e,bool swap)
    {
        var spreads=e.Hazards.Where(h=>h.ActionId==29739).OrderBy(h=>h.TargetSlot).ToArray();
        var stacks=e.Hazards.Where(h=>h.ActionId==29740).OrderBy(h=>h.TargetSlot).ToArray();
        for(var i=0;i<4;i++)e.SetPlayerPosition(spreads[i].TargetSlot,new Vec2(-15,-18+i*12));
        for(var i=0;i<2;i++)
        {
            e.SetPlayerPosition(stacks[i].TargetSlot,new Vec2(12,i==0?-8:8));
            var partner=e.Party.Single(p=>p.Slot!=stacks[i].TargetSlot&&(e.WrothNavigationMask(stacks[i])&(1<<p.Slot))!=0);
            e.SetPlayerPosition(partner.Slot,new Vec2(12,(swap?1-i:i)==0?-8:8));
        }
    }
}
