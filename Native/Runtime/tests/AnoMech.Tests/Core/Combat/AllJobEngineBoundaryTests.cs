using AnoMech.Control;

namespace AnoMech.Tests;

public sealed class AllJobEngineBoundaryTests
{
    [Test]
    public void SourceRevisionCannotMakeDisposedOrForeignThreadQueriesUsable()
    {
        using var engine = new EmbeddedJobEngine();
        Assert.That(engine.DispatchRevision, Is.Zero);
        engine.Dispatch(new { op = "catalog" });
        Assert.That(engine.DispatchRevision, Is.EqualTo(1));
        Assert.Throws<InvalidOperationException>(() => Task.Run(() => engine.DispatchRevision).GetAwaiter().GetResult());
        engine.Dispose();
        Assert.Throws<ObjectDisposedException>(() => _ = engine.DispatchRevision);
    }

    [Test]
    public void ShakeItOffDoesNotFaultTheEmbeddedEngineWhenItWritesADebugMessage()
    {
        using var engine = new EmbeddedJobEngine();
        engine.Dispatch(new { op = "create", id = "war-debug", job = "WAR", level = 90 });
        var press = engine.Dispatch(new { op = "press", id = "war-debug", action = "SHAKE_IT_OFF", sequence = "shake" });
        Assert.That(press.GetProperty("accepted").GetBoolean(), Is.True);
        var advanced = engine.Dispatch(new { op = "advance", id = "war-debug", seconds = 1 });
        Assert.That(advanced.GetProperty("time").GetDouble(), Is.EqualTo(1));
        Assert.That(engine.Dispatch(new { op = "actions", id = "war-debug" }).GetProperty("actions").GetArrayLength(), Is.GreaterThan(0));
    }

    [Test]
    public void FullJobPayloadLoadsInItsOwnContextWithoutNewDefaultAssemblyReferences()
    {
        var assembly = typeof(EmbeddedJobEngine).Assembly;
        Assert.That(assembly.GetReferencedAssemblies().Select(a=>a.Name), Does.Not.Contain("Jint"));
        foreach (var name in new[]{"Moniqi.JobEngine","Jint","Acornima"})
            Assert.That(assembly.GetManifestResourceNames(), Does.Contain("Moniqi.JobEngine.Payload."+name+".dll"));
        using var engine = new EmbeddedJobEngine();
        var catalog=engine.Dispatch(new {op="catalog"});
        Assert.That(catalog.GetProperty("jobs").GetArrayLength(),Is.EqualTo(21));
        Assert.Throws<InvalidOperationException>(()=>engine.Dispatch(new {op="create",id="limited",job="BLU",level=80}));
        engine.Dispatch(new {op="create",id="one",job="WAR"});
        engine.Dispatch(new {op="create",id="two",job="WAR"});
        var first=engine.Dispatch(new {op="press",id="one",action="HEAVY_SWING",sequence="1"});
        Assert.That(first.GetProperty("accepted").GetBoolean(),Is.True);
        var second=engine.Dispatch(new {op="snapshot",id="two"});
        Assert.That(second.GetProperty("time").GetDouble(),Is.Zero);
        Assert.That(second.GetProperty("cooldowns").EnumerateArray().Single(c=>c.GetProperty("key").GetString()=="cd_GCD").GetProperty("stacks").GetDouble(),Is.EqualTo(1));
        Assert.Throws<InvalidOperationException>(()=>engine.Dispatch(new {op="press",id="one",action="MAIM",sequence="1"}));
    }

    [Test]
    public void DisposedSessionAndForeignJobActionsCannotBeReused()
    {
        using var engine = new EmbeddedJobEngine();
        engine.Dispatch(new {op="create",id="owned",job="WHM"});
        Assert.Throws<InvalidOperationException>(()=>engine.Dispatch(new {op="press",id="owned",action="HEAVY_SWING",sequence="1"}));
        engine.Dispatch(new {op="dispose",id="owned"});
        Assert.Throws<InvalidOperationException>(()=>engine.Dispatch(new {op="snapshot",id="owned"}));
    }

    [Test]
    public void EmbeddedPayloadContainsPost70LevelAndManaCorrections()
    {
        using var engine=new EmbeddedJobEngine();
        Assert.That(engine.Dispatch(new {op="catalog"}).GetProperty("sourcePatch").GetString(),Is.EqualTo("7.5"));
        engine.Dispatch(new {op="create",id="sch",job="SCH",level=90});
        var physick=engine.Dispatch(new {op="actions",id="sch"}).GetProperty("actions").EnumerateArray().Single(a=>a.GetProperty("key").GetString()=="PHYSICK");
        Assert.That(physick.GetProperty("availability").GetProperty("capturedManaCost").GetInt32(),Is.EqualTo(400));
        Assert.That(engine.Dispatch(new {op="resolveAction",id="sch",action="CONCITATION"}).GetProperty("action").GetString(),Is.EqualTo("SUCCOR"));
        engine.Dispatch(new {op="create",id="gnb",job="GNB",level=90});
        var nebula=engine.Dispatch(new {op="press",id="gnb",action="GREAT_NEBULA",sequence="one"});
        Assert.That(nebula.GetProperty("accepted").GetBoolean(),Is.False);
        engine.Dispatch(new {op="create",id="brd",job="BRD",level=90});
        var volley=engine.Dispatch(new {op="actions",id="brd"}).GetProperty("actions").EnumerateArray().Single(a=>a.GetProperty("key").GetString()=="WIDE_VOLLEY");
        Assert.That(volley.GetProperty("id").GetInt32(),Is.EqualTo(36974));
    }
}
