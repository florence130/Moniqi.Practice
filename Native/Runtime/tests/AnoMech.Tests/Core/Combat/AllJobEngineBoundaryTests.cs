using System.Reflection;
using System.Runtime.Loader;
using AnoMech.Control;
using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class AllJobEngineBoundaryTests
{
    [Test]
    public void ReleaseGritCorrectionIsLimitedToOwnedLevel80And90And100Sessions()
    {
        using var engine = new EmbeddedJobEngine();
        foreach (var level in new[] { 70, 80, 90, 100 })
        foreach (var ownedTankStance in new[] { false, true })
        {
            var id = $"grit-{level}-{ownedTankStance}";
            engine.Dispatch(new { op = "create", id, job = "DRK", level, ownedTankStance });
            bool Press(string action) => engine.Dispatch(new { op = "press", id, action, sequence = action })
                .GetProperty("accepted").GetBoolean();
            Assert.That(Press("GRIT"), Is.True, id);
            engine.Dispatch(new { op = "advance", id, seconds = 3 });
            Assert.That(Press("RELEASE_GRIT"), Is.EqualTo(ownedTankStance && level is 80 or 90 or 100), id);
        }
    }

    [TestCase(90)]
    [TestCase(100)]
    public void ProvokeIsThirtySecondsPerCaster(int level)
    {
        using var engine = new EmbeddedJobEngine();
        foreach (var id in new[] { "mt", "ot" })
            engine.Dispatch(new { op = "create", id, job = "WAR", level });
        bool Press(string id, string sequence) => engine.Dispatch(new { op = "press", id, action = "PROVOKE", sequence })
            .GetProperty("accepted").GetBoolean();
        Assert.That(Press("mt", "first"), Is.True);
        Assert.That(Press("ot", "swap"), Is.True);
        engine.Dispatch(new { op = "advance", id = "mt", seconds = 29.9 });
        Assert.That(Press("mt", "early"), Is.False);
        engine.Dispatch(new { op = "advance", id = "mt", seconds = .2 });
        Assert.That(Press("mt", "ready"), Is.True);
    }

    [Test]
    public void EmbeddedRulesPrepareOnceWithoutAWorldOrAnInterpreter()
    {
        var task = CombatRulePreparation.Start();
        Assert.That(CombatRulePreparation.Start(), Is.SameAs(task));
        Assert.That(task.GetAwaiter().GetResult(), Is.Null);
        Assert.That(CombatRulePreparation.Start(), Is.SameAs(task));
    }

    [Test]
    public void OpeningCodePreparationIsSharedAndNeedsNoPracticeSession()
    {
        var task = OpeningCodePreparation.Start();
        Assert.That(OpeningCodePreparation.Start(), Is.SameAs(task));
        Assert.That(task.GetAwaiter().GetResult(), Is.Null);
        Assert.That(OpeningCodePreparation.Start(), Is.SameAs(task));
    }

    [Test]
    public void PreparedInterpreterStartsFreshAndOnlyDispatchesOnClaimingThread()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using (var cold = new EmbeddedJobEngine())
            cold.Dispatch(new { op = "create", id = "mt", job = "WAR", level = 90 });
        var synchronous = clock.Elapsed.TotalMilliseconds;
        using var preparation = new EmbeddedJobEngine.Preparation();
        var task = preparation.Start();
        Assert.That(preparation.Start(), Is.SameAs(task));
        task.GetAwaiter().GetResult();
        clock.Restart();
        using var engine = preparation.Take();
        var claim = clock.Elapsed.TotalMilliseconds;
        Assert.That(engine.DispatchRevision, Is.Zero);
        engine.Dispatch(new { op = "create", id = "mt", job = "WAR", level = 90 });
        TestContext.Progress.WriteLine($"Cold create {synchronous:F1} ms, prepared claim {claim:F1} ms, including create {clock.Elapsed.TotalMilliseconds:F1} ms");
        Assert.Throws<InvalidOperationException>(() => Task.Run(() => engine.Dispatch(new { op = "catalog" })).GetAwaiter().GetResult());
        Assert.That(engine.Dispatch(new { op = "snapshot", id = "mt" }).GetProperty("time").GetDouble(), Is.Zero);
        engine.Dispatch(new { op = "advance", id = "mt", seconds = 3 });
        using var retry = preparation.Take();
        Assert.That(retry.DispatchRevision, Is.Zero);
        retry.Dispatch(new { op = "create", id = "mt", job = "WAR", level = 90 });
        Assert.That(retry.Dispatch(new { op = "snapshot", id = "mt" }).GetProperty("time").GetDouble(), Is.Zero);
        Assert.That(engine.Dispatch(new { op = "snapshot", id = "mt" }).GetProperty("time").GetDouble(), Is.EqualTo(3));
    }

    [Test]
    public void RetrySharesPreparedCodeUntilTheLastOwnerLeavesButNeverSharesCombatState()
    {
        static AssemblyLoadContext ContextOf(EmbeddedJobEngine owner) => (AssemblyLoadContext)
            typeof(EmbeddedJobEngine).GetField("context", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

        using var preparation = new EmbeddedJobEngine.Preparation();
        preparation.Start().GetAwaiter().GetResult();
        using var first = preparation.Take();
        var context = ContextOf(first);
        Assert.That(context.IsCollectible, Is.True);
        var unloaded = 0;
        context.Unloading += _ => Interlocked.Increment(ref unloaded);
        first.Dispatch(new { op = "create", id = "seat", job = "WAR", level = 90 });
        first.Dispatch(new { op = "advance", id = "seat", seconds = 3 });
        using var retry = preparation.Take();
        Assert.That(ContextOf(retry), Is.SameAs(context));
        retry.Dispatch(new { op = "create", id = "seat", job = "SCH", level = 80 });
        first.Dispose();
        // An exit can race preparation of the next unused engine. The current
        // model must still be usable while its run is restoring the player.
        preparation.DiscardPending();
        preparation.DiscardPending();
        Assert.That(unloaded, Is.Zero);
        var fresh = retry.Dispatch(new { op = "snapshot", id = "seat" });
        Assert.That(fresh.GetProperty("time").GetDouble(), Is.Zero);
        Assert.That(fresh.GetProperty("job").GetString(), Is.EqualTo("SCH"));
        retry.Dispose();
        retry.Dispose();
        Assert.That(SpinWait.SpinUntil(() => Volatile.Read(ref unloaded) == 1, TimeSpan.FromSeconds(15)), Is.True);
        preparation.Start().GetAwaiter().GetResult();
        using var nextStay = preparation.Take();
        Assert.That(ContextOf(nextStay), Is.Not.SameAs(context));
        Assert.That(nextStay.DispatchRevision, Is.Zero);
    }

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
        Assert.Throws<EmbeddedJobEngine.RequestFailure>(()=>engine.Dispatch(new {op="create",id="limited",job="BLU",level=80}));
        engine.Dispatch(new {op="create",id="one",job="WAR"});
        engine.Dispatch(new {op="create",id="two",job="WAR"});
        var first=engine.Dispatch(new {op="press",id="one",action="HEAVY_SWING",sequence="1"});
        Assert.That(first.GetProperty("accepted").GetBoolean(),Is.True);
        var second=engine.Dispatch(new {op="snapshot",id="two"});
        Assert.That(second.GetProperty("time").GetDouble(),Is.Zero);
        Assert.That(second.GetProperty("cooldowns").EnumerateArray().Single(c=>c.GetProperty("key").GetString()=="cd_GCD").GetProperty("stacks").GetDouble(),Is.EqualTo(1));
        Assert.Throws<EmbeddedJobEngine.RequestFailure>(()=>engine.Dispatch(new {op="press",id="one",action="MAIM",sequence="1"}));
    }

    [TestCase(90)]
    [TestCase(100)]
    public void InterruptedRuinCanRestartImmediatelyWithoutRefundingOtherRecasts(int level)
    {
        using var engine = new EmbeddedJobEngine();
        const string id = "interrupt";
        engine.Dispatch(new { op = "create", id, job = "SMN", level, ownedParty = true,
            numericProfile = $"cn-2026.10.06-numeric{level}-v1" });
        void Press(string action, string sequence) => Assert.That(engine.Dispatch(new { op = "press", id, action, sequence })
            .GetProperty("accepted").GetBoolean(), Is.True, sequence);
        System.Text.Json.JsonElement Advance(double seconds) => engine.Dispatch(new { op = "advance", id, seconds });
        double Recast(string key) => engine.Dispatch(new { op = "snapshot", id }).GetProperty("cooldowns")
            .EnumerateArray().Single(c => c.GetProperty("key").GetString() == key).GetProperty("nextStack").GetDouble();
        Press("ENERGY_DRAIN", "ability");
        Advance(1);
        Press("RUIN_III", "first");
        Advance(.6);
        var ability = Recast("cd_ENERGY_DRAIN");
        Assert.That(ability, Is.Positive);
        Assert.That(Recast("cd_GCD"), Is.Positive);
        var cancel = new { op = "cancelInput", id, sequence = "first" };
        engine.Dispatch(cancel);
        Assert.That(Recast("cd_GCD"), Is.Zero);
        Assert.That(Recast("cd_ENERGY_DRAIN"), Is.EqualTo(ability));
        Press("RUIN_III", "retry");
        engine.Dispatch(cancel);
        Assert.That(Recast("cd_GCD"), Is.Positive);
        var hits = Advance(3).GetProperty("events").EnumerateArray().Where(e => e.GetProperty("kind").ValueEquals("damage"))
            .Select(e => e.GetProperty("args")[0]).Where(p => p.GetProperty("skill").ValueEquals("RUIN_III"));
        Assert.That(hits.Select(p => p.GetProperty("originSequence").GetString()), Is.EqualTo(new[] { "retry" }));
    }

    [Test]
    public void SummonerPhysickIsScopedToOwnedNumericSessions()
    {
        using var engine = new EmbeddedJobEngine();
        foreach (var level in new[] { 70, 80, 90, 100 })
        foreach (var owned in level >= 90 ? new[] { true, false } : new[] { false })
        {
            var id = $"physick-{level}-{owned}";
            if (owned) engine.Dispatch(new { op = "create", id, job = "SMN", level, ownedParty = true,
                numericProfile = $"cn-2026.10.06-numeric{level}-v1" });
            else engine.Dispatch(new { op = "create", id, job = "SMN", level });
            var rows = engine.Dispatch(new { op = "actions", id, actionId = 16230 }).GetProperty("actions");
            Assert.That(rows.GetArrayLength(), Is.EqualTo(owned ? 1 : 0));
            var seats = engine.Dispatch(new { op = "seatCandidates", id }).GetProperty("keys");
            Assert.That(seats.EnumerateArray().Any(k => k.GetString() == "PHYSICK"), Is.EqualTo(owned));
            if (owned) Assert.That(rows[0].GetProperty("availability").GetProperty("capturedManaCost").GetInt32(), Is.EqualTo(400));
            else
            {
                var refusal = Assert.Throws<EmbeddedJobEngine.RequestFailure>(() =>
                    engine.Dispatch(new { op = "press", id, action = "PHYSICK", sequence = "1" }));
                Assert.That(refusal!.Message, Does.Contain("(press): Unknown action for this job"));
            }
        }
    }

    [Test]
    public void DisposedSessionAndForeignJobActionsCannotBeReused()
    {
        using var engine = new EmbeddedJobEngine();
        engine.Dispatch(new {op="create",id="owned",job="WHM"});
        Assert.Throws<EmbeddedJobEngine.RequestFailure>(()=>engine.Dispatch(new {op="press",id="owned",action="HEAVY_SWING",sequence="1"}));
        engine.Dispatch(new {op="dispose",id="owned"});
        Assert.Throws<EmbeddedJobEngine.RequestFailure>(()=>engine.Dispatch(new {op="snapshot",id="owned"}));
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
