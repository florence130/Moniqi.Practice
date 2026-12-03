using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;

namespace AnoMech.Tests.Core.Combat;

public sealed class CombatPlayerModelClockTests
{
    [Test]
    public void FeedbackMapsAgainstCurrentPlayerFrameAndRetainsPastEventIdentity()
    {
        var clock=CombatPlayerModelClock.Select(23,90,true,false,100)!;
        clock.AdvanceTo(100.08,_=>{});
        Assert.That(clock.SourceEventTime(100.10,.08),Is.EqualTo(.10).Within(1e-12));
        Assert.That(clock.SourceEventTime(100.04,.08),Is.EqualTo(.04).Within(1e-12));
        Assert.That(clock.Current,Is.EqualTo(100.08));
    }
    private static IEnumerable<uint> Jobs => CombatJobCatalog.Jobs.Select(j => j.JobId);

    [TestCaseSource(nameof(Jobs))]
    public void Actual90SelectsIndependentClockForEveryStandardJob(uint job)
        => Assert.That(CombatPlayerModelClock.Select(job, 90, true, false, 0)!.Profile,
            Is.EqualTo(CombatPlayerModelClock.Actual90));

    [TestCase(70)] [TestCase(80)] [TestCase(90)] [TestCase(100)]
    public void UnselectedPathsRetainTheirExistingClock(int level)
        => Assert.That(CombatPlayerModelClock.Select(23, level, false, false, 0), Is.Null);

    [Test]
    public void OwnedMnk100UsesSeparateContract()
        => Assert.That(CombatPlayerModelClock.Select(20, 100, false, true, 0)!.Profile,
            Is.EqualTo(CombatPlayerModelClock.ActualMnk100));

    [TestCase(23u,100,true,false)] [TestCase(23u,100,false,true)]
    [TestCase(20u,90,false,true)] [TestCase(20u,100,true,true)]
    [TestCase(36u,90,true,false)] [TestCase(23u,80,true,false)]
    public void MismatchedOwnershipDoesNotCreateAClock(uint job,int level,bool actual,bool mnk)
        => Assert.Throws<InvalidOperationException>(() => CombatPlayerModelClock.Select(job,level,actual,mnk,0));

    [Test]
    public void InputBoundaryConsumesRealElapsedTimeOnceWithoutEarlyCooldownAdmission()
    {
        using var engine = new EmbeddedJobEngine();
        var id = "clock-gcd";
        engine.Dispatch(new { op="create", id, job="BRD", level=90,
            numericProfile="cn-2026.10.06-numeric90-v1", stats=new { skillSpeed=527 } });
        var clock=CombatPlayerModelClock.Select(23,90,true,false,100)!;
        var last=engine.Dispatch(new {op="press",id,action="IRON_JAWS",sequence="prior"});
        Assert.That(last.GetProperty("accepted").GetBoolean(),Is.True);
        void Advance(double seconds) => last=engine.Dispatch(new {op="advance",id,seconds});
        clock.AdvanceTo(102.375621795654297,Advance);
        clock.AdvanceTo(102.4741928820800823,Advance);
        var early=engine.Dispatch(new {op="press",id,action="STORMBITE",sequence="early"});
        Assert.That(early.GetProperty("accepted").GetBoolean(),Is.False);
        clock.AdvanceTo(102.48333433333333,Advance);
        var ready=engine.Dispatch(new {op="press",id,action="STORMBITE",sequence="ready"});
        Assert.That(ready.GetProperty("accepted").GetBoolean(),Is.True);
        clock.AdvanceTo(102.48333433333333,_=>Assert.Fail("Same-time frame/commit must not advance twice"));
        clock.AdvanceTo(102.5,Advance);
        Assert.That(last.GetProperty("time").GetDouble(),Is.EqualTo(2.5).Within(1e-9));
    }

    [Test]
    public void SubBatchFramesApplyEachBarrageArrowOnceAndKeepOneSnapshot()
    {
        using var engine = new EmbeddedJobEngine(); var id="clock-barrage";
        engine.Dispatch(new {op="create",id,job="BRD",level=90,
            numericProfile="cn-2026.10.06-numeric90-v1",barrageProfile="cn-2026.10.06-barrage90-v1"});
        var clock=CombatPlayerModelClock.Select(23,90,true,false,0)!;
        Assert.That(engine.Dispatch(new {op="press",id,action="BARRAGE",sequence="buff"}).GetProperty("accepted").GetBoolean(),Is.True);
        var hits=new List<JsonElement>();
        void Advance(double seconds)
        {
            var state=engine.Dispatch(new {op="advance",id,seconds,autoEnabled=false});
            hits.AddRange(state.GetProperty("events").EnumerateArray().Where(e=>e.GetProperty("kind").GetString()=="damage" &&
                e.GetProperty("args")[0].GetProperty("skill").GetString()=="REFULGENT_ARROW")
                .Select(e=>e.GetProperty("args")[0].Clone()));
        }
        clock.AdvanceTo(1,Advance);
        Assert.That(engine.Dispatch(new {op="press",id,action="REFULGENT_ARROW",sequence="cast"}).GetProperty("accepted").GetBoolean(),Is.True);
        for(var i=1;i<=146;i++)clock.AdvanceTo(1+i*.01,Advance);
        Assert.That(hits,Is.Empty);
        clock.AdvanceTo(2.471,Advance);Assert.That(hits,Has.Count.EqualTo(1));
        clock.AdvanceTo(2.471,_=>Assert.Fail("A frame and its input flush share elapsed time"));
        clock.AdvanceTo(2.605,Advance);Assert.That(hits,Has.Count.EqualTo(2));
        clock.AdvanceTo(2.738,Advance);Assert.That(hits,Has.Count.EqualTo(3));
        Assert.That(hits.Select(h=>h.GetProperty("snapshotTime").GetDouble()).Distinct().ToArray(),Has.Length.EqualTo(1));
        Assert.That(hits.Select(h=>h.GetProperty("barrage").GetProperty("index").GetInt32()),Is.EqualTo(new[]{0,1,2}));
    }

    [Test]
    public void PauseDoesNotExpireBuffOrAdvanceSourceTime()
    {
        using var engine = new EmbeddedJobEngine(); var id="clock-pause";
        engine.Dispatch(new{op="create",id,job="BRD",level=90});
        engine.Dispatch(new{op="press",id,action="BARRAGE",sequence="buff"});
        var clock=CombatPlayerModelClock.Select(23,90,true,false,40)!;
        JsonElement state=default;
        clock.AdvanceTo(45,s=>state=engine.Dispatch(new{op="advance",id,seconds=s}));
        for(var i=0;i<100;i++)clock.AdvanceTo(45,_=>Assert.Fail("Paused encounter time must not advance"));
        Assert.That(state.GetProperty("resources").EnumerateArray().Single(r=>r.GetProperty("key").GetString()=="BARRAGE")
            .GetProperty("remaining").GetDouble(),Is.EqualTo(5).Within(1e-9));
    }

    [Test]
    public void PartiallyAppliedAdvanceCannotReplayAfterFailure()
    {
        var clock=CombatPlayerModelClock.Select(23,90,true,false,0)!;var applied=0;
        Assert.Throws<InvalidOperationException>(()=>clock.AdvanceTo(.02,_=>{applied++;throw new InvalidOperationException("after application");}));
        Assert.That(clock.Faulted,Is.True);
        Assert.Throws<InvalidOperationException>(()=>clock.AdvanceTo(.02,_=>applied++));
        Assert.That(applied,Is.EqualTo(1));
    }

    [TestCase(-1d)] [TestCase(31d)] [TestCase(double.NaN)] [TestCase(double.PositiveInfinity)]
    public void InvalidClockDiscontinuityStopsWithoutCallingSource(double now)
    {
        var clock=CombatPlayerModelClock.Select(23,90,true,false,0)!;
        Assert.Throws<ArgumentOutOfRangeException>(()=>clock.AdvanceTo(now,_=>Assert.Fail("Invalid elapsed time")));
        Assert.That(clock.Faulted,Is.True);
    }

    [Test]
    public void ReentrantCallbackCannotConsumeTheSameTimeOrLaterEffects()
    {
        var clock=CombatPlayerModelClock.Select(23,90,true,false,0)!;var calls=0;
        Assert.Throws<InvalidOperationException>(()=>clock.AdvanceTo(.02,_=>{
            calls++;clock.AdvanceTo(.03,_=>calls++);
        }));
        Assert.That(calls,Is.EqualTo(1));Assert.That(clock.Faulted,Is.True);
    }
}
