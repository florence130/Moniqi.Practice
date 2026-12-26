using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Tests.Core.Combat;

namespace AnoMech.Tests;

public sealed partial class CombatTimedSummonBridgeTests
{
    [Test] public void Smn90WholePetCycleKeepsExistingEmittersAndNumericalHpReceipts()
    {
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.ClassJob=27;
        var a=CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request(27));var s=a.HitAttributes;var draws=0;
        CombatJobActionMetadata? Metadata(uint action)=>data.Action(action) is{} row?row with{Range=100,AttackType=row.AttackType==0?(byte)5:row.AttackType}:null;
        model=new(engine.Dispatch,owned,Metadata,results.Add,"smn-whole-cycle","SMN",source,a.Numeric,DirectFormula.CasterDamage,
            new{criticalHit=s.CriticalHit,directHit=s.DirectHit,determination=s.Determination,skillSpeed=s.SkillSpeed,spellSpeed=s.SpellSpeed},nativeData:data,
            hitSettlement:new(CombatHitSettlement.Level90,s,()=>new(.999m,.999m,1),Timeline:new(a),
                PetProfileId:CombatSmnPetSettlement.Level90,PetRoll:()=>{draws++;return new(.999m,.999m,1);},
                SmnAutoApplicationProfileId:"cn-2026.10.06-smn-auto-application90-v1"));
        model.SetFriendlyParty([source]);var sequence=0;
        foreach(var demi in new[]{"BAHAMUT","PHOENIX"})
        {
            Press("SUMMON_"+demi,"pet-"+(++sequence));Advance(3);
            Press("ENKINDLE_"+demi,"pet-"+(++sequence));Advance(13);
            Press("SUMMON_IFRIT_II","pet-"+(++sequence));Advance(12);
            Press("SUMMON_TITAN_II","pet-"+(++sequence));Advance(12);
            Press("SUMMON_GARUDA_II","pet-"+(++sequence));Advance(20);
            Assert.That(model.Faulted,Is.False,model.Failure);
        }
        var hits=results.Where(r=>r.FormulaRevision==CombatSmnPetSettlement.Revision).ToArray();
        Assert.That(hits.Length,Is.EqualTo(16));Assert.That(model.SettledPetHits,Is.EqualTo(16));Assert.That(draws,Is.EqualTo(16));
        Assert.That(hits.Select(h=>h.ActionId).Distinct().Order(),Is.EqualTo(new uint[]{7428,7449,16518,16519,25852,25853,25854}.Order()));
        foreach(var hit in hits)
        {
            Assert.That(hit.State,Is.EqualTo("applied"));Assert.That(hit.HealthBefore-hit.HealthAfter,Is.EqualTo(hit.NominalAmount));
            Assert.That(hit.NominalAmount,Is.EqualTo(hit.ActionId is 7428 or 16519?3428:hit.ActionId is 7449 or 16518?29772:17169));
            if(hit.ActionId is 7428 or 16519 or 7449 or 16518)
                Assert.That(hit.NativeEmitterEntityId,Is.Not.EqualTo(source.EntityId));
            else Assert.That(hit.NativeEmitterEntityId,Is.EqualTo(source.EntityId),"Primal helpers retain the existing owner-emitter presentation path.");
        }
    }

    private CombatAttributeSnapshot NumericalPet(string job,int level,Func<CombatHitRolls> roll,
        bool enabled=true,CombatAttributeTimeline? frames=null)
    {
        uint jobId=job=="MCH"?31u:32u;
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.ClassJob=(byte)jobId;
        var a=frames?.At(0).Attributes??CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request(jobId) with
            {Profile=level==90?CombatAttributeProfile.Dsr90:CombatAttributeProfile.Unsynced100,PartyBonusPercent=5});
        var s=a.HitAttributes;
        CombatJobActionMetadata? Metadata(uint action)=>data.Action(action) is{} row?row with{Range=100,AttackType=row.AttackType==0?(byte)1:row.AttackType}:null;
        model=new(engine.Dispatch,owned,Metadata,results.Add,"pet-numbers",job,source,a.Numeric,DirectFormula.PhysicalDamage,
            new{criticalHit=s.CriticalHit,directHit=s.DirectHit,determination=s.Determination,skillSpeed=s.SkillSpeed,spellSpeed=s.SpellSpeed},nativeData:data,
            hitSettlement:new(level==90?CombatHitSettlement.Level90:CombatHitSettlement.Level100,s,()=>new(.999m,.999m,1),Timeline:frames??new(a),
                PetProfileId:enabled?level==90?CombatPetSettlement.Level90:CombatPetSettlement.Level100:null,PetRoll:enabled?roll:null));
        model.SetFriendlyParty([source]);
        if(job=="MCH")foreach(var key in new[]{"AIR_ANCHOR","CHAIN_SAW","HEATED_SPLIT_SHOT","HEATED_SLUG_SHOT","HEATED_CLEAN_SHOT"}){Press(key,key);Advance(3);}
        else{Press("HARD_SLASH","start");Advance(3);Press("EDGE_OF_SHADOW","darkside");Advance(1);}
        results.Clear();return a;
    }
    private void SummonNumerical(string job)=>Press(job=="MCH"?"AUTOMATON_QUEEN":"LIVING_SHADOW","numbers-summon",true);

    [TestCase("MCH",90,false,false)] [TestCase("MCH",90,true,false)]
    [TestCase("MCH",90,false,true)] [TestCase("MCH",90,true,true)]
    [TestCase("DRK",90,false,false)] [TestCase("DRK",90,true,false)]
    [TestCase("DRK",90,false,true)] [TestCase("DRK",90,true,true)]
    [TestCase("DRK",100,false,false)]
    public void OriginalPetSequenceGetsIndependentNumbersFlagsAndNativeHpReceipts(string job,int level,bool critical,bool direct)
    {
        var rolls=0;NumericalPet(job,level,()=>{rolls++;return new(critical?0:.999m,direct?0:.999m,.97m);});
        model!.SetPartyEffects([new(141,0,0,100,null)]);SummonNumerical(job);Advance(24);
        Assert.That(model.Faulted,Is.False,model.Failure);
        var hits=results.Where(r=>r.FormulaRevision==CombatPetSettlement.Revision).ToArray();
        Assert.That(hits,Has.Length.EqualTo(job=="MCH"?6:5));Assert.That(rolls,Is.EqualTo(hits.Length));Assert.That(model.SettledPetHits,Is.EqualTo(hits.Length));
        if(job=="MCH")Assert.That(hits.Select(h=>h.ActionId),Is.EqualTo(new uint[]{17206,16504,16504,16504,16503,25787}));
        foreach(var hit in hits)
        {
            Assert.That(hit.State,Is.EqualTo("applied"));Assert.That(hit.HealthBefore-hit.HealthAfter,Is.EqualTo(hit.NominalAmount));
            var emitted=fake.BattleCharas.ActionEffects.Last(e=>e.Effect.ActionId==hit.ActionId).Effect;
            var effect=emitted.Targets!.Single().Effects!.Single(e=>e.Type==3);
            Assert.That(effect.Param0,Is.EqualTo((critical?0x20:0)|(direct?0x40:0)));
            Assert.That(hit.CalculationSteps!["weaponJobModifier"],Is.EqualTo(100));
            if(job=="MCH")Assert.That(hit.NativeEmitterEntityId,Is.Not.EqualTo(source.EntityId));
        }
        Assert.That(hits.Select(h=>h.CalculationSteps!["snapshotTime"]).Distinct().Count(),Is.EqualTo(hits.Length));
        model.Advance(0);Assert.That(rolls,Is.EqualTo(hits.Length));
    }

    [TestCase("MCH")] [TestCase("DRK")]
    public void PetAttributesAreTakenAtEachAttackAfterFoodChange(string job)
    {
        var food=CombatAttributeRules.Embedded.Consumables.First(c=>c.Kind=="food"&&c.Parameters.Any(p=>p.Stat==27&&p.MaxHQ>=60));
        var at=job=="MCH"?22:14;
        var frames=new CombatAttributeTimeline(CombatAttributeProfileTests.Request(job=="MCH"?31u:32u),[new(at,new(food.ItemId,true))]);
        NumericalPet(job,90,()=>new(.999m,.999m,1),frames:frames);SummonNumerical(job);Advance(24);
        Assert.That(model!.Faulted,Is.False,model.Failure);
        var hits=results.Where(r=>r.FormulaRevision==CombatPetSettlement.Revision).ToArray();
        Assert.That(hits.First().CalculationSteps!["criticalHit"],Is.EqualTo(frames.At(0).Attributes.HitAttributes.CriticalHit));
        Assert.That(hits.Last().CalculationSteps!["criticalHit"],Is.EqualTo(frames.At(at).Attributes.HitAttributes.CriticalHit));
    }

    [TestCase("dead")] [TestCase("untargetable")] [TestCase("denied")]
    public void QueenRejectedTargetDoesNotDrawOrPublishPetDamage(string reason)
    {
        var rolls=0;NumericalPet("MCH",90,()=>{rolls++;return new(0,0,1);});SummonNumerical("MCH");
        if(reason=="dead")fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!.Health=0;
        if(reason=="untargetable")enemy.SetTargetable(false);
        if(reason=="denied")owned.DamageAdmissionPolicy=(_,_,_,_)=>new(CombatDamageAdmissionState.Denied,"test","test");
        Advance(24);Assert.That(model!.Faulted,Is.False,model.Failure);Assert.That(rolls,Is.Zero);Assert.That(model.SettledPetHits,Is.Zero);
    }

    [TestCase("MCH")] [TestCase("DRK")]
    public void UnselectedPetContractRetainsOriginalReference(string job)
    {
        NumericalPet(job,90,()=>throw new InvalidOperationException("Unselected pet RNG"),enabled:false);SummonNumerical(job);Advance(24);
        Assert.That(model!.Faulted,Is.False,model.Failure);Assert.That(model.SettledPetHits,Is.Zero);
        Assert.That(model.DeferredNumericComponents["pet"],Is.EqualTo(job=="MCH"?6:5));
    }

    [Test] public void Numerical100ContractDoesNotBypassOriginalNativeQueenLevelGuard()
    {
        var rolls=0;NumericalPet("MCH",100,()=>{rolls++;return new(0,0,1);});SummonNumerical("MCH");Advance(24);
        Assert.That(model!.Faulted,Is.False,model.Failure);Assert.That(rolls,Is.Zero);Assert.That(model.SettledPetHits,Is.Zero);
        Assert.That(model.SummonReason,Does.Contain("level90"));
        Assert.That(results.Any(r=>r.FormulaRevision==CombatPetSettlement.Revision),Is.False);
    }

    [Test] public void PendingQueenRetainsOriginalNumericalSnapshotWithoutReplayingInput()
    {
        var food=CombatAttributeRules.Embedded.Consumables.First(c=>c.Kind=="food"&&c.Parameters.Any(p=>p.Stat==27&&p.MaxHQ>=60));
        var frames=new CombatAttributeTimeline(CombatAttributeProfileTests.Request(31),[new(21,new(food.ItemId,true))]);
        var rolls=0;NumericalPet("MCH",90,()=>{rolls++;return new(.999m,.999m,1);},frames:frames);
        fake.BattleCharas.PacketSpawnFrames=(4,4);SummonNumerical("MCH");model!.Advance(6.5);
        Assert.That(rolls,Is.Zero);Assert.That(model.PendingSummonEvents,Is.EqualTo(1));
        for(var frame=0;frame<5;frame++)fake.Frame(.016f,game.World.Tick);
        model.Advance(.01);Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(rolls,Is.EqualTo(1));
        var hit=results.Single(r=>r.FormulaRevision==CombatPetSettlement.Revision);
        Assert.That(hit.CalculationSteps!["snapshotTime"],Is.LessThan(21));
        Assert.That(hit.CalculationSteps["criticalHit"],Is.EqualTo(frames.At(0).Attributes.HitAttributes.CriticalHit));
        model.Advance(0);Assert.That(rolls,Is.EqualTo(1));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==16501),Is.EqualTo(1));
    }
}
