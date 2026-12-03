using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrHolyBladedanceArrivalTests
{
    [TestCase(1,.05f)] [TestCase(3,.05f)] [TestCase(1,.7f)]
    public void ActualDeferredPacketArrivalMustNotLoseTheFirstOfSixResponsesPerOriginalSource(int arrivalFrames,float frameSeconds)
    {
        using var f=new Fixture(frameSeconds);f.Advance(59);f.Fake.BattleCharas.PacketSpawnFrames=(arrivalFrames,arrivalFrames);
        f.Advance(64.3f);
        var cues=f.Scenario.Encounter.Cues.Where(c=>c.Kind=="Resolve"&&c.ActionId==25299).ToArray();
        Assert.That(cues,Has.Length.EqualTo(12),"The original real rule hit anchors cannot be changed to wait for a presentation actor.");
        var responses=f.Rows;Assert.That(responses,Has.Length.EqualTo(12));
        var helpers=f.Helpers;Assert.That(helpers,Has.Length.EqualTo(2));
        foreach(var helper in helpers)
        {
            Assert.That(helper.PacketSpawnPending,Is.False);Assert.That(helper.Health,Is.EqualTo(1));
            var slot=helper.SpawnConfig.NameId==3634?0:1;
            var rows=responses.Where(r=>r["actor"]==helper.EntityId.ToString("X8")).ToArray();Assert.That(rows,Has.Length.EqualTo(6));
            var expected=cues.Where(c=>c.TargetSlot==slot).ToArray();
            for(var i=0;i<6;i++)
            {
                Assert.That(rows[i]["target"],Is.EqualTo(helper.EntityId.ToString("X8")));
                Assert.That(rows[i]["targets"].Split(' ',StringSplitOptions.RemoveEmptyEntries),Is.EquivalentTo(expected[i].ResolvedHitSlots!.Select(s=>f.Game.World.Party.Get(s)!.EntityId.ToString("X8"))));
                Assert.That(rows[i]["damage_type"],Is.Empty);
            }
        }
        f.Advance(66);Assert.That(f.Rows,Has.Length.EqualTo(12),"Late ready/repeated frames cannot replay the first hit or duplicate later ones.");
    }

    [Test]
    public void ExistingWindupNodePreparesBothPendingMeshlessSourcesWithoutWaitingOrEmittingAnEarlyHit()
    {
        using var f=new Fixture();f.Advance(60.25f);f.Fake.BattleCharas.PacketSpawnFrames=(3,3);f.Advance(60.41f);
        var helpers=f.Helpers;Assert.That(helpers,Has.Length.EqualTo(2));
        Assert.That(helpers.All(h=>h.PacketSpawnPending&&h.Proxy is{Exists:false}),Is.True);
        Assert.That(f.Rows,Is.Empty);
        Assert.That(f.Fake.Timeline.Rows.Count(r=>r["kind"]=="ability"&&r["id"]=="25298"),Is.EqualTo(2),"Original body windups do not wait for their independent helper packets.");
        f.Advance(61.2f);Assert.That(f.Helpers,Is.EquivalentTo(helpers));Assert.That(helpers.All(h=>!h.PacketSpawnPending&&h.Proxy is{Exists:true}),Is.True);
        Assert.That(f.Rows,Is.Empty);f.Advance(64.2f);Assert.That(f.Rows,Has.Length.EqualTo(12));
    }

    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")]
    public void PendingWarmupPacketsAreOwnedByTheirRunAndCannotArriveOrReplayAfterTeardown(string operation)
    {
        using var f=new Fixture();f.Advance(60.25f);f.Fake.BattleCharas.PacketSpawnFrames=(3,3);f.Advance(60.41f);
        var helpers=f.Helpers;Assert.That(helpers,Has.Length.EqualTo(2));Assert.That(helpers.All(h=>h.PacketSpawnPending),Is.True);
        f.Fake.BattleCharas.PacketSpawnFrames=(0,0);
        if(operation=="leave")f.Game.Leave();
        else f.Game.StartScenario(new(new DsrScenario(operation=="restart"?DsrStart.P2Thordan:DsrStart.P3Nidhogg,()=>true),new LocalPartyProvider(),null,0,19));
        for(var i=0;i<30;i++)f.Frame();
        Assert.That(helpers.All(h=>!h.IsActive),Is.True);Assert.That(f.Helpers,Is.Empty);Assert.That(f.Rows,Is.Empty);
    }

    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};
        internal readonly DsrScenario Scenario=new(DsrStart.P2Thordan,()=>true);private readonly float frameSeconds;
        internal Fixture(float frameSeconds=.05f)
        {
            this.frameSeconds=frameSeconds;Fake.Timeline.Clock=()=>Game.Events.Elapsed;
            DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>Game.Events.Elapsed));DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Fake.BattleCharas.Player.ClassJob=28;Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,19));Frame();
        }
        internal SimEnemy[] Helpers=>Game.World.Children.OfType<SimEnemy>().Where(a=>a.BNpcBaseId==0x233C&&a.SpawnConfig.NameId is 3634 or 3635).ToArray();
        internal Dictionary<string,string>[] Rows=>Fake.Timeline.Rows.Where(r=>r["kind"]=="ability"&&r["id"]=="25299").ToArray();
        internal void Frame()
        {
            foreach(var actor in Game.World.Children.OfType<SimEnemy>())if(actor.Proxy is{} p&&Fake.BattleCharas.ActorAt(p.Slot) is{} native)
                native.IsModelReady=actor.BNpcBaseId!=0x233C;
            Fake.Frame(frameSeconds,Game.Tick);
        }
        internal void Advance(float time){while(Scenario.Encounter.Time<time)Frame();}
        public void Dispose()=>Game.Dispose();
    }
}
