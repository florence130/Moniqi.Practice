using AnoMech.Control;using System.Text.Json;
namespace AnoMech.Tests;
public sealed class CombatMnkBrotherhoodProfileTests
{
    private const string Profile="cn-2026.10.06-owned-mnk-brotherhood-lifecycle-v1";
    private static JsonElement Chakra(JsonElement state)=>state.GetProperty("resources").EnumerateArray().Single(r=>r.GetProperty("key").GetString()=="CHAKRA");
    [Test] public void EarlyRetirementPreservesSpentChakraBelowFive()
    {
        using var engine=new EmbeddedJobEngine();engine.Dispatch(new{op="create",id="spent",job="MNK",level=90,ownedMnkEarth=true});
        Assert.That(engine.Dispatch(new{op="press",id="spent",action="BOOTSHINE",sequence="opener"}).GetProperty("accepted").GetBoolean(),Is.True);
        engine.Dispatch(new{op="advance",id="spent",seconds=2});
        Assert.That(engine.Dispatch(new{op="press",id="spent",action="BROTHERHOOD",sequence="buff"}).GetProperty("accepted").GetBoolean(),Is.True);var state=engine.Dispatch(new{op="advance",id="spent",seconds=1});
        var revision=state.GetProperty("partyResourceGrants").EnumerateArray().Single().GetProperty("revision").GetInt64();
        Assert.That(engine.Dispatch(new{op="press",id="spent",action="THE_FORBIDDEN_CHAKRA",sequence="spend"}).GetProperty("accepted").GetBoolean(),Is.True);state=engine.Dispatch(new{op="advance",id="spent",seconds=1});
        Assert.That(Chakra(state).GetProperty("value").GetInt32(),Is.Zero);
        var retired=engine.Dispatch(new{op="retireMnkBrotherhood",id="spent",profile=Profile,sequence="buff",revision});
        Assert.That(Chakra(retired.GetProperty("state")).GetProperty("value").GetInt32(),Is.Zero);
        Assert.That(Chakra(retired.GetProperty("state")).GetProperty("max").GetInt32(),Is.EqualTo(5));
    }
    [TestCase(70)][TestCase(80)][TestCase(90)] public void StaleRetirementCannotClobberLaterGrantAndNaturalExpiryIsIsolated(int level)
    {
        using var engine=new EmbeddedJobEngine();engine.Dispatch(new{op="create",id="mnk",job="MNK",level,ownedMnkEarth=true});
        engine.Dispatch(new{op="press",id="mnk",action="BROTHERHOOD",sequence="old"});var state=engine.Dispatch(new{op="advance",id="mnk",seconds=1});
        var old=state.GetProperty("partyResourceGrants").EnumerateArray().Single();var revision=old.GetProperty("revision").GetInt64();
        var retired=engine.Dispatch(new{op="retireMnkBrotherhood",id="mnk",profile=Profile,sequence="old",revision});Assert.That(retired.GetProperty("retired").GetBoolean(),Is.True);
        Assert.That(Chakra(retired.GetProperty("state")).GetProperty("max").GetInt32(),Is.EqualTo(5));
        for(var i=0;i<4;i++)engine.Dispatch(new{op="advance",id="mnk",seconds=30});
        engine.Dispatch(new{op="press",id="mnk",action="BROTHERHOOD",sequence="new"});state=engine.Dispatch(new{op="advance",id="mnk",seconds=1});
        Assert.That(Chakra(state).GetProperty("max").GetInt32(),Is.EqualTo(10));
        retired=engine.Dispatch(new{op="retireMnkBrotherhood",id="mnk",profile=Profile,sequence="old",revision});Assert.That(retired.GetProperty("retired").GetBoolean(),Is.False);
        Assert.That(Chakra(retired.GetProperty("state")).GetProperty("max").GetInt32(),Is.EqualTo(10));
        state=engine.Dispatch(new{op="advance",id="mnk",seconds=20});Assert.That(Chakra(state).GetProperty("max").GetInt32(),Is.EqualTo(5));
    }
    [TestCase(90,false)][TestCase(100,false)][TestCase(100,true)] public void OriginalProfilesRejectNativeRetirement(int level,bool owned)
    {
        using var engine=new EmbeddedJobEngine();engine.Dispatch(new{op="create",id="original",job="MNK",level,ownedMnkEarth=owned});
        engine.Dispatch(new{op="press",id="original",action="BROTHERHOOD",sequence="buff"});var state=engine.Dispatch(new{op="advance",id="original",seconds=1});
        var revision=state.GetProperty("partyResourceGrants").EnumerateArray().Single().GetProperty("revision").GetInt64();
        Assert.Throws<InvalidOperationException>(()=>engine.Dispatch(new{op="retireMnkBrotherhood",id="original",profile=Profile,sequence="buff",revision}));
    }
}
