using System.Numerics;
using System.Reflection;
using System.Text.Json;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrStrengthFinaleSceneTests
{
    private static readonly uint[] Guides=[0x3139,0x3158,0x313A,0x315C];

    [TestCase(1,.05f)] [TestCase(19,.05f)] [TestCase(19,.7f)]
    public void ContinuousFirstStrengthRetainsFourOriginalGuidesElevenGroundSourcesAndUnchangedActualHitsets(int seed,float step)
    {
        using var f=new Fixture(seed,step);f.Advance(24.2f);
        var actors=Guides.Select(f.Guide).ToArray();var ids=actors.Select(a=>a.EntityId).ToArray();var boss=f.Boss;var hp=boss.Health;var bossPosition=boss.Position;
        f.Advance(43f);Assert.That(actors.All(a=>a.IsActive),Is.True);
        Assert.That(actors.All(a=>f.Timeline(a.EntityId,7747)==0),Is.True);
        f.Advance(45.1f);
        for(var i=0;i<4;i++)
        {
            Assert.That(f.Guide(Guides[i]),Is.SameAs(actors[i]));Assert.That(actors[i].EntityId,Is.EqualTo(ids[i]));
            Assert.That(f.Timeline(ids[i],7747),Is.EqualTo(1));Assert.That(actors[i].Targetable,Is.False);
            Assert.That(actors[i].Position,Is.EqualTo(i switch{0=>new Vector3(-20,0,14),1=>new Vector3(20,0,14),2=>new Vector3(0,0,15),_=>new Vector3(0,0,23)}));
        }
        f.Advance(54.2f);var puddles=f.Ground(25564);var towers=f.Ground(25567);
        Assert.That(puddles,Has.Length.EqualTo(3));Assert.That(towers,Has.Length.EqualTo(8));
        foreach(var source in puddles.Concat(towers))
        {
            Assert.That(source.BNpcBaseId,Is.EqualTo(0x233C));Assert.That(source.Targetable,Is.False);
            Assert.That(source.SpawnConfig.Visibility,Is.EqualTo(SpawnVisibility.InvisibleHelper));
            Assert.That(source.Position.Length(),Is.EqualTo(puddles.Contains(source)?12:15).Within(.001f));
        }
        foreach(var (action,count) in new[]{(25564,3),(25567,8)})
        {
            Assert.That(f.Rows("cast",(uint)action),Has.Length.EqualTo(count));
            Assert.That(f.Rows("ability",(uint)action),Is.Empty);
        }
        var tethers=f.Tethers();Assert.That(tethers,Has.Length.EqualTo(2));
        for(var i=0;i<2;i++)
        {
            Assert.That(tethers[i].A,Is.SameAs(actors[i]));Assert.That(tethers[i].B,Is.SameAs(f.Game.World.Party.Get(i)));
            Assert.That(actors[i].Proxy!.GetTetherId(0),Is.EqualTo(84));
        }
        f.Advance(56);var charges=f.Scenario.Encounter.Hazards.Where(h=>h.ActionId==25297).OrderBy(h=>h.TargetSlot).ToArray();
        var puddleHazards=f.Scenario.Encounter.Hazards.Where(h=>h.ActionId==25564).ToArray();
        f.Advance(57.1f);Assert.That(f.Rows("ability",25550),Has.Length.EqualTo(1));
        f.Advance(59.6f);
        foreach(var (action,source) in new[]{(25550,boss),(25563,actors[2]),(25566,actors[3])})
        {
            var row=f.Rows("ability",(uint)action).Single();Assert.That(row["actor"],Is.EqualTo(Id(source.EntityId)));
            Assert.That(row["targets"],Is.EqualTo(Id(source.EntityId)));Assert.That(row["damage_type"],Is.Empty);
        }
        Assert.That(boss.Health,Is.EqualTo(hp));Assert.That(boss.Position,Is.EqualTo(bossPosition));
        var towerHazards=f.Scenario.Encounter.Hazards.Where(h=>h.ActionId==25567).ToArray();
        Assert.That(charges,Has.Length.EqualTo(2));
        for(var i=0;i<2;i++)
        {
            var h=charges[i];Assert.That(h.Origin,Is.EqualTo(new Vec2(i==0?-20:20,14)));Assert.That(h.Resolve,Is.EqualTo(58.3f));
            Assert.That(h.Length,Is.EqualTo(50));Assert.That(h.HalfWidth,Is.EqualTo(4));Assert.That(h.TargetSlot,Is.EqualTo(i));
            var row=f.Rows("ability",25297).Single(r=>r["actor"]==Id(ids[i]));f.AssertHitset(row,h);
            Assert.That(float.Parse(row["x"],System.Globalization.CultureInfo.InvariantCulture),Is.EqualTo(h.Origin.X+f.Game.World.ScenarioOrigin.X));
            Assert.That(float.Parse(row["z"],System.Globalization.CultureInfo.InvariantCulture),Is.EqualTo(h.Origin.Y+f.Game.World.ScenarioOrigin.Z));
            var target=f.Game.World.Party.Get(i)!.Position;var direction=Vector3.Normalize(target-new Vector3(i==0?-20:20,0,14));
            Assert.That(actors[i].Position,Is.EqualTo(target-direction*5));
        }
        f.Advance(63);
        foreach(var action in new[]{25564,25567})
        {
            var hs=action==25564?puddleHazards:towerHazards;
            Assert.That(hs,Has.Length.EqualTo(action==25564?3:8));
            Assert.That(f.Rows("ability",(uint)action),Has.Length.EqualTo(hs.Length));
            foreach(var h in hs)
            {
                Assert.That(h.Resolve,Is.EqualTo(action==25564?58.3f:61.6f));Assert.That(h.Radius,Is.EqualTo(action==25564?9:3));
                Assert.That(h.Origin.Length,Is.EqualTo(action==25564?12:15).Within(.001f));
                var source=(action==25564?puddles:towers).Single(a=>Vector2.Distance(new Vector2(a.Position.X,a.Position.Z),new Vector2(h.Origin.X,h.Origin.Y))<.01f);
                f.AssertHitset(f.Rows("ability",(uint)action).Single(r=>r["actor"]==Id(source.EntityId)),h);
            }
        }
        Assert.That(actors[2].IsActive,Is.False);Assert.That(tethers.All(t=>t.IsActive),Is.True);
        f.Advance(66);Assert.That(actors.All(a=>!a.IsActive),Is.True);Assert.That(tethers.All(t=>!t.IsActive),Is.True);
        Assert.That(puddles.Concat(towers).All(a=>a.IsActive),Is.True,"Reference meshless sources remain owned until phase teardown, not an invented clip duration.");
        Assert.That(f.Scenario.Encounter.Actors,Has.Count.EqualTo(1));Assert.That(f.Scenario.FriendlyCombatActors,Is.Empty);
    }

    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")] [TestCase("natural")]
    public void GroundBarsTethersAndPendingReleasesAreOwnedByTheirRun(string operation)
    {
        using var f=new Fixture();f.Advance(operation=="natural"?64:54);var guides=Guides.Select(f.GuideOrNull).OfType<SimEnemy>().ToArray();
        var sources=f.Ground(25564).Concat(f.Ground(25567)).ToArray();var proxies=sources.Select(a=>a.Proxy!).ToArray();var tethers=f.Tethers();
        var before=f.NativeReleases;
        if(operation=="leave")f.Game.Leave();
        else if(operation=="natural")f.Boss.ApplyDamage(f.Boss.Health,7,"normal targetable P2 completion");
        else f.Game.StartScenario(new(new DsrScenario(operation=="restart"?DsrStart.P2Thordan:DsrStart.P3Nidhogg,()=>true),new LocalPartyProvider(),null,0,19));
        for(var i=0;i<100;i++)f.Frame();
        Assert.That(guides.Concat(sources).All(a=>!a.IsActive),Is.True);Assert.That(proxies.All(p=>!p.IsCasting),Is.True);
        Assert.That(tethers.All(t=>!t.IsActive),Is.True);Assert.That(f.NativeReleases,Is.EqualTo(before));
    }

    [TestCase("guide")] [TestCase("target")] [TestCase("helper")]
    public void DeadOriginalSourcesOrFixedRecipientsAreNotReplacedAndDoNotEmitStaleNativeReleases(string dying)
    {
        using var f=new Fixture();f.Advance(54);var source=dying=="guide"?f.Guide(0x3139):dying=="helper"?f.Ground(25564)[0]:f.Game.World.Party.Get(0)!;
        var id=source.EntityId;
        if(source is SimPartyNpc npc)npc.OnKilled(false);else source.ApplyDamage(source.Health,7,"original source dies before release");
        f.Advance(63);
        Assert.That(f.Rows("ability",dying=="helper"?25564u:25297u).Any(r=>r["actor"]==Id(dying=="target"?f.Guide(0x3139).EntityId:id)),Is.False);
        Assert.That(f.Rows("ability",25297),Has.Length.EqualTo(dying=="helper"?2:1));
        Assert.That(f.Rows("ability",25564),Has.Length.EqualTo(dying=="helper"?2:3));
        Assert.That(f.Scenario.Encounter.Cues.Count(c=>c.Kind=="Resolve"&&c.ActionId==25297),Is.EqualTo(2));
        Assert.That(f.Scenario.Encounter.Cues.Count(c=>c.Kind=="Resolve"&&c.ActionId==25564),Is.EqualTo(3));
    }

    [Test]
    public void GroundSourcesDoNotWaitForTheIndependentGuideModelsAndEachGuideReturnsOnceWhenReady()
    {
        using var f=new Fixture();f.Advance(32);f.GuidesReady=false;f.Advance(54);
        Assert.That(f.Ground(25564),Has.Length.EqualTo(3));Assert.That(f.Ground(25567),Has.Length.EqualTo(8));
        Assert.That(f.Rows("cast",25564),Has.Length.EqualTo(3));Assert.That(f.Rows("cast",25567),Has.Length.EqualTo(8));
        Assert.That(f.Tethers(),Is.Empty);Assert.That(f.Rows("cast",25563),Is.Empty);
        f.GuidesReady=true;f.Frame();Assert.That(f.Tethers(),Has.Length.EqualTo(2));
        f.Advance(59);Assert.That(f.Rows("ability",25564),Has.Length.EqualTo(3));Assert.That(f.Rows("ability",25297),Has.Length.EqualTo(2));
        foreach(var oid in Guides)Assert.That(f.Timeline(f.Guide(oid).EntityId,7747),Is.EqualTo(1));
    }

    [Test]
    public void ExactHazardIdentityPreventsEqualValuedFutureEventsFromBorrowingAnOriginalOwnerAndCaptureIsPure()
    {
        using var f=new Fixture();f.Advance(59);var cue=f.Scenario.Encounter.Cues.First(c=>c.Kind=="Resolve"&&c.ActionId==25564);
        var scene=(DsrStrengthFinaleScene)typeof(DsrScenario).GetField("strengthFinaleScene",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(f.Scenario)!;
        Assert.That(scene.TrySource(cue,f.Game.World,out var source),Is.True);Assert.That(source,Is.Not.Null);
        var clone=new Cue{Kind="Resolve",ActionId=25564,AssociatedHazard=new Hazard{ActionId=25564,Resolve=58.3f,Origin=cue.Position}};
        Assert.That(scene.TrySource(clone,f.Game.World,out _),Is.False);
        var count=f.Fake.Timeline.Rows.Count;var first=JsonSerializer.Serialize(f.Scenario.StrengthFinaleSceneSnapshot);
        Assert.That(JsonSerializer.Serialize(f.Scenario.StrengthFinaleSceneSnapshot),Is.EqualTo(first));Assert.That(f.Fake.Timeline.Rows.Count,Is.EqualTo(count));
        f.Game.Leave();f.Frame();Assert.That(scene.TrySource(cue,f.Game.World,out _),Is.False);
    }

    [Test]
    public void EachGroundReleaseUsesItsOwnLivingRecipientsIncludingEmptyTowerWithoutReplacingRuleFailure()
    {
        using var f=new Fixture();f.Advance(56);
        var puddles=f.Scenario.Encounter.Hazards.Where(h=>h.ActionId==25564).ToArray();
        ((SimPartyNpc)f.Game.World.Party.Get(7)!).OnKilled(false);
        for(var i=0;i<7;i++){var p=puddles[i%3].Origin;f.Game.World.Party.Get(i)!.SetPosition(new Vector3(p.X,0,p.Y));}
        f.Advance(58.9f);
        foreach(var h in puddles)
        {
            Assert.That(h.ResolvedHitSlots,Is.Not.Empty);Assert.That(h.ResolvedHitSlots,Does.Not.Contain(7));
            var source=f.Ground(25564).Single(a=>Vector2.Distance(new(a.Position.X,a.Position.Z),new(h.Origin.X,h.Origin.Y))<.01f);
            f.AssertHitset(f.Rows("ability",25564).Single(r=>r["actor"]==Id(source.EntityId)),h);
        }
        f.Advance(60);var towers=f.Scenario.Encounter.Hazards.Where(h=>h.ActionId==25567).ToArray();
        Assert.That(towers,Has.Length.EqualTo(8));
        for(var i=0;i<7;i++){var p=towers[i].Origin;f.Game.World.Party.Get(i)!.SetPosition(new Vector3(p.X,0,p.Y));}
        f.Advance(62.1f);
        Assert.That(towers.Count(h=>h.ResolvedHitSlots!.Length==1),Is.EqualTo(7));
        Assert.That(towers.Single(h=>h.ResolvedHitSlots!.Length==0),Is.SameAs(towers[7]));
        foreach(var h in towers)
        {
            var source=f.Ground(25567).Single(a=>Vector2.Distance(new(a.Position.X,a.Position.Z),new(h.Origin.X,h.Origin.Y))<.01f);
            f.AssertHitset(f.Rows("ability",25567).Single(r=>r["actor"]==Id(source.EntityId)),h);
        }
        Assert.That(f.Scenario.Encounter.Failures.Any(failure=>failure.Reason.Contains("信仰塔")),Is.True);
        Assert.That(f.Scenario.Encounter.Failed,Is.False,"Protected practice records the untouched missing-soaker failure while continuing.");
    }

    private static string Id(uint id)=>id.ToString("X8");
    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};
        internal readonly DsrScenario Scenario=new(DsrStart.P2Thordan,()=>true);internal bool GuidesReady=true;private readonly float step;
        internal Fixture(int seed=19,float step=.05f)
        {
            this.step=step;Fake.Timeline.Clock=()=>Game.Events.Elapsed;
            DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>Game.Events.Elapsed));DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Fake.BattleCharas.Player.ClassJob=28;Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,seed));Frame();
        }
        internal SimEnemy Boss=>Game.World.Children.OfType<SimEnemy>().Single(a=>a.BNpcBaseId==0x313C);
        internal SimEnemy Guide(uint oid)=>GuideOrNull(oid)!;
        internal SimEnemy? GuideOrNull(uint oid)=>Game.World.Children.OfType<SimEnemy>().SingleOrDefault(a=>a.BNpcBaseId==oid);
        internal SimEnemy[] Ground(int action)
        {
            using var doc=JsonDocument.Parse(JsonSerializer.Serialize(Scenario.StrengthFinaleSceneSnapshot));
            var ids=doc.RootElement.GetProperty("Helpers").EnumerateArray().Where(a=>a.GetProperty("Action").GetInt32()==action).Select(a=>a.GetProperty("EntityId").GetUInt32()).ToArray();
            return Game.World.Children.OfType<SimEnemy>().Where(a=>ids.Contains(a.EntityId)).ToArray();
        }
        internal int NativeReleases=>new uint[]{25550,25563,25566,25564,25567,25297}.Sum(id=>Rows("ability",id).Length);
        internal SimTether[] Tethers()=>Game.World.Children.OfType<SimTether>().Where(t=>t.TetherId==84).ToArray();
        internal Dictionary<string,string>[] Rows(string kind,uint action)=>Fake.Timeline.Rows.Where(r=>r["kind"]==kind&&r["id"]==action.ToString()).ToArray();
        internal int Timeline(uint entity,ushort id)=>Fake.Timeline.Rows.Count(r=>r["kind"]=="ac"&&r["actor"]==Id(entity)&&r["id"]=="0x197"&&r["p"]==SimTimeline.Params(id));
        internal void AssertHitset(Dictionary<string,string> row,Hazard h)
        {
            Assert.That(row["targets"].Split(' ',StringSplitOptions.RemoveEmptyEntries),Is.EquivalentTo(h.ResolvedHitSlots!.Select(slot=>Id(Game.World.Party.Get(slot)!.EntityId))));
            Assert.That(row["damage_type"],Is.Empty);
        }
        internal void Frame()
        {
            foreach(var a in Game.World.Children.OfType<SimEnemy>())if(a.Proxy is{} p&&Fake.BattleCharas.ActorAt(p.Slot) is{} n)n.IsModelReady=!Guides.Contains(a.BNpcBaseId)||GuidesReady;
            Fake.Frame(step,Game.Tick);
        }
        internal void Advance(float time){while(Scenario.Encounter.Time<time)Frame();}
        public void Dispose()=>Game.Dispose();
    }
}

