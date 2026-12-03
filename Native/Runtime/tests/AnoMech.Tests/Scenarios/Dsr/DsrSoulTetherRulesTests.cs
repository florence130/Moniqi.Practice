using System.Security.Cryptography;
using System.Text;
using AnoMech.Scenarios.Dsr.Rules;
namespace AnoMech.Tests;

public sealed class DsrSoulTetherRulesTests
{
    [TestCase(1,"66724C53BD1B0194A7FB7FEE0773B28147E8AF6B71D9DEE42ECBA17399793388")]
    [TestCase(7,"C26AFA1C738DCD40D0EACF583DF77097D8FBD0764C817ABD8FD57034507622CD")]
    [TestCase(19,"57364497F815C6045654B868EAEC261CD77C16CF5BB3C3003AD7A1C4B3480A5F")]
    [TestCase(73,"D933A076E4113DE2935E85360DCB907148262E196215C0B6914A69A15A88985D")]
    [TestCase(2026,"A050B6E4D6BED93CE0AF6FB96C56A10E1EED419618217C73A9E450C1A9881234")]
    [TestCase(343446667,"7CFD1F3E0BA656C297FD2966EA24894CF65FCAF67FD12A8B52CFF0CEE50F0CE1")]
    public void LegacyExactWholePhaseSignatureMatchesFrozenPackage56Assembly(int seed,string expected)
    {
        var e=Create(seed,SoulTetherProfile.LegacyPractice);var known=new HashSet<Hazard>();var rows=new List<string>();
        while(e.Time<119){e.Advance(.05f);foreach(var h in e.Hazards.Where(known.Add))
            rows.Add(FormattableString.Invariant($"{h.ActionId}|{h.Shape}|{h.Start:R}|{h.Resolve:R}|{h.TargetSlot}|{h.Origin.X:R}|{h.Origin.Y:R}|{h.Facing:R}|{h.RequiredCount}"));}
        Assert.That(known,Has.Count.EqualTo(40));Assert.That(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(';',rows)))),Is.EqualTo(expected));
        Assert.That(new DsrEncounter().SoulProfile,Is.EqualTo(SoulTetherProfile.LegacyPractice));
    }

    [TestCase(.05f)] [TestCase(.7f)]
    public void TwoDistinctNonTankTargetsArePhysicallyInterceptedByDifferentTanksAndStayLocked(float dt)
    {
        var e=Create();Advance(e,83.9f,dt);Arrange(e);Advance(e,84.2f,dt);
        Assert.That(e.SoulTethers.Select(s=>s.Target),Is.EqualTo(e.SoulPlan!.InitialTargets));Assert.That(e.SoulTethers.All(s=>s.Target>1&&s.Revealed),Is.True);
        var first=e.SoulTethers[0];e.Party[0].Position=new(.5f,10);Advance(e,85,dt);
        Assert.That(first.Target,Is.Zero);Assert.That(first.Locked,Is.True);e.Party[1].Position=new(0,14);Advance(e,85.5f,dt);Assert.That(first.Target,Is.Zero);
        var second=e.SoulTethers[1];var holder=e.Party[second.Target].Position;e.Party[0].Position=(holder+e.SoulPlan.QuietOrigin)/2;
        Advance(e,86,dt);Assert.That(second.Target,Is.EqualTo(second.InitialTarget),"A tank cannot host both live lines.");
        e.Party[1].Position=(holder+e.SoulPlan.QuietOrigin)/2;Advance(e,86.5f,dt);Assert.That(second.Target,Is.EqualTo(1));
        e.Party[0].Position=new(0,18);e.Party[first.InitialTarget].Position=new(-20,0);
        e.Party[1].Position=new(18,0);e.Party[second.InitialTarget].Position=new(-20,-10);
        e.Mitigate(0);e.Mitigate(1);Advance(e,91.4f,dt);
        var hits=e.Cues.Where(c=>c.ActionId==26396&&c.Kind=="Resolve").ToArray();Assert.That(hits,Has.Length.EqualTo(2));
        Assert.That(hits.Select(c=>c.TargetSlot),Is.EqualTo(new[]{0,1}));Assert.That(hits.Select(c=>c.SourceActorOID),Is.EqualTo(new uint[]{0x313D,0x313E}));
        Assert.That(hits[0].ResolvedHitSlots,Is.EqualTo(new[]{0}));Assert.That(hits[1].ResolvedHitSlots,Is.EqualTo(new[]{1}));
        Assert.That(e.Failures.Any(f=>f.Reason.StartsWith("灵魂连线")),Is.False);
    }

    [TestCase(.501f,10,false)] [TestCase(.5f,10,true)] [TestCase(0,1.99f,false)] [TestCase(0,2.01f,true)] [TestCase(0,18,false)]
    public void ExactAuthorCorridorAndSourceClearanceAreRespected(float x,float z,bool taken)
    {
        var e=Create();Advance(e,83.9f);Arrange(e);Advance(e,84.2f);e.Party[0].Position=new(x,z);Advance(e,85);
        Assert.That(e.SoulTethers[0].Locked,Is.EqualTo(taken));
    }

    [Test]
    public void NonTankInterceptionCannotTakeTheLineAndUnclaimedTargetsStillFailWithActualHitsets()
    {
        var e=Create();Advance(e,83.9f);Arrange(e);Advance(e,84.2f);var selected=e.SoulPlan!.InitialTargets;
        var other=Enumerable.Range(2,6).First(i=>!selected.Contains(i));e.Party[other].Position=new(0,10);Advance(e,85);
        Assert.That(e.SoulTethers[0].Locked,Is.False);Advance(e,91.3f);
        Assert.That(e.Cues.Where(c=>c.ActionId==26396).Select(c=>c.TargetSlot),Is.EqualTo(selected));
        Assert.That(e.Failures.Where(f=>f.Reason=="灵魂连线：必须由坦克承接").Select(f=>f.Slot),Is.EquivalentTo(selected));
    }

    [TestCase(false)] [TestCase(true)]
    public void DeadHolderOrOriginalSourceCancelsOnlyItsOwnTetherWithoutReselecting(bool sourceDies)
    {
        var e=Create();Advance(e,83.9f);Arrange(e);Advance(e,84.2f);var first=e.SoulTethers[0];
        if(sourceDies)e.ObserveSoulTetherSource(0,new Vec2(),false);else e.Party[first.Target].Alive=false;
        Advance(e,92);Assert.That(first.Cancelled,Is.True);Assert.That(e.Cues.Count(c=>c.ActionId==26396),Is.EqualTo(1));
        Assert.That(e.SoulTethers[1].Resolved,Is.True);
    }

    [TestCase(1)] [TestCase(7)] [TestCase(19)] [TestCase(73)] [TestCase(2026)]
    public void IndependentForkDoesNotMoveAnyLegacyJumpTowerOrOtherInterleavedHazardRolls(int seed)
    {
        string[] Trace(SoulTetherProfile profile)
        {
            var e=Create(seed,profile);var known=new HashSet<Hazard>();var rows=new List<string>();
            while(e.Time<119){e.Advance(.05f);foreach(var h in e.Hazards.Where(known.Add).Where(h=>h.ActionId!=26396&&!e.IsCounterGeirskogul(h)))
                rows.Add(FormattableString.Invariant($"{h.ActionId}|{h.Shape}|{h.Start:R}|{h.Resolve:R}|{h.TargetSlot}|{h.Origin.X:R}|{h.Origin.Y:R}|{h.Facing:R}|{h.RequiredCount}"));}
            return rows.ToArray();
        }
        Assert.That(Trace(SoulTetherProfile.PinnedSoulTether),Is.EqualTo(Trace(SoulTetherProfile.LegacyPractice)));
        var e=Create(seed);Advance(e,85);var p=e.SoulPlan!;e.Retry();Assert.That(e.SoulPlan,Is.Null);e.SetPaused(false);Advance(e,85);
        Assert.That(e.SoulPlan!.InitialTargets,Is.EqualTo(p.InitialTargets));Assert.That(e.SoulPlan.QuietTower,Is.EqualTo(p.QuietTower));
        var old=Create(seed,SoulTetherProfile.LegacyPractice);Advance(old,91.3f);Assert.That(old.SoulPlan,Is.Null);
        Assert.That(old.Cues.Where(c=>c.ActionId==26396).Select(c=>c.TargetSlot),Is.EqualTo(new[]{0,1}));
    }

    internal static DsrEncounter Create(int seed=19,SoulTetherProfile profile=SoulTetherProfile.PinnedSoulTether)
    {var e=new DsrEncounter(seed,soulProfile:profile){ProtectedPractice=true,TrainingAssist=false,EnableNominalAutoAttacks=false};e.SelectPhase(Phase.P3Nidhogg);e.SetPaused(false);return e;}
    internal static void Advance(DsrEncounter e,float t,float dt=.05f)
    {var n=10000;while(e.Time<t&&!e.Failed){Assert.That(n--,Is.GreaterThan(0));e.Advance(Math.Min(dt,t-e.Time));}}
    internal static void Arrange(DsrEncounter e)
    {
        var targets=e.SoulPlan!.InitialTargets;var others=Enumerable.Range(2,6).Except(targets).ToArray();
        e.Party[0].Position=new(-18,0);e.Party[1].Position=new(-18,10);
        e.Party[targets[0]].Position=new(0,18);e.Party[targets[1]].Position=new(18,0);
        for(var i=0;i<others.Length;i++)e.Party[others[i]].Position=new(-20+i*10,-20);
    }
}
