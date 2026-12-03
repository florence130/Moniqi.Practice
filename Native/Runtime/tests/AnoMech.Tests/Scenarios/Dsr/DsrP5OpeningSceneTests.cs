using System.Text.Json;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrP5OpeningSceneTests
{
    private static readonly uint[] Oids=[0x3167,0x3168,0x3166];

    [TestCase(.05f,0)] [TestCase(.05f,3)] [TestCase(.7f,1)] [TestCase(.7f,3)]
    public void ThreeOriginalDragonsTetherTheActualBossOnceAndRetireAfterDragonsEye(float dt,int frames)
    {
        using var f=new Fixture(dt,frames);f.Advance(10);Assert.That(f.Scenario.Encounter.Time,Is.LessThan(11.03f));Assert.That(f.Dragons,Is.Empty);
        f.Advance(14.5f);var actors=f.Dragons;Assert.That(actors.Select(a=>a.BNpcBaseId),Is.EquivalentTo(Oids));
        Assert.That(actors.All(a=>!a.Targetable&&a.SpawnConfig.EnemyList==EnemyListMode.Never),Is.True);
        foreach(var actor in actors)
        {
            var expected=actor.BNpcBaseId switch{0x3167u=>(-15f,0f),0x3168u=>(11f,0f),_=>(0f,14f)};
            Assert.That(actor.Position.X,Is.EqualTo(expected.Item1).Within(.001));Assert.That(actor.Position.Z,Is.EqualTo(expected.Item2).Within(.001));
        }
        Assert.That(actors.All(a=>a.Proxy!.GetTetherId(0)==0),Is.True);f.Advance(17);
        var tethers=f.Game.World.Children.OfType<SimTether>().Where(t=>t.TetherId==165&&t.IsActive).ToArray();
        Assert.That(tethers,Has.Length.EqualTo(3));Assert.That(tethers.All(t=>ReferenceEquals(t.B,f.Boss)),Is.True);
        Assert.That(tethers.Select(t=>t.A),Is.EquivalentTo(actors));Assert.That(actors.All(a=>a.Proxy!.GetTetherId(0)==165),Is.True);
        var ids=actors.Select(a=>a.EntityId).ToArray();f.Advance(23);Assert.That(f.Dragons.Select(a=>a.EntityId),Is.EquivalentTo(ids));
        Assert.That(f.Game.World.Children.OfType<SimTether>().Count(t=>t.TetherId==165),Is.EqualTo(3));
        f.Advance(25.25f);Assert.That(actors.All(a=>a.Proxy!.GetTetherId(0)==0),Is.True);f.Advance(27.5f);
        Assert.That(actors.All(a=>!a.IsActive),Is.True);Assert.That(f.ActionRows(27526),Has.Length.EqualTo(1));Assert.That(f.ActionRows(27527),Has.Length.EqualTo(1));
        Assert.That(f.Game.World.Party.AllMembers().OfType<SimPartyNpc>().Count(),Is.EqualTo(7));
        Assert.That(f.Scenario.Encounter.Actors.All(a=>!Oids.Contains(a.OID)),Is.True);
        using var snapshot=JsonDocument.Parse(JsonSerializer.Serialize(f.Scenario.P5OpeningSceneSnapshot));
        Assert.That(snapshot.RootElement.GetProperty("Actors").GetArrayLength(),Is.EqualTo(3));
    }

    [Test]
    public void LateModelReadinessUsesOnlyRemainingOriginalTetherWindow()
    {
        using var f=new Fixture();f.ModelsReady=false;f.Advance(20);var actors=f.Dragons;
        Assert.That(actors,Has.Length.EqualTo(3));Assert.That(actors.All(a=>a.Proxy!.GetTetherId(0)==0),Is.True);
        f.ModelsReady=true;f.Frame();Assert.That(actors.All(a=>a.Proxy!.GetTetherId(0)==165),Is.True);
        f.Advance(25.25f);Assert.That(actors.All(a=>a.Proxy!.GetTetherId(0)==0),Is.True);
    }

    [Test]
    public void ModelArrivalAfterOriginalTetherEndDoesNotRecreateTheExpiredSequence()
    {
        using var f=new Fixture();f.ModelsReady=false;f.Advance(26);f.ModelsReady=true;f.Frame();
        Assert.That(f.Game.World.Children.OfType<SimTether>().Any(t=>t.TetherId==165),Is.False);
        var scene=new DsrP5OpeningScene();var before=f.Dragons.Length;
        scene.Update(f.Scenario.Encounter,f.Game.World,new Dictionary<string,SimEnemy>{{"BossP5",f.Boss}});
        Assert.That(f.Dragons,Has.Length.EqualTo(before));scene.Clear();
    }

    [TestCase(false)] [TestCase(true)]
    public void DeathOfOriginalSourceOrBossClearsItsOwnedBeamWithoutReplacement(bool bossDies)
    {
        using var f=new Fixture();f.Advance(17);var actors=f.Dragons;
        var victim=bossDies?f.Boss:actors[0];victim.ApplyDamage(victim.Health,7,"owned opening source/target dies");f.Frame();
        if(bossDies)Assert.That(actors.All(a=>a.Proxy!.GetTetherId(0)==0),Is.True);
        else
        {
            Assert.That(victim.Proxy!.GetTetherId(0),Is.Zero);
            Assert.That(actors.Where(a=>a!=victim).All(a=>a.Proxy!.GetTetherId(0)==165),Is.True);
        }
        f.Frame();Assert.That(f.Dragons.All(a=>actors.Contains(a)),Is.True);
    }

    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")]
    public void EveryRunBoundaryRetiresOriginalModelsAndNativeTetherSlots(string operation)
    {
        using var f=new Fixture();f.Advance(17);var actors=f.Dragons;
        var natives=actors.Select(a=>f.Fake.BattleCharas.ActorAt(a.Proxy!.Slot)!).ToArray();
        if(operation=="leave")f.Game.Leave();
        else f.Game.StartScenario(new(new DsrScenario(operation=="jump"?DsrStart.P6Dragons:DsrStart.P5Thordan,()=>true),new LocalPartyProvider(),null,0,19));
        for(var i=0;i<5;i++)f.Frame();
        Assert.That(actors.All(a=>!a.IsActive),Is.True);Assert.That(natives.All(a=>a.Tethers.GetValueOrDefault((byte)0)==0),Is.True);
    }

    [Test]
    public void OtherPhaseCannotAllocateTheseOriginalP5Actors()
    {
        using var f=new Fixture();var other=new DsrEncounter(19);other.SelectPhase(Phase.P2Thordan);
        var scene=new DsrP5OpeningScene();scene.Update(other,f.Game.World,new Dictionary<string,SimEnemy>());
        Assert.That(f.Dragons,Is.Empty);scene.Clear();
    }

    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};
        internal readonly DsrScenario Scenario=new(DsrStart.P5Thordan,()=>true);private readonly float dt;
        internal bool ModelsReady=true;
        internal SimEnemy[] Dragons=>Game.World.Children.OfType<SimEnemy>().Where(a=>a.IsActive&&Oids.Contains(a.BNpcBaseId)).ToArray();
        internal SimEnemy Boss=>Game.World.Children.OfType<SimEnemy>().Single(a=>a.IsActive&&a.BNpcBaseId==0x3143);
        internal Fixture(float dt=.05f,int frames=0)
        {
            this.dt=dt;Fake.BattleCharas.PacketSpawnFrames=(frames,frames);Fake.Timeline.Clock=()=>Game.Events.Elapsed;
            DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>Game.Events.Elapsed));DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Fake.BattleCharas.Player.ClassJob=28;Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,19));Frame();
        }
        internal void Frame()
        {
            foreach(var a in Game.World.Children.OfType<SimEnemy>())if(a.Proxy is{} p&&Fake.BattleCharas.ActorAt(p.Slot)is{} n)n.IsModelReady=!Oids.Contains(a.BNpcBaseId)||ModelsReady;
            Fake.Frame(dt,Game.Tick);
        }
        internal Dictionary<string,string>[] ActionRows(int action)=>Fake.Timeline.Rows.Where(r=>r["kind"]=="ability"&&r["id"]==action.ToString()).ToArray();
        internal void Advance(float t){var budget=(int)Math.Ceiling(Math.Max(0,t-Scenario.Encounter.Time)/dt)+100;while(Scenario.Encounter.Time<t){Assert.That(budget--,Is.GreaterThan(0));Frame();}}
        public void Dispose()=>Game.Dispose();
    }
}
