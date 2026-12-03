using AnoMech.Core.Combat;
namespace AnoMech.Tests;
public sealed class NpcHealingPolicyTests
{
    private static readonly NpcHealingOptions Options = new(.4m,1);
    private static NpcHealingTarget<string> Target(string id,uint hp,bool refresh=true) => new(id,hp,100,true,true,true,refresh);
    [Test]
    public void FullHealthAndProtectedFullHealthDoNotManufactureDemand()
    {
        foreach(var job in new uint[]{24,28})
            Assert.That(NpcHealingPolicy.Select(job,90,true,new[]{Target("full",100)},Options).Kind,Is.EqualTo(NpcHealingKind.None));
    }
    [Test]
    public void EmergencyDirectHealPrecedesStableRegenAndSchUsesPhysick()
    {
        var candidates=new[]{Target("stable",80),Target("critical",20,false)};
        var whm=NpcHealingPolicy.Select(24,90,true,candidates,Options);
        Assert.That(whm.ActionId,Is.EqualTo(135)); Assert.That(whm.Target,Is.EqualTo("critical"));
        var sch=NpcHealingPolicy.Select(28,90,true,candidates,Options);
        Assert.That(sch.ActionId,Is.EqualTo(190)); Assert.That(sch.Target,Is.EqualTo("critical"));
    }
    [Test]
    public void StableRegenSkipsExistingSameSourceAndKeepsRealDeficitsOnly()
    {
        var decision=NpcHealingPolicy.Select(24,90,true,new[]{Target("already",60,false),Target("needs",75),Target("full",100)},Options);
        Assert.That(decision.Kind,Is.EqualTo(NpcHealingKind.Periodic)); Assert.That(decision.ActionId,Is.EqualTo(137)); Assert.That(decision.Target,Is.EqualTo("needs"));
        Assert.That(NpcHealingPolicy.Select(24,90,true,new[]{Target("already",60,false)},Options).Kind,Is.EqualTo(NpcHealingKind.Direct));
    }
    [Test]
    public void RejectsDeadUnownedNonPartyInvalidHpPlayerSourceAndUnsupportedJobs()
    {
        var bad=new[]{Target("dead",0),Target("notalive",20) with{Alive=false},Target("other",20) with{Owned=false},
            Target("enemy",20) with{PartyMember=false},Target("bad",101),Target("zero",1) with{MaxHealth=0}};
        Assert.That(NpcHealingPolicy.Select(24,90,true,bad,Options).Kind,Is.EqualTo(NpcHealingKind.None));
        Assert.That(NpcHealingPolicy.Select(24,90,false,new[]{Target("hurt",10)},Options).Kind,Is.EqualTo(NpcHealingKind.None));
        Assert.That(NpcHealingPolicy.Select(25,90,true,new[]{Target("hurt",10)},Options).Kind,Is.EqualTo(NpcHealingKind.None));
        Assert.That(NpcHealingPolicy.Select(24,100,true,new[]{Target("hurt",10)},Options).Kind,Is.EqualTo(NpcHealingKind.None));
    }
    [Test]
    public void ThresholdsAreExplicitConfigurablePracticePolicyAndCnDefinitionsAreLevel90()
    {
        var targets=new[]{Target("half",50)};
        Assert.That(NpcHealingPolicy.Select(24,90,true,targets,new(.6m,1)).Kind,Is.EqualTo(NpcHealingKind.Direct));
        Assert.That(NpcHealingPolicy.Select(24,90,true,targets,new(.4m,1)).Kind,Is.EqualTo(NpcHealingKind.Periodic));
        Assert.That(NpcHealingPolicy.Select(24,90,true,targets,new(.4m,60)).Kind,Is.EqualTo(NpcHealingKind.None));
        Assert.That(NpcHealingPolicy.Select(24,90,true,targets,new(1m,1)).Kind,Is.EqualTo(NpcHealingKind.None));
        Assert.That(NpcHealingPolicy.IsReviewed(NpcHealingPolicy.CureII with { Potency=801 }),Is.False);
        Assert.That(NpcHealingPolicy.TryGet(24,90,out var direct),Is.True); Assert.That(direct!.JobId,Is.EqualTo(24));
        Assert.That(NpcHealingPolicy.CureII.Potency,Is.EqualTo(800)); Assert.That(NpcHealingPolicy.CureII.ProcStatus,Is.EqualTo(2));
        Assert.That(NpcHealingPolicy.Physick.Potency,Is.EqualTo(450)); Assert.That(NpcHealingPolicy.Physick.BaseCastMilliseconds,Is.EqualTo(1500));
    }
}
