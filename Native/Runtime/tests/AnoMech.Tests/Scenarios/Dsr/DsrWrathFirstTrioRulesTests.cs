using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dsr.Rules;
namespace AnoMech.Tests;
public sealed class DsrWrathFirstTrioRulesTests
{
    [TestCase(1)] [TestCase(19)] [TestCase(73)] [TestCase(2026)] [TestCase(343446667)]
    public void EarlySignalsAndActualTwoThunderstruckHoldersDriveOriginalBurstWithoutMovingLaterSeedRolls(int seed)
    {
        var e=Create(seed);Advance(e,49.9f);var p=e.PinnedWrathPlan!;
        Assert.That(p.Tethered,Has.Length.EqualTo(2));Assert.That(p.Tethered.Append(p.Defamation).Distinct().Count(),Is.EqualTo(3));Assert.That(p.Lightning.Distinct().Count(),Is.EqualTo(2));
        Assert.That(e.Hazards.Any(h=>h.ActionId is 27530 or 27531 or 29346),Is.False);Advance(e,50.1f);
        Assert.That(e.WrathSignalsVisible,Is.True);Assert.That(e.Hazards.Count(h=>h.ActionId==27531),Is.EqualTo(1));Assert.That(e.Hazards.Single(h=>h.ActionId==27531).Resolve,Is.EqualTo(56.11f).Within(.001));
        Advance(e,53.6f);Assert.That(e.Party.Any(m=>m.StatusStacks.ContainsKey(2833)),Is.False);Advance(e,53.8f);
        Assert.That(e.Party.Where(m=>m.StatusStacks.ContainsKey(2833)).Select(m=>m.Slot),Is.EquivalentTo(p.Lightning));
        Assert.That(p.Lightning.All(slot=>Math.Abs(e.Party[slot].StatusExpires[2833]-68.6f)<.001),Is.True);
        Advance(e,68.7f);Assert.That(e.Hazards.Where(h=>h.ActionId==27536).Select(h=>h.TargetSlot),Is.EquivalentTo(p.Lightning));
        Assert.That(e.Party.Any(m=>m.StatusStacks.ContainsKey(2833)),Is.False);
        var legacy=Create(seed,WrathProfile.LegacyPractice);Advance(legacy,138.6f);Advance(e,138.6f);
        bool Stable(Hazard h)=>h.ActionId is not(27530 or 27531 or 29346 or 27536);
        string Key(Hazard h)=>FormattableString.Invariant($"{h.ActionId}|{h.TargetSlot}|{h.Resolve:R}|{h.Origin.X:R}|{h.Origin.Y:R}");
        string[] Trace(WrathProfile profile)
        {
            var encounter=Create(seed,profile);var seen=new HashSet<Hazard>();var retained=new List<Hazard>();
            while(encounter.Time<138.6f){encounter.Advance(.05f);foreach(var hazard in encounter.Hazards.Where(seen.Add))retained.Add(hazard);}
            return retained.Where(Stable).Select(Key).ToArray();
        }
        Assert.That(Trace(WrathProfile.PinnedFirstTrio),Is.EqualTo(Trace(WrathProfile.LegacyPractice)));
        Assert.That(e.Party.Where(m=>m.Doom).Select(m=>m.Slot),Is.EqualTo(legacy.Party.Where(m=>m.Doom).Select(m=>m.Slot)));
    }

    [Test]
    public void SafeSourceChargeAndLeapOrderingSurvivesThenMagicVulnerabilityMakesOverlapFail()
    {
        var e=Create(19);Advance(e,50.1f);var p=e.PinnedWrathPlan!;PlaceSafe(e,p);e.ProtectedPractice=false;Advance(e,56.215f);
        Assert.That(e.Failed,Is.False,string.Join(";",e.Failures.Select(f=>f.Reason)));Assert.That(p.Tethered.All(slot=>e.Party[slot].StatusStacks.ContainsKey(2941)),Is.True);
        e.Party[p.Defamation].Position=e.Party[p.Tethered[0]].Position;Advance(e,56.3f);
        Assert.That(e.Failed,Is.True);Assert.That(e.Failures.Any(f=>f.Slot==p.Tethered[0]&&f.Reason.Contains("带魔法易伤")),Is.True);
    }

    [Test]
    public void LeapCollateralWithoutPriorMagicVulnerabilityGainsBothStatusesWithoutInventedHpLoss()
    {
        var e=Create(19);Advance(e,50.1f);var p=e.PinnedWrathPlan!;PlaceSafe(e,p);e.ProtectedPractice=false;Advance(e,56.6f);
        Assert.That(e.Failed,Is.False,string.Join(";",e.Failures.Select(f=>f.Reason)));
        var collateral=Enumerable.Range(0,8).First(slot=>!p.Tethered.Contains(slot)&&slot!=p.Defamation);
        Assert.That(e.Party[collateral].StatusStacks.Keys,Does.Contain(2940));Assert.That(e.Party[collateral].StatusStacks.Keys,Does.Contain(2941));Assert.That(e.Party[collateral].HP,Is.EqualTo(100));
    }

    [TestCase(false)] [TestCase(true)]
    public void OnlyDoubleLightningContactsFailAndProtectedModeRecordsWithoutKilling(bool protectedMode)
    {
        var e=Create(19);Advance(e,68.5f);var p=e.PinnedWrathPlan!;
        foreach(var member in e.Party)member.Position=new Vec2(0,15);
        e.Party[p.Lightning[0]].Position=new Vec2(-12,0);e.Party[p.Lightning[1]].Position=new Vec2(12,0);
        var collateral=Enumerable.Range(0,8).First(slot=>!p.Lightning.Contains(slot));e.Party[collateral].Position=new Vec2(-12,0);
        var count=e.Failures.Count;Advance(e,68.7f);Assert.That(e.Failures.Skip(count).Any(f=>f.Reason.Contains("雷光链")),Is.False);
        e=Create(19);Advance(e,68.5f);p=e.PinnedWrathPlan!;foreach(var member in e.Party)member.Position=new Vec2(0,0);
        count=e.Failures.Count;e.ProtectedPractice=protectedMode;Advance(e,68.7f);
        Assert.That(e.Failures.Skip(count).Any(f=>f.Reason.Contains("重复承接两次")),Is.True);
        Assert.That(e.Failed,Is.EqualTo(!protectedMode));if(protectedMode)Assert.That(e.Party.All(m=>m.Alive&&m.HP==100),Is.True);
    }

    [Test]
    public void DeadOriginalLightningTargetIsNotReselectedAndCannotProduceABurst()
    {
        var e=Create(19);Advance(e,54);var p=e.PinnedWrathPlan!;var dead=p.Lightning[0];e.Party[dead].Alive=false;e.Party[dead].HP=0;Advance(e,69);
        Assert.That(e.Cues.Any(c=>c.Kind=="Resolve"&&c.ActionId==27536&&c.TargetSlot==dead),Is.False);
        Assert.That(e.Cues.Count(c=>c.Kind=="Resolve"&&c.ActionId==27536),Is.EqualTo(1));
    }

    [Test]
    public void LegacyDefaultAndRetryRemainExplicitAndClearOnlyCurrentProfileState()
    {
        var old=Create(19,WrathProfile.LegacyPractice);Advance(old,54);Assert.That(old.PinnedWrathPlan,Is.Null);Assert.That(old.Party.Any(p=>p.StatusStacks.ContainsKey(2833)),Is.False);
        Assert.That(old.Hazards.Any(h=>h.ActionId==27531),Is.False);Assert.That(new DsrEncounter().WrathProfile,Is.EqualTo(WrathProfile.LegacyPractice));
        var e=Create(19);Advance(e,54);var p=e.PinnedWrathPlan!;e.Retry();Assert.That(e.PinnedWrathPlan,Is.Null);Assert.That(e.WrathProfile,Is.EqualTo(WrathProfile.PinnedFirstTrio));e.SetPaused(false);Advance(e,54);
        Assert.That(e.PinnedWrathPlan!.Tethered,Is.EqualTo(p.Tethered));Assert.That(e.PinnedWrathPlan.Lightning,Is.EqualTo(p.Lightning));
    }

    internal static DsrEncounter Create(int seed,WrathProfile profile=WrathProfile.PinnedFirstTrio)
    {var e=new DsrEncounter(seed,wrathProfile:profile){ProtectedPractice=true,TrainingAssist=false,EnableNominalAutoAttacks=false};e.SelectPhase(Phase.P5Thordan);e.SetPaused(false);return e;}
    internal static void Advance(DsrEncounter e,float time){while(e.Time<time&&!e.Failed)e.Advance(Math.Min(.05f,time-e.Time));}
    private static void PlaceSafe(DsrEncounter e,WrathFirstTrioPlan p)
    {
        Vec2 Rotate(Vec2 point)=>new(point.X*MathF.Cos(p.Bearing)-point.Y*MathF.Sin(p.Bearing),point.X*MathF.Sin(p.Bearing)+point.Y*MathF.Cos(p.Bearing));
        foreach(var member in e.Party)member.Position=Rotate(new(10,0));
        e.Party[p.Tethered[0]].Position=Rotate(new(7.5f,-13));e.Party[p.Tethered[1]].Position=Rotate(new(-7.5f,-13));e.Party[p.Defamation].Position=Rotate(new(10,17));
    }
}
