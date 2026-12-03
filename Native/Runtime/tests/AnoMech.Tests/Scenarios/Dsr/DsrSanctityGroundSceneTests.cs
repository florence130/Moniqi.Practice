using System.Text.Json;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrSanctityGroundSceneTests
{
    private static readonly uint[] BodyOids=[0x313B,0x315C,0x315E,0x315F,0x313A];
    private static readonly int[] GroundActions=[25575,28591,28592,29564,28651];

    [TestCase(.05f,0)] [TestCase(.05f,3)] [TestCase(.7f,1)] [TestCase(.7f,3)]
    public void OriginalFiveBodiesAndTwentyFiveHelpersPresentTheExistingWholeGroundSegment(float dt,int frames)
    {
        using var f=new Fixture(dt,frames);f.Advance(99);var bodies=f.Bodies;Assert.That(bodies,Has.Length.EqualTo(5));
        var identities=bodies.ToDictionary(a=>a.BNpcBaseId,a=>a.EntityId);
        f.Advance(100.6f);foreach(var actor in bodies)((FakeBattleChara)actor.Proxy!).PlayingTimelines[7737]=.1f;
        f.Frame();foreach(var actor in bodies)((FakeBattleChara)actor.Proxy!).PlayingTimelines.Remove(7737);
        f.Advance(125);
        foreach(var oid in BodyOids.Where(oid=>oid!=0x313A))Assert.That(f.Timeline(identities[oid],7747),Is.EqualTo(1));
        foreach(var action in new[]{28590,25574,29563,25576})Assert.That(f.Rows("cast",action),Has.Length.EqualTo(1));
        f.Advance(147.5f);
        Assert.That(f.Timeline(identities[0x313A],7747),Is.EqualTo(1));
        foreach(var action in new[]{28590,25574,29563,25576,28650})
        {
            var row=f.Rows("ability",action).Single();Assert.That(identities.Values.Select(Id),Does.Contain(row["actor"]));
            Assert.That(row["targets"],Is.EqualTo(row["actor"]));Assert.That(row["damage_type"],Is.Empty);
        }
        foreach(var action in GroundActions.Append(25308))
        {
            var cues=f.Scenario.Encounter.Cues.Where(c=>c.Kind=="Resolve"&&c.ActionId==action).ToArray();var rows=f.Rows("ability",action);
            Assert.That(rows,Has.Length.EqualTo(action==25575||action==28591?4:action is 29564 or 28651?8:1));
            Assert.That(cues,Has.Length.EqualTo(rows.Length));
            for(var i=0;i<rows.Length;i++)
            {
                Assert.That(rows[i]["targets"].Split(' ',StringSplitOptions.RemoveEmptyEntries),Is.EquivalentTo(cues[i].ResolvedHitSlots!.Select(s=>Id(f.Game.World.Party.Get(s)!.EntityId))));
                Assert.That(rows[i]["damage_type"],Is.Empty);
                var packet=f.Fake.BattleCharas.ActionEffects.Where(e=>e.Effect.ActionId==action).ToArray()[i];
                Assert.That(packet.Effect.Position.X,Is.EqualTo(cues[i].Position.X+100).Within(.001));
                Assert.That(packet.Effect.Position.Z,Is.EqualTo(cues[i].Position.Y+100).Within(.001));
                if(action==25308)Assert.That(packet.Source,Is.EqualTo(identities[0x313A]));
                else Assert.That(f.Helpers.Any(h=>h.EntityId==packet.Source&&h.BNpcBaseId==0x233C),Is.True);
            }
        }
        Assert.That(f.Helpers,Has.Length.EqualTo(25));
        Assert.That(f.Fake.BattleCharas.ActionEffects.Where(e=>GroundActions.Contains((int)e.Effect.ActionId)).Select(e=>e.Source).Distinct().Count(),Is.EqualTo(25));
        Assert.That(f.Helpers.All(h=>!h.Proxy!.IsCasting),Is.True);
        Assert.That(f.Rows("cast",25308),Has.Length.EqualTo(1));
        Assert.That(f.Scenario.Encounter.Hazards.Where(h=>h.ActionId is 29564 or 28651).All(h=>h.Radius==3&&h.MaxCount==1),Is.True);
        f.Advance(151.5f);Assert.That(bodies.All(a=>!a.IsActive),Is.True);
    }

    [Test]
    public void DeadHelperCancelsItsRealNativeOnlyBarWithoutDeletingOrReplayingTheTower()
    {
        using var f=new Fixture();f.Advance(131.2f);var tower=f.Helpers.First(a=>a.Casting.ActionId==29564);
        var id=tower.EntityId;var native=f.Fake.BattleCharas.ActorAt(tower.Proxy!.Slot)!;
        Assert.That(native.IsCasting,Is.True);tower.ApplyDamage(tower.Health,7,"owned tower transport dies");f.Frame();
        Assert.That(native.IsCasting,Is.False);f.Advance(134);
        Assert.That(f.Rows("ability",29564),Has.Length.EqualTo(7));
        Assert.That(f.Rows("ability",29564).Any(r=>r["actor"]==Id(id)),Is.False);
        Assert.That(f.Scenario.Encounter.Cues.Count(c=>c.ActionId==29564&&c.Kind=="Resolve"),Is.EqualTo(8));
    }

    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")]
    public void RunBoundaryCancelsActualPendingNativeBarsBeforeOwnedSourcesDisappear(string operation)
    {
        using var f=new Fixture();f.Advance(131.2f);var helpers=f.Helpers;var bodies=f.Bodies;
        var native=helpers.Select(a=>f.Fake.BattleCharas.ActorAt(a.Proxy!.Slot)!).ToArray();
        Assert.That(native.Any(a=>a.IsCasting),Is.True);var before=f.Rows("ability",29564).Length;
        if(operation=="leave")f.Game.Leave();
        else f.Game.StartScenario(new(new DsrScenario(operation=="restart"?DsrStart.P2Thordan:DsrStart.P3Nidhogg,()=>true),new LocalPartyProvider(),null,0,19));
        for(var i=0;i<30;i++)f.Frame();
        Assert.That(native.All(a=>!a.IsCasting),Is.True);Assert.That(helpers.Concat(bodies).All(a=>!a.IsActive),Is.True);
        Assert.That(f.Rows("ability",29564),Has.Length.EqualTo(before));
    }

    private static string Id(uint id)=>id.ToString("X8");
    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};
        internal readonly DsrScenario Scenario=new(DsrStart.P2Thordan,()=>true);private readonly float dt;
        internal SimEnemy[] Bodies=>Game.World.Children.OfType<SimEnemy>().Where(a=>a.IsActive&&BodyOids.Contains(a.BNpcBaseId)).ToArray();
        internal SimEnemy[] Helpers
        {
            get
            {
                using var doc=JsonDocument.Parse(JsonSerializer.Serialize(Scenario.SanctityGroundSceneSnapshot));
                var ids=doc.RootElement.GetProperty("Helpers").EnumerateArray().Select(p=>p.GetProperty("EntityId").GetUInt32()).ToHashSet();
                return Game.World.Children.OfType<SimEnemy>().Where(a=>a.IsActive&&ids.Contains(a.EntityId)).ToArray();
            }
        }
        internal Fixture(float dt=.05f,int frames=0)
        {
            this.dt=dt;Fake.BattleCharas.PacketSpawnFrames=(frames,frames);Fake.Timeline.Clock=()=>Game.Events.Elapsed;
            DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>Game.Events.Elapsed));DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Fake.BattleCharas.Player.ClassJob=28;Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,19));Frame();
        }
        internal void Frame()
        {
            foreach(var actor in Game.World.Children.OfType<SimEnemy>())if(actor.Proxy is{} p&&Fake.BattleCharas.ActorAt(p.Slot)is{} native)
            {native.IsModelReady=actor.BNpcBaseId!=0x233C;native.HoldCastUntilResponse=true;}
            Fake.Frame(dt,Game.Tick);
        }
        internal void Advance(float time)
        {
            var budget=(int)Math.Ceiling(Math.Max(0,time-Scenario.Encounter.Time)/dt)+100;
            while(Scenario.Encounter.Time<time){Assert.That(budget--,Is.GreaterThan(0),$"Clock stalled at {Scenario.Encounter.Time}");Frame();}
        }
        internal Dictionary<string,string>[] Rows(string kind,int action)=>Fake.Timeline.Rows.Where(r=>r["kind"]==kind&&r["id"]==action.ToString()).ToArray();
        internal int Timeline(uint id,ushort timeline)=>Fake.Timeline.Rows.Count(r=>float.Parse(r["t"],System.Globalization.CultureInfo.InvariantCulture)>=90&&r["kind"]=="ac"&&r["actor"]==Id(id)&&r["id"]=="0x197"&&r["p"]==SimTimeline.Params(timeline));
        public void Dispose()=>Game.Dispose();
    }
}
