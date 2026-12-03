using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrSanctitySourceSceneTests
{
    private static readonly uint[] Oids=[0x315C,0x313A,0x315F,0x3158,0x3139,0x313B,0x3130,0x315E];
    [TestCase(.05f)] [TestCase(.7f)]
    public void SecondTrioHasItsEightOriginalReadyAppearanceOwnersBeforeTheExistingCast(float dt)
    {
        using var f=new Fixture(dt);f.Advance(91f);Assert.That(f.Knights,Is.Empty);
        f.Advance(92.8f);var originals=f.Knights;Assert.That(originals,Has.Length.EqualTo(8));
        for(var i=0;i<Oids.Length;i++)
        {
            var actor=originals.Single(a=>a.BNpcBaseId==Oids[i]);
            var angle=i*MathF.PI/4;var expected=new Vector3(8*MathF.Sin(angle),0,-8*MathF.Cos(angle));
            Assert.That(Vector3.Distance(actor.Position,expected),Is.LessThan(.001));
            Assert.That(actor.Targetable,Is.False);Assert.That(f.Timeline(actor.EntityId,4562),Is.EqualTo(1));
        }
        f.Advance(104);Assert.That(f.Knights,Is.EquivalentTo(originals));
        foreach(var actor in originals)Assert.That(f.Timeline(actor.EntityId,7737),Is.EqualTo(1));
        Assert.That(f.Scenario.Encounter.Actors,Has.Count.EqualTo(1));
    }

    [TestCase(1)] [TestCase(3)]
    public void DeferredPacketArrivalWaitsForEachActualModelWithoutDuplicatingAppearance(int frames)
    {
        using var f=new Fixture(.05f,frames);f.Advance(92.8f);var originals=f.Knights;Assert.That(originals,Has.Length.EqualTo(8));
        foreach(var actor in originals)Assert.That(f.Timeline(actor.EntityId,4562),Is.EqualTo(1));
        f.Advance(100.5f);foreach(var actor in originals)Assert.That(f.Timeline(actor.EntityId,7737),Is.EqualTo(1));
        Assert.That(f.Knights,Is.EquivalentTo(originals));
        foreach(var actor in originals)((FakeBattleChara)actor.Proxy!).PlayingTimelines[7737]=.1f;
        f.Frame();foreach(var actor in originals)((FakeBattleChara)actor.Proxy!).PlayingTimelines.Remove(7737);
        f.Frame();Assert.That(originals.Count(a=>a.IsActive),Is.EqualTo(8));
        f.Advance(104);Assert.That(f.Knights.Select(a=>a.BNpcBaseId),Is.EquivalentTo(Oids));
    }

    [Test]
    public void MissingModelsCannotInventALateAppearanceOrWarp()
    {
        using var f=new Fixture(){AutoReady=false};f.Advance(100.5f);
        Assert.That(f.Knights,Is.Empty);f.AutoReady=true;f.Advance(104);Assert.That(f.Knights,Is.Empty);
        Assert.That(f.Scenario.Encounter.Hazards.Where(h=>h.ActionId==25570),Is.Empty);
    }

    [Test]
    public void BossWarpAndReturnUseItsOriginalIdentityAndLeaveAllRulePositionsUntouched()
    {
        using var f=new Fixture();f.Advance(99);var boss=f.Game.World.Children.OfType<SimEnemy>().Single(a=>a.BNpcBaseId==0x313C);
        var before=boss.Position;var oldWarps=f.Timeline(boss.EntityId,7737);var oldReturns=f.Timeline(boss.EntityId,7747);
        f.Advance(104);Assert.That(f.Timeline(boss.EntityId,7737),Is.EqualTo(oldWarps+1));Assert.That(f.Timeline(boss.EntityId,7747),Is.EqualTo(oldReturns+1));
        Assert.That(boss.Position,Is.EqualTo(before));Assert.That(boss.Targetable,Is.False);
        f.Advance(109);Assert.That(f.Timeline(boss.EntityId,7747),Is.EqualTo(oldReturns+1));
    }

    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")]
    public void TeardownCancelsTheOwnedSecondTrioWithoutLateHits(string operation)
    {
        using var f=new Fixture();f.Advance(104);var originals=f.Knights;Assert.That(originals,Has.Length.EqualTo(8));
        if(operation=="leave")f.Game.Leave();
        else f.Game.StartScenario(new(new DsrScenario(operation=="restart"?DsrStart.P2Thordan:DsrStart.P3Nidhogg,()=>true),new LocalPartyProvider(),null,0,19));
        for(var i=0;i<30;i++)f.Frame();Assert.That(originals.All(a=>!a.IsActive),Is.True);Assert.That(f.Rows(25570),Is.Empty);Assert.That(f.Rows(25571),Is.Empty);
    }

    private static string Id(uint id)=>id.ToString("X8");
    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};
        internal readonly DsrScenario Scenario=new(DsrStart.P2Thordan,()=>true);private readonly float dt;internal bool AutoReady=true;
        internal SimEnemy[] Knights=>Game.World.Children.OfType<SimEnemy>().Where(a=>a.IsActive&&Oids.Contains(a.BNpcBaseId)).ToArray();
        internal Fixture(float dt=.05f,int pendingFrames=0)
        {
            this.dt=dt;Fake.Timeline.Clock=()=>Game.Events.Elapsed;Fake.BattleCharas.PacketSpawnFrames=(pendingFrames,pendingFrames);
            DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>Game.Events.Elapsed));DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Fake.BattleCharas.Player.ClassJob=28;Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,19));Frame();
        }
        internal void Frame()
        {
            if(AutoReady)foreach(var actor in Game.World.Children.OfType<SimEnemy>())if(actor.Proxy is{} p&&Fake.BattleCharas.ActorAt(p.Slot) is{} native)native.IsModelReady=actor.BNpcBaseId!=0x233C;
            Fake.Frame(dt,Game.Tick);
        }
        internal void Advance(float time){while(Scenario.Encounter.Time<time)Frame();}
        internal Dictionary<string,string>[] Rows(int action)=>Fake.Timeline.Rows.Where(r=>r["kind"]=="ability"&&r["id"]==action.ToString()).ToArray();
        internal int Timeline(uint id,ushort timeline)=>Fake.Timeline.Rows.Count(r=>float.Parse(r["t"],System.Globalization.CultureInfo.InvariantCulture)>=90&&r["kind"]=="ac"&&r["actor"]==Id(id)&&r["id"]=="0x197"&&r["p"]==SimTimeline.Params(timeline));
        public void Dispose()=>Game.Dispose();
    }
}
