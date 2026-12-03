using AnoMech.Core.Combat;
using AnoMech.Tests.Core.Combat;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    private CombatJobModelBridge NumericalAutoBridge(ObserveTransport observed,Func<CombatHitRolls> roll,bool enabled=true,CombatAttributeTimeline? frames=null)
    {
        fake.BattleCharas.Player.ClassJob=19;fake.BattleCharas.Player.Position=enemy.Proxy!.Position;
        transport.TryBind(game.Player!,out var token);
        var a=frames?.At(0).Attributes??CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request(19));
        var actual=CombatActualDsrProfile.Create(a);var s=a.HitAttributes;
        var model=new CombatJobModelBridge(engine.Dispatch,observed,id=>new(id,100,1),results.Add,"auto-numbers","PLD",token!,a.Numeric,DirectFormula.PhysicalDamage,
            new{criticalHit=s.CriticalHit,directHit=s.DirectHit,determination=s.Determination,skillSpeed=s.SkillSpeed,spellSpeed=s.SpellSpeed},
            localPlayer:true,autoAttack:actual.AutoAttack,
            hitSettlement:new(CombatHitSettlement.Level90,s,()=>throw new InvalidOperationException("Auto consumed the direct-hit stream"),
                Timeline:frames??new(a),AutoProfileId:enabled?CombatAutoSettlement.Level90:null,AutoRoll:enabled?roll:null),
            autoApplicationProfile:CombatJobModelBridge.AutoApplication90);
        bridges.Add(model);model.SetAutoTarget(target);return model;
    }

    [Test] public void Selected90AutoAcceptsTheOriginalEventEpsilonAtNativeSettlement()
    {
        var model=NumericalAutoBridge(new ObserveTransport(transport),()=>new(.999m,.999m,1));
        model.Advance(.529999841617584);
        Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(model.SettledAutoHits,Is.EqualTo(1));
        Assert.That(model.ConfirmedAutoApplications,Is.EqualTo(1));
    }

    [TestCase(false,false)] [TestCase(true,false)] [TestCase(false,true)] [TestCase(true,true)]
    public void AutoNumbersFlagsHpAndConfirmedCounterUseOneIndependentRoll(bool critical,bool direct)
    {
        var rolls=0;var observed=new ObserveTransport(transport);
        var model=NumericalAutoBridge(observed,()=>{rolls++;return new(critical?0:.999m,direct?0:.999m,.97m);});
        // The retained tank benchmark has no DH stat; the explicit party window makes a natural DH possible.
        model.SetPartyEffects([new(141,0,0,10,null)]);
        var before=enemy.Health;model.Advance(.25);Assert.That(rolls,Is.Zero);model.Advance(.3);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(rolls,Is.EqualTo(1));
        var receipt=results.Single(r=>r.FormulaRevision==CombatAutoSettlement.Revision);
        var effect=observed.Emitted.Single().Targets!.Single().Effects!.Single(e=>e.Type==3);
        Assert.That(effect.Param0,Is.EqualTo((critical?0x20:0)|(direct?0x40:0)));
        Assert.That(receipt.HealthBefore-receipt.HealthAfter,Is.EqualTo(receipt.NominalAmount));Assert.That(before-enemy.Health,Is.EqualTo(receipt.NominalAmount));
        Assert.That(model.SettledAutoHits,Is.EqualTo(1));Assert.That(model.ConfirmedAutoApplications,Is.EqualTo(1));Assert.That(model.SettledDirectHits,Is.Zero);
        model.Advance(0);Assert.That(rolls,Is.EqualTo(1));
    }

    [TestCase("dead")] [TestCase("untargetable")] [TestCase("denied")] [TestCase("confirmation")]
    public void AutoRejectionDoesNotPublishASuccessfulNumericalReceipt(string reason)
    {
        var rolls=0;var observed=new ObserveTransport(transport);var model=NumericalAutoBridge(observed,()=>{rolls++;return new(0,0,1);});
        model.Advance(.25);
        if(reason=="dead")fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!.Health=0;
        if(reason=="untargetable")enemy.SetTargetable(false);
        if(reason=="denied")transport.DamageAdmissionPolicy=(_,_,_,_)=>new(CombatDamageAdmissionState.Denied,"test","test");
        if(reason=="confirmation")observed.FailConfirm=true;
        model.Advance(.3);
        Assert.That(model.SettledAutoHits,Is.Zero);Assert.That(model.ConfirmedAutoApplications,Is.Zero);
        Assert.That(rolls,Is.EqualTo(reason=="confirmation"?1:0));Assert.That(model.Faulted,Is.EqualTo(reason=="confirmation"),model.Failure);
    }

    [Test] public void UnselectedAutoNumericContractRetainsTheReferencePath()
    {
        var model=NumericalAutoBridge(new ObserveTransport(transport),()=>throw new InvalidOperationException("unselected"),false);
        model.Advance(.6);Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.SettledAutoHits,Is.Zero);
        Assert.That(model.DeferredNumericComponents["auto"],Is.EqualTo(1));Assert.That(model.ConfirmedAutoApplications,Is.EqualTo(1));
    }

    [Test] public void AutoUsesAttributeFrameAtSnapshotBeforeFoodBegins()
    {
        var food=CombatAttributeRules.Embedded.Consumables.First(c=>c.Kind=="food"&&c.Parameters.Any(p=>p.Stat==27&&p.MaxHQ>=60));
        var frames=new CombatAttributeTimeline(CombatAttributeProfileTests.Request(19),[new(.1,new(food.ItemId,true))]);
        var model=NumericalAutoBridge(new ObserveTransport(transport),()=>new(.999m,.999m,1),frames:frames);
        model.Advance(.25);model.Advance(.3);Assert.That(model.Faulted,Is.False,model.Failure);
        var first=results.Single(r=>r.FormulaRevision==CombatAutoSettlement.Revision);
        Assert.That(first.CalculationSteps!["criticalHit"],Is.EqualTo(frames.At(0).Attributes.HitAttributes.CriticalHit));
        model.Advance(4);Assert.That(model.Faulted,Is.False,model.Failure);
        var later=results.Last(r=>r.FormulaRevision==CombatAutoSettlement.Revision);
        Assert.That(later.CalculationSteps!["criticalHit"],Is.EqualTo(frames.At(1).Attributes.HitAttributes.CriticalHit));
        Assert.That(later.CalculationSteps["criticalHit"],Is.GreaterThan(first.CalculationSteps["criticalHit"]));
    }
}
