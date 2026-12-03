using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    private CombatJobModelBridge PeriodicBridge(uint job,string key,bool enabled,Func<CombatHitRolls> damage,Func<CombatHealingRolls> healing)
    {
        fake.BattleCharas.Player.ClassJob=(byte)job;transport.TryBind(game.Player!,out var token);NpcCombatPresets.TryGet(job,out var preset);
        var stats=new CombatHitAttributes(2000,1500,preset!.Profile.Determination,1325,925);
        var data=CombatJobNativeData.LoadEmbedded();
        var bridge=new CombatJobModelBridge(engine.Dispatch,transport,id=>data.Action(id) is{} a?a with{Range=100,AttackType=a.AttackType is >=1 and <=6?a.AttackType:(byte)1}:null,results.Add,
            "periodic-"+key,key,token!,preset.Profile,preset.Action.Formula,
            new{criticalHit=stats.CriticalHit,directHit=stats.DirectHit,determination=stats.Determination,skillSpeed=stats.SkillSpeed,spellSpeed=stats.SpellSpeed},data,true,
            hitSettlement:new(CombatHitSettlement.Level90,stats,()=>new(.999m,.999m,1),HealingProfileId:CombatHealingSettlement.Level90,HealingRoll:()=>new(.999m,1),
                PeriodicProfileId:enabled?CombatPeriodicSettlement.Level90:null,PeriodicDamageRoll:enabled?damage:null,PeriodicHealingRoll:enabled?healing:null));
        bridges.Add(bridge);return bridge;
    }

    [TestCase(24u,"WHM","DIA")] [TestCase(28u,"SCH","BIOLYSIS")] [TestCase(23u,"BRD","CAUSTIC_BITE")]
    public void PeriodicDamageUsesOneDrawPerAppliedTickAndPreservesItsClock(uint job,string key,string action)
    {
        var rolls=0;var model=PeriodicBridge(job,key,true,()=>{rolls++;return new(rolls%2==1?0:.999m,.999m,1);},()=>new(0,1));
        Assert.That(model.Press(action,"dot",[target],deferNative:true,nativeSequence:130),Is.True);model.Advance(1);model.CompleteInput("dot");model.Advance(12);
        Assert.That(model.Faulted,Is.False,model.Failure);
        var ticks=results.Where(r=>r.FormulaRevision==CombatPeriodicSettlement.DamageRevision).ToArray();
        Assert.That(ticks.Length,Is.GreaterThanOrEqualTo(3));Assert.That(model.SettledPeriodicDamage,Is.EqualTo(ticks.Length));Assert.That(rolls,Is.EqualTo(ticks.Length));
        Assert.That(ticks.Select(r=>r.CalculationSteps!["snapshotTime"]).Distinct().Count(),Is.EqualTo(1));
        Assert.That(ticks[1].CalculationSteps!["applicationTime"]-ticks[0].CalculationSteps!["applicationTime"],Is.EqualTo(3).Within(.01));
        Assert.That(ticks.All(r=>r.AppliedDelta==r.NominalAmount&&r.HealthBefore-r.HealthAfter==r.NominalAmount),Is.True);
        Assert.That(ticks[0].CalculationSteps!["critical"],Is.EqualTo(1));Assert.That(ticks[1].CalculationSteps!["critical"],Is.Zero);
        fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!.Health=0;model.Advance(7);Assert.That(rolls,Is.EqualTo(ticks.Length));
        Assert.That(model.Faulted,Is.False,model.Failure);
    }

    // Game run 2026-11-14 14:14: the bard's DoTs ticked but never reached the boss (its native-bridge rows were
    // null as PvE/PvP-ambiguous), so the target bar never showed them.
    [TestCase(24u,"WHM","DIA",1871u)] [TestCase(28u,"SCH","BIOLYSIS",1895u)]
    [TestCase(23u,"BRD","CAUSTIC_BITE",1200u)] [TestCase(23u,"BRD","STORMBITE",1201u)]
    public void AppliedDotGrantsItsPveStatusToTheBoss(uint job,string key,string action,uint status)
    {
        Assert.That(CombatJobNativeData.LoadEmbedded().Status(key,action),Is.EqualTo((ushort)status));
        var model=PeriodicBridge(job,key,true,()=>new(0,0,1),()=>new(0,1));
        Assert.That(model.Press(action,"dot",[target],deferNative:true,nativeSequence:132),Is.True);model.Advance(1);model.CompleteInput("dot");model.Advance(1);
        Assert.That(model.Faulted,Is.False,model.Failure);
        var grant=model.ConfirmedGrants().SingleOrDefault(g=>g.Scope=="enemy"&&g.StatusId==status);
        Assert.That(grant,Is.Not.Null,string.Join(",",model.ConfirmedGrants().Select(g=>g.Scope+":"+g.SourceKey+"="+g.StatusId)));
        Assert.That(grant!.Recipients,Is.EqualTo(new[]{target}));
    }

    [TestCase(24u,"WHM","REGEN")] [TestCase(33u,"AST","ASPECTED_BENEFIC")]
    public void PeriodicHealingRetainsNominalOverhealAndIndependentCriticalRolls(uint job,string key,string action)
    {
        var rolls=0;var model=PeriodicBridge(job,key,true,()=>new(0,0,1),()=>{rolls++;return new(rolls%2==1?0:.999m,1);});
        transport.TryBind(game.Player!,out var player);fake.BattleCharas.Player.Health=fake.BattleCharas.Player.MaxHealth;
        Assert.That(model.Press(action,"hot",[player!],true,true,nativeSequence:131),Is.True);model.Advance(1);model.CompleteInput("hot");model.Advance(12);
        Assert.That(model.Faulted,Is.False,model.Failure);
        var ticks=results.Where(r=>r.FormulaRevision==CombatPeriodicSettlement.HealingRevision).ToArray();
        Assert.That(ticks.Length,Is.GreaterThanOrEqualTo(3));Assert.That(rolls,Is.EqualTo(ticks.Length));Assert.That(model.SettledPeriodicHealing,Is.EqualTo(ticks.Length));
        Assert.That(ticks.All(r=>r.AppliedDelta==0&&r.NominalAmount>0&&r.CalculationSteps!["direct"]==0),Is.True);
        Assert.That(ticks[0].CalculationSteps!["critical"],Is.EqualTo(1));Assert.That(ticks[1].CalculationSteps!["critical"],Is.Zero);
        Assert.That(ticks.Select(r=>r.CalculationSteps!["snapshotTime"]).Distinct().Count(),Is.EqualTo(1));
    }

    [Test] public void UnselectedPeriodicContractRetainsReferencePath()
    {
        var model=PeriodicBridge(24,"WHM",false,()=>throw new InvalidOperationException("unselected"),()=>throw new InvalidOperationException("unselected"));
        model.Press("DIA","legacy",[target],deferNative:true,nativeSequence:132);model.Advance(1);model.CompleteInput("legacy");model.Advance(10);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.SettledPeriodicDamage,Is.Zero);
        Assert.That(model.DeferredNumericComponents["periodic"],Is.GreaterThanOrEqualTo(3));
        Assert.That(results.Any(r=>r.FormulaRevision==CombatPeriodicSettlement.DamageRevision),Is.False);
    }

    [Test] public void DeniedPeriodicTargetDoesNotConsumeOutcomeRoll()
    {
        var rolls=0;var model=PeriodicBridge(24,"WHM",true,()=>{rolls++;return new(0,0,1);},()=>new(0,1));
        model.Press("DIA","denied-dot",[target],deferNative:true,nativeSequence:133);model.Advance(1);model.CompleteInput("denied-dot");
        transport.DamageAdmissionPolicy=(_,_,_,category)=>new(category==CombatDamageCategory.PeriodicTick?CombatDamageAdmissionState.Denied:CombatDamageAdmissionState.Allowed,"tick admission","test");
        model.Advance(10);Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(rolls,Is.Zero);Assert.That(model.SettledPeriodicDamage,Is.Zero);
    }

    [Test] public void RefreshedDotReplacesOldSnapshotWithoutDuplicateTicks()
    {
        var model=PeriodicBridge(24,"WHM",true,()=>new(.999m,.999m,1),()=>new(.999m,1));
        model.Press("DIA","first",[target],deferNative:true,nativeSequence:134);model.Advance(1);model.CompleteInput("first");model.Advance(8);
        var previous=results.Where(r=>r.FormulaRevision==CombatPeriodicSettlement.DamageRevision).ToArray();
        Assert.That(previous.Length,Is.GreaterThanOrEqualTo(2));var oldSnapshot=previous[0].CalculationSteps!["snapshotTime"];
        Assert.That(model.Press("DIA","refresh",[target],deferNative:true,nativeSequence:135),Is.True);model.Advance(1);model.CompleteInput("refresh");
        var deliveredBeforeRefresh=results.Count(r=>r.FormulaRevision==CombatPeriodicSettlement.DamageRevision);model.Advance(8);
        Assert.That(model.Faulted,Is.False,model.Failure);
        var all=results.Where(r=>r.FormulaRevision==CombatPeriodicSettlement.DamageRevision).ToArray();
        var later=all.Skip(deliveredBeforeRefresh).ToArray();Assert.That(later.Length,Is.GreaterThanOrEqualTo(2));
        Assert.That(later.All(r=>r.CalculationSteps!["snapshotTime"]>oldSnapshot),Is.True);
        Assert.That(all.Select(r=>r.CalculationSteps!["applicationTime"]).Distinct().Count(),Is.EqualTo(all.Length));
        var count=results.Count;model.Dispose();Assert.That(results.Count,Is.EqualTo(count));
    }
}
