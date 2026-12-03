using AnoMech.Core.Combat;
using AnoMech.Tests.Core.Combat;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    private CombatJobModelBridge CnConditionalBridge(uint job,string key,int level,string? conditional,string? basePotency)
    {
        fake.BattleCharas.Player.ClassJob=(byte)job;transport.TryBind(game.Player!,out var token);
        var a=CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request(job) with{Profile=level==90?CombatAttributeProfile.Dsr90:CombatAttributeProfile.Unsynced100});
        var s=a.HitAttributes;
        var model=new CombatJobModelBridge(engine.Dispatch,transport,id=>new(id,100,1),results.Add,"cn-conditional",key,token!,a.Numeric,DirectFormula.PhysicalDamage,
            new{criticalHit=s.CriticalHit,directHit=s.DirectHit,determination=s.Determination,skillSpeed=s.SkillSpeed,spellSpeed=s.SpellSpeed},localPlayer:true,
            hitSettlement:new(level==90?CombatHitSettlement.Level90:CombatHitSettlement.Level100,s,()=>new(.999m,.999m,1),
                CnPotencyProfileId:basePotency,CnConditionalProfileId:conditional));
        bridges.Add(model);return model;
    }

    private static IEnumerable<TestCaseData> CnConditionalCases()
    {
        foreach(var action in new[]{"CHAOTIC_SPRING","AEOLIAN_EDGE","ARMOR_CRUSH"})
        foreach(var level in new[]{90,100})foreach(var combo in new[]{false,true})foreach(var selected in new[]{false,true})
            yield return new(action,level,combo,selected,false);
        foreach(var level in new[]{90,100})foreach(var combo in new[]{false,true})
            yield return new("AEOLIAN_EDGE",level,combo,true,true);
    }

    [TestCaseSource(nameof(CnConditionalCases))]
    public void CnConditionalPotenciesReachNativeHpWithoutChangingPriorContracts(string action,int level,bool combo,bool selected,bool kazematoi)
    {
        var drg=action=="CHAOTIC_SPRING";var job=drg?22u:30u;
        var conditional=selected?$"cn-2026.10.06-conditional{level}-v1":null;
        var model=CnConditionalBridge(job,drg?"DRG":"NIN",level,conditional,$"cn-2026.10.06-potencies{level}-v1");
        var index=0;
        void Press(string key)
        {
            var resolved=model.Actions().Single(a=>a.Key==key).LevelResolvedKey??key;
            Assert.That(model.Press(resolved,"input-"+index++,[target],nativeSequence:(ushort)(300+index)),Is.True,key);
            model.Advance(3);Assert.That(model.Faulted,Is.False,model.Failure);
        }
        if(kazematoi)foreach(var key in new[]{"SPINNING_EDGE","GUST_SLASH","ARMOR_CRUSH"})Press(key);
        if(combo)foreach(var key in drg?new[]{"TRUE_THRUST","DISEMBOWEL"}:new[]{"SPINNING_EDGE","GUST_SLASH"})Press(key);
        results.Clear();var before=enemy.Health;Press(action);
        var hit=results.Single(r=>r.State=="applied"&&r.FormulaRevision==CombatHitSettlement.Revision);
        var expected=drg?level==90?(combo?300:140)+(selected?0:40):combo?340:180:
            action=="AEOLIAN_EDGE"?level==90?(combo?380+(selected?0:20):200):combo?460:280:
            level==90?(combo?400+(selected?0:20):200):combo?500:300;
        if(kazematoi)expected+=100;
        Assert.That(hit.CalculationSteps!["effectivePotency"],Is.EqualTo(expected));
        Assert.That(hit.NominalAmount,Is.GreaterThan(0));Assert.That(before-enemy.Health,Is.EqualTo(results.Where(r=>r.State=="applied").Sum(r=>r.AppliedDelta)));
        if(selected)Assert.That(hit.Calibration,Does.Contain(conditional));
        else Assert.That(hit.Calibration,Does.Not.Contain("conditional"));
        if(kazematoi)Assert.That(Resource(model,"KAZEMATOI"),Is.EqualTo(1));
        var path=Path.Combine(TestContext.CurrentContext.WorkDirectory,$"conditional-{action}-{level}-{combo}-{selected}-{kazematoi}.json");
        File.WriteAllText(path,System.Text.Json.JsonSerializer.Serialize(new{JobId=job,Level=level,Action=action,Combo=combo,Selected=selected,Kazematoi=kazematoi,ExpectedPotency=expected,Hit=hit}));
        TestContext.AddTestAttachment(path);
    }

    [TestCase(90,"unknown",false)] [TestCase(100,"unknown",false)]
    [TestCase(90,"cn-2026.10.06-conditional100-v1",false)] [TestCase(100,"cn-2026.10.06-conditional90-v1",false)]
    [TestCase(90,"cn-2026.10.06-conditional90-v1",true)] [TestCase(100,"cn-2026.10.06-conditional100-v1",true)]
    public void CnConditionalPotenciesRejectMismatchedOrMissingContracts(int level,string conditional,bool missingBase)
    {
        Assert.Throws<InvalidOperationException>(()=>CnConditionalBridge(30,"NIN",level,conditional,missingBase?null:$"cn-2026.10.06-potencies{level}-v1"));
        Assert.That(results,Is.Empty);
    }

    [Test,Combinatorial]
    public void CnConditionalReaperKeepsEnhancementSeparateFromBase([Values("GIBBET","GALLOWS")] string action,[Values(90,100)] int level,[Values] bool enhanced,[Values] bool selected)
    {
        var model=CnConditionalBridge(39,"RPR",level,selected?$"cn-2026.10.06-conditional{level}-v1":null,$"cn-2026.10.06-potencies{level}-v1");
        var index=0;
        void Press(string key)
        {
            var resolved=model.Actions().Single(a=>a.Key==key).ResolvedKey??key;
            Assert.That(model.Press(resolved,"rpr-"+index++,[target],nativeSequence:(ushort)(400+index)),Is.True,key);
            model.Advance(3);Assert.That(model.Faulted,Is.False,model.Failure);
        }
        Press("SOUL_SLICE");Press("BLOOD_STALK");
        if(enhanced){Press(action=="GIBBET"?"GALLOWS":"GIBBET");Press("SOUL_SLICE");Press("BLOOD_STALK");}
        results.Clear();var before=enemy.Health;Press(action);
        var hit=results.Single(r=>r.State=="applied"&&r.FormulaRevision==CombatHitSettlement.Revision);
        var expected=(level==90?selected?460:520:560)+(enhanced?60:0);
        Assert.That(hit.CalculationSteps!["effectivePotency"],Is.EqualTo(expected));
        Assert.That(before-enemy.Health,Is.EqualTo(hit.AppliedDelta));
        var path=Path.Combine(TestContext.CurrentContext.WorkDirectory,$"conditional-{action}-{level}-{enhanced}-{selected}.json");
        File.WriteAllText(path,System.Text.Json.JsonSerializer.Serialize(new{JobId=39,Level=level,Action=action,Enhanced=enhanced,Selected=selected,ExpectedPotency=expected,Hit=hit}));
        TestContext.AddTestAttachment(path);
    }
}
