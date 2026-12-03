using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrWardThrustTests
{
    private static readonly uint[] Sources=[0x315B,0x315A,0x3159];

    [TestCase(1,.05f)] [TestCase(19,.16f)] [TestCase(73,.7f)]
    public void OriginalIntroductionEntitiesOwnWarpInCastAndOneReleaseWithActualLivingRecipients(int seed,float dt)
    {
        using var f=new Fixture(seed,dt);var boss=f.Boss;var bossPosition=boss.Position;
        f.Advance(24.2f);var originals=Sources.Select(f.Actor).ToArray();var ids=originals.Select(a=>a.EntityId).ToArray();
        f.Advance(32.3f);
        foreach(var actor in originals)((FakeBattleChara)actor.Proxy!).PlayingTimelines[7737]=.2f;
        f.Frame();foreach(var actor in originals)((FakeBattleChara)actor.Proxy!).PlayingTimelines.Remove(7737);
        f.Frame();Assert.That(originals.All(a=>a.IsActive),Is.True,"A known next use retains the actual source through its warp.");
        f.Advance(33.7f);
        for(var i=0;i<3;i++)
        {
            Assert.That(f.Actor(Sources[i]),Is.SameAs(originals[i]));Assert.That(originals[i].EntityId,Is.EqualTo(ids[i]));
            Assert.That(Vector3.Distance(originals[i].Position,Origin(i)),Is.LessThan(.001f));
            Assert.That(f.Timeline(ids[i],7747),Is.EqualTo(1));Assert.That(originals[i].Targetable,Is.False);
        }
        Assert.That(f.Timeline(boss.EntityId,7737),Is.EqualTo(1));Assert.That(f.Timeline(boss.EntityId,7747),Is.EqualTo(1));
        Assert.That(boss.Position,Is.EqualTo(bossPosition));
        f.Advance(36f);
        var casts=f.Rows("cast",25556);Assert.That(casts.Select(r=>r["actor"]),Is.EquivalentTo(ids.Select(Id)));
        for(var i=0;i<3;i++)
        {
            Assert.That(originals[i].Casting.Total,Is.InRange(5.65f-dt,5.701f));
            Assert.That(casts.Single(r=>r["actor"]==Id(ids[i]))["target"],Is.EqualTo(Id(ids[i])));
        }
        Assert.That(f.Rows("ability",25556),Is.Empty);
        f.Advance(40f);var hits=f.Scenario.Encounter.Hazards.Where(h=>h.ActionId==25556).ToArray();
        foreach(var p in f.Game.World.Party.AllMembers())p.SetPosition(Vector3.Zero);
        ((SimPartyNpc)f.Game.World.Party.Get(7)!).OnKilled(false);f.Advance(42.2f);
        Assert.That(hits,Has.Length.EqualTo(3));Assert.That(hits.All(h=>h.Resolved&&h.HalfWidth==8&&h.Length==52&&h.Resolve==41.7f),Is.True);
        var releases=f.Rows("ability",25556);Assert.That(releases,Has.Length.EqualTo(3));
        var cues=f.Scenario.Encounter.Cues.Where(c=>c.ActionId==25556&&c.Kind=="Resolve").ToArray();
        Assert.That(cues.Select(c=>c.AssociatedHazard),Is.EquivalentTo(hits));
        for(var i=0;i<3;i++)
        {
            Assert.That(hits[i].Origin.X,Is.EqualTo(Origin(i).X).Within(.001f));Assert.That(hits[i].Origin.Y,Is.EqualTo(Origin(i).Z).Within(.001f));
            var release=releases.Single(r=>r["actor"]==Id(ids[i]));
            Assert.That(release["targets"].Split(' ',StringSplitOptions.RemoveEmptyEntries),Is.EquivalentTo(hits[i].ResolvedHitSlots!.Select(slot=>Id(f.Game.World.Party.Get(slot)!.EntityId))));
            Assert.That(hits[i].ResolvedHitSlots,Is.EquivalentTo(Enumerable.Range(0,7)));Assert.That(release["damage_type"],Is.Empty);
        }
        f.Advance(42.5f);for(var i=0;i<3;i++)Assert.That(Vector3.Distance(originals[i].Position,-Origin(i)),Is.LessThan(.001f));
        f.Advance(45.5f);Assert.That(originals.All(a=>!a.IsActive),Is.True);Assert.That(f.Rows("ability",25556),Has.Length.EqualTo(3));
        Assert.That(f.Scenario.Encounter.Actors,Has.Count.EqualTo(1));Assert.That(f.Scenario.FriendlyCombatActors,Is.Empty);
    }

    [Test]
    public void DeadOriginalChargeSourceCannotBeReplacedByAnImpactFallback()
    {
        using var f=new Fixture(19,.05f);f.Advance(36);var original=f.Actor(Sources[0]);var id=original.EntityId;
        original.ApplyDamage(original.Health,7,"original presentation source dies during its cast");f.Frame();
        Assert.That(original.Proxy!.IsCasting,Is.False);f.Advance(42.2f);
        Assert.That(f.Rows("cast",25556),Has.Length.EqualTo(3));Assert.That(f.Rows("ability",25556),Has.Length.EqualTo(2));
        Assert.That(f.Rows("ability",25556).Any(r=>r["actor"]==Id(id)),Is.False);
        Assert.That(f.Game.World.Children.OfType<SimEnemy>().Where(a=>a.BNpcBaseId==Sources[0]).ToArray(),Has.Length.EqualTo(1));
        Assert.That(f.Scenario.Encounter.Cues.Count(h=>h.ActionId==25556&&h.Kind=="Resolve"),Is.EqualTo(3));
    }

    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")]
    public void RunBoundaryCancelsNativeBarsAndCannotPublishLateChargeReleases(string operation)
    {
        using var f=new Fixture(19,.05f);f.Advance(36);var originals=Sources.Select(f.Actor).ToArray();
        var proxies=originals.Select(a=>(FakeBattleChara)a.Proxy!).ToArray();Assert.That(proxies.All(p=>p.IsCasting),Is.True);
        if(operation=="leave")f.Game.Leave();
        else f.Game.StartScenario(new(new DsrScenario(operation=="restart"?DsrStart.P2Thordan:DsrStart.P3Nidhogg,()=>true),new LocalPartyProvider(),null,0,19));
        for(var i=0;i<150;i++)f.Frame();
        Assert.That(originals.All(a=>!a.IsActive),Is.True);Assert.That(proxies.All(p=>!p.IsCasting),Is.True);
        Assert.That(f.Rows("ability",25556),Is.Empty);
    }

    [Test]
    public void MissingOldModelsNeverInventLateWarpStartsOrReplacementChargeCasters()
    {
        using var f=new Fixture(19,.05f){AutoReady=false};f.Advance(33.7f);
        f.Fake.BattleCharas.ActorAt(f.Boss.Proxy!.Slot)!.IsModelReady=true;f.Advance(42);
        Assert.That(f.Timeline(f.Boss.EntityId,7737),Is.Zero);Assert.That(f.Timeline(f.Boss.EntityId,7747),Is.Zero);
        Assert.That(f.Rows("cast",25556),Is.Empty);Assert.That(f.Rows("ability",25556),Is.Empty);
        Assert.That(f.Scenario.Encounter.Hazards.Count(h=>h.ActionId==25556&&h.Resolved),Is.EqualTo(3));
    }

    private static Vector3 Origin(int i)=>new(24*MathF.Sin(i*2.0944f),0,24*MathF.Cos(i*2.0944f));
    private static string Id(uint id)=>id.ToString("X8");

    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};
        internal readonly DsrScenario Scenario=new(DsrStart.P2Thordan,()=>true);internal bool AutoReady=true;private readonly float dt;
        internal SimEnemy Boss=>Actor(0x313C);
        internal Fixture(int seed,float dt)
        {
            this.dt=dt;Fake.Timeline.Clock=()=>Game.Events.Elapsed;
            DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Fake.BattleCharas.Player.ClassJob=28;Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,seed));Frame();
        }
        internal SimEnemy Actor(uint oid)=>Game.World.Children.OfType<SimEnemy>().Single(a=>a.BNpcBaseId==oid);
        internal void Frame()
        {
            if(AutoReady)foreach(var actor in Game.World.Children.OfType<SimEnemy>())
                if(actor.Proxy is {} p&&Fake.BattleCharas.ActorAt(p.Slot) is {} native)native.IsModelReady=true;
            Fake.Frame(dt,Game.Tick);
        }
        internal void Advance(float time){while(Scenario.Encounter.Time<time)Frame();}
        internal Dictionary<string,string>[] Rows(string kind,uint action)=>Fake.Timeline.Rows.Where(r=>r["kind"]==kind&&r["id"]==action.ToString()).ToArray();
        internal int Timeline(uint entity,ushort timeline)=>Fake.Timeline.Rows.Count(r=>r["kind"]=="ac"&&r["actor"]==Id(entity)&&r["id"]=="0x197"&&r["p"]==SimTimeline.Params(timeline));
        public void Dispose()=>Game.Dispose();
    }
}
