using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    private CombatJobModelBridge HealingBridge(uint job, string key, ICombatResolutionTransport native,
        Func<CombatHealingRolls> roll, string procMode="RNG")
    {
        fake.BattleCharas.Player.ClassJob=(byte)job;transport.TryBind(game.Player!,out var token);NpcCombatPresets.TryGet(job,out var preset);
        var stats=new CombatHitAttributes(2000,1500,preset!.Profile.Determination,preset.SkillSpeed,preset.SpellSpeed);
        var data=CombatJobNativeData.LoadEmbedded();
        var bridge=new CombatJobModelBridge(engine.Dispatch,native,id=>data.Action(id) is{} a?a with{Range=100}:null,results.Add,
            "healing-"+key,key,token!,preset.Profile,preset.Action.Formula,
            new{criticalHit=stats.CriticalHit,directHit=stats.DirectHit,determination=stats.Determination,skillSpeed=stats.SkillSpeed,spellSpeed=stats.SpellSpeed,procMode},data,true,
            hitSettlement:new(CombatHitSettlement.Level90,stats,()=>new(.999m,.999m,1),HealingProfileId:CombatHealingSettlement.Level90,HealingRoll:roll));
        bridges.Add(bridge);return bridge;
    }

    [TestCase(24u,"WHM","CURE_II",false)] [TestCase(24u,"WHM","CURE_II",true)]
    [TestCase(33u,"AST","BENEFIC_II",false)] [TestCase(33u,"AST","BENEFIC_II",true)]
    [TestCase(40u,"SGE","DIAGNOSIS",false)] [TestCase(40u,"SGE","DIAGNOSIS",true)]
    [TestCase(22u,"DRG","SECOND_WIND",false)] [TestCase(22u,"DRG","SECOND_WIND",true)]
    public void DirectHealAmountCriticalFlagAndConfirmedHealthAgree(uint job,string key,string action,bool critical)
    {
        var observed=new ObserveTransport(transport);var rolls=0;
        var model=HealingBridge(job,key,observed,()=>{rolls++;return new(critical?0:.999m,1);});
        transport.TryBind(game.Player!,out var player);var actor=fake.BattleCharas.Player;actor.MaxHealth=1000000;actor.Health=10000;
        Assert.That(model.Press(action,"heal",[player!],true,true,nativeSequence:117),Is.True);
        model.Advance(4);Assert.That(rolls,Is.Zero);Assert.That(actor.Health,Is.EqualTo(10000));
        Assert.That(model.CompleteInput("heal"),Is.True);model.Advance(1);
        Assert.That(model.Faulted,Is.False,model.Failure);
        var receipt=results.Single(r=>r.FormulaRevision==CombatHealingSettlement.Revision);
        var effect=observed.Emitted.Single(e=>e.SourceSequence==117).Targets!.Single().Effects!.Single(e=>e.Type==4);
        Assert.That(effect.Param0,Is.EqualTo(critical?0x20:0));Assert.That(receipt.AppliedDelta,Is.EqualTo(receipt.NominalAmount));
        Assert.That(actor.Health-10000,Is.EqualTo(receipt.NominalAmount));Assert.That(model.SettledDirectHeals,Is.EqualTo(1));
        Assert.That(model.SettledDirectHits,Is.Zero);Assert.That(rolls,Is.EqualTo(1));
        model.CompleteInput("heal");model.Advance(1);Assert.That(rolls,Is.EqualTo(1));
    }

    [TestCase(false,false)] [TestCase(true,false)] [TestCase(true,true)]
    public void NumericalShieldHealingRetainsSourceCritAndFullFormulaEvidence(bool critical,bool emergency)
    {
        var observed=new ObserveTransport(transport);
        var model=HealingBridge(28,"SCH",observed,()=>new(critical?.999m:0,1),critical?"Always":"Never");
        transport.TryBind(game.Player!,out var player);
        if(emergency){Assert.That(model.Press("EMERGENCY_TACTICS","et",[player!],true,true,nativeSequence:116),Is.True);model.CompleteInput("et");model.Advance(1);}
        Assert.That(model.Press("ADLOQUIUM","adlo",[player!],true,true,nativeSequence:118),Is.True);model.Advance(4);model.CompleteInput("adlo");
        Assert.That(model.Faulted,Is.False,model.Failure);
        var receipt=results.Single(r=>r.FormulaRevision==CombatHealingSettlement.Revision);
        Assert.That(receipt.CalculationSteps!["critical"],Is.EqualTo(critical?1:0));
        Assert.That(receipt.CalculationSteps["sourceCriticalRetained"],Is.EqualTo(1));
        Assert.That(receipt.CalculationSteps.ContainsKey("baseAmount"),Is.True);
        var nominal=(uint)receipt.CalculationSteps["nominalHealingBeforeConversion"];
        Assert.That(receipt.NominalAmount,Is.EqualTo(emergency?nominal+nominal*180/100*2:nominal));
        Assert.That(model.AppliedBarriers,Is.EqualTo(emergency?0:critical?2:1));
        Assert.That(observed.Emitted.Single(e=>e.SourceSequence==118).Targets!.Single().Effects!.Single(e=>e.Type==4).Param0,Is.EqualTo(critical?0x20:0));
    }

    [TestCase(19u,"PLD","CLEMENCY")] [TestCase(35u,"RDM","VERCURE")] [TestCase(21u,"WAR","EQUILIBRIUM")]
    public void ExplicitHealingPayloadAlsoUsesNumericalDirectSettlement(uint job,string key,string action)
    {
        var model=HealingBridge(job,key,transport,()=>new(0,1));transport.TryBind(game.Player!,out var player);
        Assert.That(model.Press(action,"payload",[player!],true,true,nativeSequence:119),Is.True);model.Advance(4);model.CompleteInput("payload");
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.SettledDirectHeals,Is.EqualTo(1));
        Assert.That(results.Single(r=>r.FormulaRevision==CombatHealingSettlement.Revision).CalculationSteps!["critical"],Is.EqualTo(1));
    }

    [Test] public void DeadHealingRecipientDoesNotConsumeNumericalRoll()
    {
        var rolls=0;var model=HealingBridge(24,"WHM",transport,()=>{rolls++;return new(0,1);});
        var friend=game.World.Party.AllMembers().OfType<SimPartyNpc>().First();transport.TryBind(friend,out var to);
        Assert.That(model.Press("CURE_II","dead",[to!],true,true,nativeSequence:120),Is.True);model.Advance(4);
        fake.BattleCharas.ActorAt(friend.Proxy!.Slot)!.Health=0;model.CompleteInput("dead");
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(rolls,Is.Zero);Assert.That(model.SettledDirectHeals,Is.Zero);
    }

    [Test] public void AreaHealingRollsPerRecipientAndRetainsNominalOverheal()
    {
        var observed=new ObserveTransport(transport);var rolls=0;
        var model=HealingBridge(24,"WHM",observed,()=>new(++rolls==1?.999m:0,1));
        transport.TryBind(game.Player!,out var player);var friend=game.World.Party.AllMembers().OfType<SimPartyNpc>().First();transport.TryBind(friend,out var to);
        fake.BattleCharas.Player.MaxHealth=1000000;fake.BattleCharas.Player.Health=999999;
        var npc=fake.BattleCharas.ActorAt(friend.Proxy!.Slot)!;npc.MaxHealth=1000000;npc.Health=10000;
        Assert.That(model.Press("MEDICA","area-heal",[player!,to!],true,true,[player!,to!],nativeSequence:121),Is.True);
        model.Advance(4);model.CompleteInput("area-heal");
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(rolls,Is.EqualTo(2));
        var receipts=results.Where(r=>r.FormulaRevision==CombatHealingSettlement.Revision).ToArray();
        Assert.That(receipts,Has.Length.EqualTo(2));Assert.That(receipts[0].AppliedDelta,Is.EqualTo(1));
        Assert.That(receipts[1].AppliedDelta,Is.EqualTo(receipts[1].NominalAmount));
        Assert.That(receipts[1].NominalAmount,Is.GreaterThan(receipts[0].NominalAmount));
        Assert.That(observed.Emitted.Single(e=>e.SourceSequence==121).Targets!.SelectMany(t=>t.Effects!).Where(e=>e.Type==4).Select(e=>e.Param0),Is.EqualTo(new byte[]{0,0x20}));
    }

    [Test] public void HealingLimitBreakDoesNotBorrowOrdinaryHealingFormula()
    {
        var rolls=0;var model=HealingBridge(24,"WHM",transport,()=>{rolls++;return new(0,1);});transport.TryBind(game.Player!,out var player);
        Assert.That(model.Press("HEALING_WIND","lb",[player!],true,true,[player!],nativeSequence:122),Is.True);
        model.Advance(15);model.CompleteInput("lb");model.Advance(1);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(rolls,Is.Zero);Assert.That(model.SettledDirectHeals,Is.Zero);
        Assert.That(model.DeferredNumericComponents["limit-break"],Is.EqualTo(1));
    }
}
