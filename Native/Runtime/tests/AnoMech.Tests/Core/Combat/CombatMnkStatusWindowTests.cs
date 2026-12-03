using System.Text.Json;
using AnoMech.Control;
namespace AnoMech.Tests;
public sealed class CombatMnkStatusWindowTests
{
    private static JsonElement Resource(JsonElement state,string key)=>state.GetProperty("resources").EnumerateArray().Single(r=>r.GetProperty("key").GetString()==key);
    [TestCase(70,"RIDDLE_OF_FIRE",20d,20.72d)]
    [TestCase(80,"RIDDLE_OF_FIRE",20d,20.72d)]
    [TestCase(90,"RIDDLE_OF_FIRE",20d,20.72d)]
    [TestCase(80,"RIDDLE_OF_WIND",15d,15.78d)]
    [TestCase(90,"RIDDLE_OF_WIND",15d,15.78d)]
    public void OwnedNativeStatusExpiresAtCnBoundaryWithoutChangingCooldownOrOriginalProfile(int level,string action,double duration,double sourceDuration)
    {
        using var engine=new EmbeddedJobEngine();
        engine.Dispatch(new{op="create",id="owned",job="MNK",level,ownedMnkEarth=true});
        engine.Dispatch(new{op="create",id="original",job="MNK",level});
        foreach(var id in new[]{"owned","original"})
        {var p=engine.Dispatch(new{op="press",id,action,sequence="buff"});Assert.That(p.GetProperty("accepted").GetBoolean(),Is.True);}
        var owned=engine.Dispatch(new{op="advance",id="owned",seconds=.01});var original=engine.Dispatch(new{op="advance",id="original",seconds=.01});
        Assert.That(Resource(owned,action).GetProperty("remaining").GetDouble(),Is.EqualTo(duration-.01).Within(.001));
        Assert.That(Resource(original,action).GetProperty("remaining").GetDouble(),Is.EqualTo(sourceDuration-.01).Within(.001));
        Assert.That(owned.GetProperty("cooldowns").GetRawText(),Is.EqualTo(original.GetProperty("cooldowns").GetRawText()));
        owned=engine.Dispatch(new{op="advance",id="owned",seconds=duration-.02});Assert.That(Resource(owned,action).GetProperty("value").GetInt32(),Is.EqualTo(1));
        owned=engine.Dispatch(new{op="advance",id="owned",seconds=.02});original=engine.Dispatch(new{op="advance",id="original",seconds=duration});
        Assert.That(Resource(owned,action).GetProperty("value").GetInt32(),Is.Zero);Assert.That(Resource(original,action).GetProperty("value").GetInt32(),Is.EqualTo(1));
    }
    [TestCase(false,"RIDDLE_OF_FIRE",20.1d)][TestCase(true,"RIDDLE_OF_FIRE",20.1d)]
    [TestCase(false,"RIDDLE_OF_WIND",15.1d)][TestCase(true,"RIDDLE_OF_WIND",15.1d)]
    public void Source100RetainsItsOriginalExtendedWindows(bool owned,string action,double seconds)
    {
        using var engine=new EmbeddedJobEngine();engine.Dispatch(new{op="create",id="source100",job="MNK",level=100,ownedMnkEarth=owned});
        Assert.That(engine.Dispatch(new{op="press",id="source100",action,sequence="buff"}).GetProperty("accepted").GetBoolean(),Is.True);
        var state=engine.Dispatch(new{op="advance",id="source100",seconds});Assert.That(Resource(state,action).GetProperty("value").GetInt32(),Is.EqualTo(1));
    }
    [Test] public void Native70DoesNotLearnWindEarly()
    {
        using var engine=new EmbeddedJobEngine();engine.Dispatch(new{op="create",id="owned70",job="MNK",level=70,ownedMnkEarth=true});
        var state=engine.Dispatch(new{op="snapshot",id="owned70"});
        Assert.That(engine.Dispatch(new{op="press",id="owned70",action="RIDDLE_OF_WIND",sequence="locked"}).GetProperty("accepted").GetBoolean(),Is.False);
        Assert.That(Resource(engine.Dispatch(new{op="snapshot",id="owned70"}),"RIDDLE_OF_WIND").GetRawText(),Is.EqualTo(Resource(state,"RIDDLE_OF_WIND").GetRawText()));
    }
}
