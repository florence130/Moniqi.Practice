using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using Rules=AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrPersistentTearTests
{
    [TestCase(.16f)] [TestCase(.3f)]
    public void BothOriginalWavesRemainPresentedWhenAFrameCrossesSpawnAndImpact(float delta)
    {
        using var f=new Fixture();
        while(f.Scenario.Encounter.Time<52)f.Frame(delta);
        var hazards=f.Scenario.Encounter.Hazards.Where(h=>h.ActionId==25304).ToArray();
        var tears=f.Tears();
        Assert.That(hazards,Has.Length.EqualTo(8));Assert.That(hazards.All(h=>h.Resolved),Is.True);
        Assert.That(tears,Has.Length.EqualTo(8));
        Assert.That(tears.Select(actor=>(actor.Position.X,actor.Position.Z)),Is.EquivalentTo(hazards.Select(h=>(h.Origin.X,h.Origin.Y))));
        var original=tears.Select(actor=>actor.EntityId).ToArray();
        var releases=f.Releases();Assert.That(releases,Is.EqualTo(8));
        for(var i=0;i<30;i++)f.Frame(delta);
        Assert.That(f.Tears().Select(actor=>actor.EntityId),Is.EqualTo(original));
        Assert.That(f.Releases(),Is.EqualTo(releases));
        Assert.That(hazards.All(h=>h.Radius==9&&h.PersistentUntil==90),Is.True);
    }

    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")]
    public void LatePresentedTearsAreStillOwnedByTheOriginalRun(string operation)
    {
        using var f=new Fixture();while(f.Scenario.Encounter.Time<52)f.Frame(.3f);
        var original=f.Tears();Assert.That(original,Has.Length.EqualTo(8));
        var releases=f.Releases();
        if(operation=="leave")f.Game.Leave();
        else f.Game.StartScenario(new(new DsrScenario(operation=="restart"?DsrStart.P1Knights:DsrStart.P2Thordan,()=>true),new LocalPartyProvider(),null,0,2026));
        for(var i=0;i<10;i++)f.Frame(.3f);
        Assert.That(original.All(actor=>!actor.IsActive),Is.True);Assert.That(f.Tears(),Is.Empty);
        Assert.That(f.Releases(),Is.EqualTo(releases));
    }

    [Test]
    public void TheOriginalPersistentDeadlineRetiresEveryActorWithoutRecreatingAnExpiredField()
    {
        using var f=new Fixture();while(f.Scenario.Encounter.Time<52)f.Frame(.3f);
        var original=f.Tears();Assert.That(original,Has.Length.EqualTo(8));var releases=f.Releases();
        while(f.Scenario.Encounter.Time+.3f<89.8f)f.Frame(.3f);
        Assert.That(original.All(actor=>actor.IsActive),Is.True);
        while(f.Scenario.Encounter.Time<90.2f)f.Frame(.3f);
        Assert.That(original.All(actor=>!actor.IsActive),Is.True);
        for(var i=0;i<10;i++)f.Frame(.3f);
        Assert.That(f.Tears(),Is.Empty);Assert.That(f.Releases(),Is.EqualTo(releases));
    }

    [TestCase(25304,5f,1)] [TestCase(25304,1f,0)] [TestCase(26409,5f,0)]
    public void FirstLateUpdateOnlyCreatesAnActuallyLivingPersistentTear(int action,float until,int count)
    {
        var fake=FakeGame.Install();using var world=new SimWorld(new EventScheduler());
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>world.Events.Elapsed));
        var e=new Rules.DsrEncounter(2026){ProtectedPractice=true};e.SetPaused(false);
        var h=new Rules.Hazard{ActionId=action,Shape=Rules.Shape.Circle,Resolve=.1f,Radius=9,PersistentUntil=until};
        e.Hazards.Add(h);e.Advance(.3f);Assert.That(h.Resolved,Is.True);
        if(until==1)e.Advance(1);
        var scene=new DsrHazardActors();scene.Update(e,world);scene.Update(e,world);
        Assert.That(world.Children.OfType<SimEnemy>().Count(),Is.EqualTo(count));
        Assert.That(fake.Timeline.Rows.Any(row=>row["kind"]=="ability"),Is.False);
        scene.Clear();Assert.That(world.Children.OfType<SimEnemy>().All(actor=>!actor.IsActive),Is.True);
    }

    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};
        internal readonly DsrScenario Scenario=new(DsrStart.P1Knights,()=>true);
        internal Fixture()
        {
            DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Fake.BattleCharas.Player.ClassJob=28;
            Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame(.05f);
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,2026));Frame(.05f);
        }
        internal void Frame(float delta)=>Fake.Frame(delta,Game.Tick);
        internal SimEnemy[] Tears()=>Game.World.Children.OfType<SimEnemy>().Where(actor=>actor.IsActive&&actor.BNpcBaseId==0x330F).ToArray();
        internal int Releases()=>Fake.Timeline.Rows.Count(row=>row["kind"]=="ability"&&row["id"]=="25304");
        public void Dispose()=>Game.Dispose();
    }
}
