using System.Numerics;
using AnoMech.Core.Combat;

namespace AnoMech.Tests.Core.Combat;

public sealed class CombatHealingProbeDefinitionTests
{
    private static readonly CombatActorToken Token=new(Guid.NewGuid(),1,Guid.NewGuid(),0x10001000,0x10001000);
    private static CombatActorState Target => new(Token,false,true,false,true,true,false,84760,84760,Vector3.Zero,0,1);
    private static NpcDefensiveProfile Profile
    {
        get {Assert.That(NpcDefensiveProfiles.TryGet(21,90,out var result,out _),Is.True);return result!;}
    }
    private static bool Build(CombatActorState target,out IncomingDamageInput? input,out IncomingDamageResult? predicted,
        CombatActorToken? token=null,uint job=21,NpcDefensiveProfile? profile=null,bool known=true,uint action=25300,
        IncomingDamageType type=IncomingDamageType.Magical) =>
        CombatHealingProbeDefinition.TryBuild(action,token??Token,target,job,profile??Profile,type,known,out input,out predicted,out _);

    [TestCase(IncomingDamageType.Magical)] [TestCase(IncomingDamageType.Physical)]
    public void ExplicitSyntheticPulseUsesWarEquipmentTenacityPassiveAndIsStrictlyNonlethal(IncomingDamageType type)
    {
        Assert.That(Build(Target,out var input,out var predicted,type:type),Is.True);
        Assert.That(input!.Base!.AmountBeforeTargetDefense,Is.EqualTo(100000));
        Assert.That(input.Base.ActionId,Is.EqualTo(25300));
        Assert.That(input.Base.Source,Does.StartWith(CombatHealingProbeDefinition.Source));
        Assert.That(input.Target!.PhysicalDefense,Is.EqualTo(4492));
        Assert.That(input.Target.MagicalDefense,Is.EqualTo(4492));
        Assert.That(input.Target.Tenacity,Is.EqualTo(1095));
        Assert.That(input.Target.Source,Does.Contain("not a claim of actual native"));
        Assert.That(input.OrderedStages!.Select(stage=>stage.Kind),Is.EqualTo(new[]{IncomingDamageStageKind.Defense,
            IncomingDamageStageKind.Tenacity,IncomingDamageStageKind.Passive,IncomingDamageStageKind.Mitigation,
            IncomingDamageStageKind.Variance,IncomingDamageStageKind.Split,IncomingDamageStageKind.Falloff}));
        Assert.That(input.OrderedStages!.All(stage=>stage.Source.StartsWith(CombatHealingProbeDefinition.Source)),Is.True);
        Assert.That(input.ShieldAmount,Is.Zero);
        Assert.That(predicted!.HealthDamage,Is.EqualTo(48204));
        Assert.That(predicted.HealthDamage,Is.LessThan(Target.Health));
        Assert.That(predicted.NativeValidated,Is.False);
    }

    [Test]
    public void PlayerEnemyProtectedDamagedDeadAndTooSmallHealthCannotBeFixtureTargets()
    {
        foreach(var target in new[]{Target with{LocalPlayer=true},Target with{PartyMember=false},Target with{Hostile=true},
            Target with{PracticeProtected=true},Target with{Health=84759},Target with{Alive=false},
            Target with{Health=40000,MaxHealth=40000}})
        {
            Assert.That(Build(target,out var input,out var predicted),Is.False);
            Assert.That(input,Is.Null);Assert.That(predicted,Is.Null);
        }
    }

    [Test]
    public void StaleIdentityOtherJobUnreviewedStatsUnknownContextAndDifferentActionAreRejected()
    {
        Assert.That(Build(Target,out _,out _,token:Token with{InstanceId=Guid.NewGuid()}),Is.False);
        Assert.That(Build(Target with{Token=Token with{WorldId=Guid.Empty}},out _,out _),Is.False);
        Assert.That(Build(Target,out _,out _,job:19),Is.False);
        Assert.That(Build(Target,out _,out _,profile:Profile with{EquipmentMagicalDefense=0}),Is.False);
        Assert.That(Build(Target,out _,out _,profile:Profile with{IncomingPassive=null}),Is.False);
        Assert.That(Build(Target,out _,out _,known:false),Is.False);
        Assert.That(Build(Target,out _,out _,action:25301),Is.False);
    }
}
