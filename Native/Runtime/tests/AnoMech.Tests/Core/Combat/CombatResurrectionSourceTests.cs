using System.Text.Json;using AnoMech.Control;using AnoMech.Core.Combat;
namespace AnoMech.Tests;
public sealed class CombatResurrectionSourceTests
{
 private static decimal Resource(JsonElement state,string key)=>state.GetProperty("resources").EnumerateArray().Single(r=>r.GetProperty("key").GetString()==key).GetProperty("value").GetDecimal();
 private static JsonElement Action(EmbeddedJobEngine engine,string id,string action)=>engine.Dispatch(new{op="actions",id}).GetProperty("actions").EnumerateArray().Single(a=>a.GetProperty("key").GetString()==action);
 [TestCase(90)][TestCase(100)]
 public void ManagedLifePreservesConfiguredDefaultsAndRecoveryClocks(int level)
 {
  using var engine=new EmbeddedJobEngine();
  static string[] Personal(JsonElement state)=>state.GetProperty("resources").EnumerateArray()
   .Where(r=>!r.GetProperty("key").ValueEquals("MANA")).Select(r=>r.GetRawText()).ToArray();
  foreach(var job in CombatJobCatalog.Jobs.Select(j=>j.Key))
  {
   var initial=engine.Dispatch(new{op="create",id=job,job,level,ownedParty=true,ownedResurrection=true,
    ownedPartner=job=="DNC",ownedFriendlyLinks=true,numericProfile=level==90?CombatHitSettlement.Level90:CombatHitSettlement.Level100});
   var dead=engine.Dispatch(new{op="sourceDeath",id=job,target="actor",revision=1}).GetProperty("state");
   Assert.That(dead.GetProperty("sourceCanAct").GetBoolean(),Is.False,job);
   var revived=engine.Dispatch(new{op="sourceRevived",id=job,target="actor",revision=2,mana=2000}).GetProperty("state");
   Assert.That(Personal(revived),Is.EqualTo(Personal(initial)),job);
   Assert.That(Resource(revived,"MANA"),Is.EqualTo(2000m),job);
   Assert.That(revived.GetProperty("cooldowns").GetRawText(),Is.EqualTo(initial.GetProperty("cooldowns").GetRawText()),job);
   Assert.That(revived.GetProperty("sourceCanAct").GetBoolean(),Is.True,job);
  }
 }
 [TestCase(70)][TestCase(80)][TestCase(90)][TestCase(100)]
 public void WithoutNumericContractOwnedLifeTransitionIsUnavailable(int level)
 {
  using var engine=new EmbeddedJobEngine();
  engine.Dispatch(new{op="create",id="legacy",job="PLD",level,ownedParty=true,ownedResurrection=true});
  Assert.Throws<InvalidOperationException>(()=>engine.Dispatch(new{op="sourceDeath",id="legacy",target="actor",revision=1}));
 }
 [TestCase("WHM","RAISE",125)][TestCase("SCH","RESURRECTION",173)][TestCase("AST","ASCEND",3603)][TestCase("SGE","EGEIRO",24287)][TestCase("SMN","RESURRECTION",173)][TestCase("RDM","VERRAISE",7523)]
 public void OwnedPayloadRetainsOriginalCastCostCooldownAndDistinctApplicationTiming(string job,string action,int nativeId)
 {using var engine=new EmbeddedJobEngine();foreach(var id in new[]{"original","owned"})engine.Dispatch(new{op="create",id,job,level=90,ownedResurrection=id=="owned"});var a=Action(engine,"original",action);var b=Action(engine,"owned",action);Assert.That(b.GetProperty("availability").GetRawText(),Is.EqualTo(a.GetProperty("availability").GetRawText()));Assert.That(b.GetProperty("resurrection").GetBoolean(),Is.True);Assert.That(a.GetProperty("resurrection").GetBoolean(),Is.False);Assert.That(a.GetProperty("availability").GetProperty("capturedManaCost").GetInt32(),Is.EqualTo(2400));foreach(var id in new[]{"original","owned"})Assert.That(engine.Dispatch(new{op="press",id,action,sequence="input"}).GetProperty("accepted").GetBoolean(),Is.True);var original=engine.Dispatch(new{op="advance",id="original",seconds=12});var owned=engine.Dispatch(new{op="advance",id="owned",seconds=12});Assert.That(Resource(owned,"MANA"),Is.EqualTo(Resource(original,"MANA")));Assert.That(owned.GetProperty("cooldowns").GetRawText(),Is.EqualTo(original.GetProperty("cooldowns").GetRawText()));var evt=owned.GetProperty("events").EnumerateArray().Single(e=>e.GetProperty("kind").GetString()=="resurrection").GetProperty("args")[0];Assert.That(evt.GetProperty("actionId").GetInt32(),Is.EqualTo(nativeId));Assert.That(evt.GetProperty("originSequence").GetString(),Is.EqualTo("input"));Assert.That(evt.GetProperty("applicationTime").GetDouble(),Is.GreaterThan(evt.GetProperty("snapshotTime").GetDouble()));Assert.That(original.GetProperty("events").EnumerateArray().Any(e=>e.GetProperty("kind").GetString()=="resurrection"),Is.False);}
 [TestCase("WHM","RAISE")][TestCase("SCH","RESURRECTION")][TestCase("AST","ASCEND")][TestCase("SGE","EGEIRO")][TestCase("SMN","RESURRECTION")][TestCase("RDM","VERRAISE")]
 public void SwiftcastUsesOriginalInstantConsumptionWithoutASecondCastTimer(string job,string action)
 {using var engine=new EmbeddedJobEngine();engine.Dispatch(new{op="create",id="swift",job,level=90,ownedResurrection=true});engine.Dispatch(new{op="press",id="swift",action="SWIFTCAST",sequence="swift"});engine.Dispatch(new{op="advance",id="swift",seconds=.8});Assert.That(Action(engine,"swift",action).GetProperty("availability").GetProperty("instantCast").GetBoolean(),Is.True);engine.Dispatch(new{op="press",id="swift",action,sequence="raise"});var state=engine.Dispatch(new{op="advance",id="swift",seconds=2});Assert.That(Resource(state,"SWIFTCAST"),Is.Zero);Assert.That(state.GetProperty("events").EnumerateArray().Count(e=>e.GetProperty("kind").GetString()=="resurrection"),Is.EqualTo(1));}
 [Test]public void VerraiseConsumesOriginalDualcastFromARealPreviousHardcast()
 {using var engine=new EmbeddedJobEngine();engine.Dispatch(new{op="create",id="dual",job="RDM",level=90,ownedResurrection=true});engine.Dispatch(new{op="press",id="dual",action="VERCURE",sequence="hardcast"});var state=engine.Dispatch(new{op="advance",id="dual",seconds=3});Assert.That(Resource(state,"DUALCAST"),Is.EqualTo(1));Assert.That(Action(engine,"dual","VERRAISE").GetProperty("availability").GetProperty("instantCast").GetBoolean(),Is.True);engine.Dispatch(new{op="press",id="dual",action="VERRAISE",sequence="raise"});state=engine.Dispatch(new{op="advance",id="dual",seconds=2});Assert.That(Resource(state,"DUALCAST"),Is.Zero);Assert.That(state.GetProperty("events").EnumerateArray().Count(e=>e.GetProperty("kind").GetString()=="resurrection"),Is.EqualTo(1));}
}
