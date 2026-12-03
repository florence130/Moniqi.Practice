using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using System.Numerics;

namespace AnoMech.Tests.Core.Combat;

public sealed class CombatMnk100IncomingTests
{
    private static CombatMnk100Context Context()
    {
        var stats=CombatMnk100ProfileTests.Stats with{PhysicalDefense=2780,MagicalDefense=5560,Tenacity=1420,DefenseSource="Synthetic actual-reader frame; not game calibration"};
        Assert.That(CombatMnk100Profile.TryBuild(stats,"2026.10.06.0000.0000",[],out var result,out var reason),Is.True,reason);
        return result!;
    }
    private static IncomingDamageInput Input(CombatMnk100Context c,IncomingDamageType type=IncomingDamageType.Physical,uint amount=10000) => new(
        new(100,amount,c.Profile.GameVersion,"Explicit synthetic pre-defense base, not a retail DSR value"),
        new(c.Stats.EntityId,c.Stats.EntityId,100,c.Stats.PhysicalDefense!.Value,c.Stats.MagicalDefense!.Value,c.Stats.Tenacity,false,c.Stats.DefenseSource,c.Profile.GameVersion),
        type,new IncomingDamageStage[]{
            new(IncomingDamageStageKind.Defense,type==IncomingDamageType.Physical?85:70,100,"Pinned xivmath defIncomingDmg, actual100 divisor2780"),
            new(IncomingDamageStageKind.Tenacity,1000,1000,"MNK non-tank: no incoming TEN reduction"),
            new(IncomingDamageStageKind.Passive,1,1,"MNK has no tank passive reduction"),
            new(IncomingDamageStageKind.Mitigation,1,1,"Explicit absence of active mitigation in this fixture"),
            new(IncomingDamageStageKind.Variance,1,1,"Deterministic fixture outcome"),
            new(IncomingDamageStageKind.Split,1,1,"Explicit single target"),
            new(IncomingDamageStageKind.Falloff,1,1,"Explicit absence of falloff")},true,
        "Fixture sequential floors; no native ordering calibration",0,"Explicit no shields");

    [TestCase(IncomingDamageType.Physical,8500u)]
    [TestCase(IncomingDamageType.Magical,7000u)]
    public void IndependentActual100DefenseUsesCorrectDivisorAndNoTankTenacity(IncomingDamageType type,uint expected)
    {
        var context=Context();var input=Input(context,type);
        var result=IncomingDamageCalculator.CalculateMnk100(input,context);
        Assert.That(result.Supported,Is.True,result.Reason);Assert.That(result.HealthDamage,Is.EqualTo(expected));
        Assert.That(result.FormulaRevision,Is.EqualTo(IncomingDamageCalculator.Mnk100Revision));Assert.That(result.NativeValidated,Is.False);
        Assert.That(IncomingDamageCalculator.Calculate(input).Supported,Is.False);
    }
    [TestCase("defense")][TestCase("magic")][TestCase("tenacity")][TestCase("tank")][TestCase("entity")][TestCase("level")][TestCase("forged-context")][TestCase("passive")]
    public void ChangedOrBenchmarkTargetCannotBeAdmitted(string mode)
    {
        var context=Context();var input=Input(context);
        input=mode switch{
            "defense"=>input with{Target=input.Target! with{PhysicalDefense=1900}},
            "magic"=>input with{Target=input.Target! with{MagicalDefense=1900}},
            "tenacity"=>input with{Target=input.Target! with{Tenacity=400}},
            "tank"=>input with{Target=input.Target! with{TenacityApplies=true}},
            "entity"=>input with{Target=input.Target! with{EntityId=101}},
            "level"=>input with{Target=input.Target! with{Level=90}},
            "passive"=>input with{OrderedStages=input.OrderedStages!.Select(s=>s.Kind==IncomingDamageStageKind.Passive?s with{Numerator=80,Denominator=100}:s).ToArray()},
            _=>input};
        if(mode=="forged-context")context=context with{Profile=context.Profile with{AttackPowerCoefficient=195}};
        Assert.That(IncomingDamageCalculator.CalculateMnk100(input,context).Supported,Is.False);
    }
    [Test]public void EachFloorAndExactShieldAmountRemainSeparate()
    {
        var c=Context();var input=Input(c,amount:103);
        input=input with{OrderedStages=input.OrderedStages!.Select(s=>s.Kind==IncomingDamageStageKind.Mitigation?s with{Numerator=80,Denominator=100}:s).ToArray(),ShieldAmount=50,ShieldSource="Explicit synthetic exact remaining shield HP"};
        var result=IncomingDamageCalculator.CalculateMnk100(input,c);
        Assert.That(result.Supported,Is.True,result.Reason);Assert.That(result.BeforeShield,Is.EqualTo(69));
        Assert.That(result.ShieldAbsorbed,Is.EqualTo(50));Assert.That(result.HealthDamage,Is.EqualTo(19));
    }
    private sealed class Transport(CombatMnk100Context context):ICombatResolutionTransport,ICombatMnk100IncomingTransport
    {
        private readonly Guid world=Guid.NewGuid();
        public CombatActorToken Source=>new(world,1,Guid.Parse("11111111-1111-1111-1111-111111111111"),300,300);
        public CombatActorToken Target=>new(world,1,Guid.Parse("22222222-2222-2222-2222-222222222222"),context.Stats.EntityId,context.Stats.EntityId);
        public bool Current=true;public uint Health=100000;public int Emissions;
        public bool IsFrameworkThread=>true;public bool Ready=>true;
        public bool IsCurrentMnk100Incoming(CombatActorToken target,CombatMnk100Context expected)=>Current&&target==Target&&expected==context;
        public bool TryRead(CombatActorToken token,out CombatActorState? actor,out string reason)
        {actor=token==Source?new(token,false,false,true,true,true,false,100000,100000,Vector3.Zero,0,1):
            token==Target?new(token,true,true,false,true,true,false,Health,100000,Vector3.Zero,0,1):null;reason="Synthetic transport frame";return actor!=null;}
        public uint Emit(CombatActorToken source,ActionEffectData action){Emissions++;return 1;}
        public uint ApplyDamage(CombatActorToken target,uint amount,uint action){var delta=Math.Min(amount,Health);Health-=delta;return delta;}
        public uint ApplyHealing(CombatActorToken target,uint amount)=>throw new NotSupportedException();
        public void Confirm(CombatActorToken target,uint sequence,byte index,uint health){}
    }
    private static CombatResolutionRequest Request(Transport t,CombatMnk100Context c)=>new(Guid.NewGuid(),t.Source,t.Target,100,null,new Dictionary<uint,int>(),
        CombatResolutionFormula.IncomingDamage,null,new(100,0,0,0,1,"Explicit synthetic incoming delivery"),new(false,100,"Synthetic geometry"),
        ExclusiveResponseOwnership:true,IncomingDamage:Input(c),ActualMnk100:c);
    [TestCase(true)][TestCase(false)]public void NativeContextMustRemainCurrentBeforeAnyEmission(bool currentAtPrepare)
    {
        var c=Context();var transport=new Transport(c){Current=currentAtPrepare};var service=new CombatResolutionService(new CombatActionCatalog([]),transport);
        var plan=service.Prepare(Request(transport,c),out var result);
        if(currentAtPrepare){Assert.That(plan,Is.Not.Null,result.Reason);transport.Current=false;Assert.That(service.Apply(plan!).State,Is.EqualTo("stale"));}
        else Assert.That(plan,Is.Null);
        Assert.That(transport.Emissions,Is.Zero);Assert.That(transport.Health,Is.EqualTo(100000));
    }
    [Test]public void Confirmed100IncomingHasItsOwnRevisionAndCannotReplay()
    {
        var c=Context();var transport=new Transport(c);var service=new CombatResolutionService(new CombatActionCatalog([]),transport);var request=Request(transport,c);
        var result=service.Resolve(request);Assert.That(result.State,Is.EqualTo("applied"),result.Reason);
        Assert.That(result.AppliedDelta,Is.EqualTo(8500));Assert.That(result.FormulaRevision,Is.EqualTo(IncomingDamageCalculator.Mnk100Revision));
        Assert.That(service.Resolve(request),Is.EqualTo(result));Assert.That(transport.Emissions,Is.EqualTo(1));
    }
}
