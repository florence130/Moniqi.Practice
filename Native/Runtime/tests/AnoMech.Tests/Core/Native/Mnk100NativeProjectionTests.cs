using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Gauge;

namespace AnoMech.Tests;

public sealed unsafe class Mnk100NativeProjectionTests
{
    private EmbeddedJobEngine engine=null!;
    private CombatMnk100Context context=null!;
    [SetUp]public void Start(){engine=new();context=CombatMnk100ProfileTests.Context();}
    [TearDown]public void Stop()=>engine.Dispose();
    private JsonElement Create(bool owned=true)=>engine.Dispatch(new{op="create",id="native100",job="MNK",level=100,ownedMnk100=owned});
    private JsonElement Press(string action,double seconds=3)
    {
        Assert.That(engine.Dispatch(new{op="press",id="native100",action,sequence=Guid.NewGuid().ToString("N")}).GetProperty("accepted").GetBoolean(),Is.True,action);
        return engine.Dispatch(new{op="advance",id="native100",seconds});
    }
    private static void Gauge(ref JobGaugeManager destination,JsonElement snapshot,CombatMnk100Context? context)
    {fixed(JobGaugeManager* pointer=&destination)SourceJobGaugeMirror.Project(pointer,20,snapshot,context);}
    private static RecastDetail[] Recasts()=>Enumerable.Range(0,80).Select(i=>new RecastDetail{ActionId=(uint)(100+i),Elapsed=i,Total=200+i,IsActive=i%2==0}).ToArray();

    [Test]public void FuryStacksAreIndependentOfTheThreeBlitzChakraSlots()
    {
        Create();Press("DRAGON_KICK");Press("TWIN_SNAKES");var state=Press("DEMOLISH");
        var gauge=new JobGaugeManager();Gauge(ref gauge,state,context);
        Assert.That((gauge.Monk.OpoOpoStacks,gauge.Monk.RaptorStacks,gauge.Monk.CoeurlStacks),Is.EqualTo((1,1,2)));
        Assert.That(gauge.Monk.BeastChakra1,Is.EqualTo(BeastChakraType.None));
        Press("PERFECT_BALANCE",1);state=Press("LEAPING_OPO");Gauge(ref gauge,state,context);
        Assert.That(gauge.Monk.BeastChakra1,Is.EqualTo(BeastChakraType.OpoOpo));
        Assert.That(gauge.Monk.OpoOpoStacks,Is.Zero);
        Assert.That((gauge.Monk.RaptorStacks,gauge.Monk.CoeurlStacks),Is.EqualTo((1,2)));
    }

    [TestCase(false)][TestCase(true)]public void Raw100OrMissingContextCannotWriteNativeGauge(bool owned)
    {
        var state=Create(owned);var gauge=new JobGaugeManager();gauge.Monk.Chakra=3;
        Assert.Throws<InvalidOperationException>(()=>Gauge(ref gauge,state,owned?null:context));
        Assert.That(gauge.Monk.Chakra,Is.EqualTo(3));
    }

    [Test]public void UpgradedGcdBindsOnlyForTheIndependent100Context()
    {
        Create();var state=Press("LEAPING_OPO",.25);var original=Recasts();
        var action=new CombatJobModelAction("LEAPING_OPO",36945,false,0,1,0,default,CooldownKey:"cd_GCD",UnlockLevel:92,LevelResolvedKey:"LEAPING_OPO");
        var calls=0;NativeRecastGroups? Resolve(uint id){calls++;Assert.That(id,Is.EqualTo(36945));return new(57,-1,1,1);}
        Assert.That(SourceRecastMirror.Bind([action],Resolve).Bindings,Is.Empty);Assert.That(calls,Is.Zero);
        var bindings=SourceRecastMirror.Bind([action],Resolve,context).Bindings;
        var plan=SourceRecastMirror.Project(20,state,bindings,original,mnk100:context);
        Assert.That(plan.Mapped,Is.EqualTo(new[]{57}));Assert.That(plan.After[57].IsActive,Is.True);
        var gcd=state.GetProperty("cooldowns").EnumerateArray().Single(c=>c.GetProperty("key").GetString()=="cd_GCD");
        Assert.That(plan.After[57].Total,Is.EqualTo(gcd.GetProperty("currentStackCd").GetDouble()).Within(.0001));
        Assert.That(plan.After[57].Elapsed,Is.EqualTo(.25).Within(.0001));
        foreach(var group in Enumerable.Range(0,80).Where(i=>i!=57))Assert.That(plan.After[group],Is.EqualTo(original[group]));
        var destination=original.ToArray();SourceRecastMirror.ApplyFixture(destination,plan);Assert.That(destination,Is.EqualTo(plan.After));
    }

    [TestCase(false)][TestCase(true)]public void Raw100OrMissingContextCannotProjectRecasts(bool owned)
    {
        var state=Create(owned);
        Assert.Throws<InvalidOperationException>(()=>SourceRecastMirror.Project(20,state,[new(36945,"cd_GCD",57,1,1)],Recasts(),mnk100:owned?null:context));
    }

    [TestCase("entity")][TestCase("weapon")][TestCase("crit")][TestCase("speed")][TestCase("defense")][TestCase("content")]
    public void ChangedActualContextCannotReuseTheCaptured100Profile(string change)
    {
        var current=context.Stats;current=change switch{
            "entity"=>current with{EntityId=999},"weapon"=>current with{EquippedWeapon=current.EquippedWeapon! with{ItemId=999}},
            "crit"=>current with{CriticalHit=current.CriticalHit+1},"speed"=>current with{SkillSpeed=current.SkillSpeed+1},
            "defense"=>current with{PhysicalDefense=1},_=>current with{ContentId=999}};
        Assert.That(CombatMnk100Profile.SameCurrentInputs(context,current),Is.False);
    }

    [Test]public void CaptureTimestampAndObservationNotesDoNotChangeActualNumericIdentity()
    {
        Assert.That(CombatMnk100Profile.SameCurrentInputs(context,context.Stats with{CapturedAt=DateTimeOffset.UtcNow.AddSeconds(30),Unsupported=["Observed defense remains separate"]}),Is.True);
    }

    [Test]public void ForeignJobOrForgedProfileCannotBecomeOwned100()
    {
        var state=Create();Assert.That(CombatMnk100Profile.AllowsOwnedSnapshot(22,state,context),Is.False);
        Assert.That(CombatMnk100Profile.AllowsOwnedSnapshot(20,state,context with{Profile=context.Profile with{AttackPowerCoefficient=195}}),Is.False);
        Assert.Throws<InvalidOperationException>(()=>SourceRecastMirror.Bind([], _=>null,context with{Profile=context.Profile with{AttackPowerCoefficient=195}}));
    }
}
