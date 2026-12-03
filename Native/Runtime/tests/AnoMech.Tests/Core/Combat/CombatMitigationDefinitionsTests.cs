using AnoMech.Core.Combat;
namespace AnoMech.Tests;
public sealed class CombatMitigationDefinitionsTests
{
    [TestCase(19u)] [TestCase(21u)] [TestCase(32u)] [TestCase(37u)]
    public void Level90TankRampartAndReprisalKeepDifferentOwnershipAndTraits(uint job)
    {
        Assert.That(CombatMitigationDefinitions.TryGet(7531,job,90,out var rampart,out _),Is.True);
        Assert.That(rampart!.StatusId,Is.EqualTo(1191));
        Assert.That(rampart.DurationSeconds,Is.EqualTo(20));Assert.That(rampart.CooldownSeconds,Is.EqualTo(90));
        Assert.That(rampart.DamageNumerator*5,Is.EqualTo(rampart.DamageDenominator*4));
        Assert.That(rampart.Placement,Is.EqualTo(CombatMitigationPlacement.Self));
        Assert.That(CombatMitigationDefinitions.TryGet(7535,job,90,out var reprisal,out _),Is.True);
        Assert.That(reprisal!.StatusId,Is.EqualTo(1193));Assert.That(reprisal.DurationSeconds,Is.EqualTo(10));
        Assert.That(reprisal.CooldownSeconds,Is.EqualTo(60));Assert.That(reprisal.Placement,Is.EqualTo(CombatMitigationPlacement.Enemy));
        Assert.That(reprisal.NativeValidated,Is.False);
    }
    [TestCase(7531u,28u,90)] [TestCase(7531u,19u,94)] [TestCase(7535u,21u,98)] [TestCase(185u,19u,90)]
    public void UnknownProfileOrActionNeverBecomesIdentityMitigation(uint action,uint job,int level)
    {Assert.That(CombatMitigationDefinitions.TryGet(action,job,level,out var definition,out var reason),Is.False);Assert.That(definition,Is.Null);Assert.That(reason,Is.Not.Empty);}
    [Test]
    public void BuilderKeepsOwnershipAndDoesNotStackDuplicateStatusIds()
    {
        Assert.That(CombatMitigationDefinitions.TryBuildStages(new ushort[]{1193,1193},new ushort[]{1191},out var stages,out _),Is.True);
        Assert.That(stages.Count,Is.EqualTo(2));Assert.That(stages[0].Numerator,Is.EqualTo(9));Assert.That(stages[1].Numerator,Is.EqualTo(4));
        Assert.That(CombatMitigationDefinitions.TryBuildStages(new ushort[]{1191},new ushort[]{1193},out _,out _),Is.False);
    }
    [TestCase(158)] [TestCase(1204)] [TestCase(1871)] [TestCase(1895)] [TestCase(1457)] [TestCase(9999)]
    public void TrackedNonMitigationStatusesRequireExplicitCallerHandling(int id)
    {Assert.That(CombatMitigationDefinitions.TryBuildStages(new ushort[0],new ushort[]{(ushort)id},out _,out _),Is.False);}}

