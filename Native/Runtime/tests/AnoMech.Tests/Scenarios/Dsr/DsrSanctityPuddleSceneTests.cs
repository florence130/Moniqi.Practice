using System.Globalization;
using System.Text.Json;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrSanctityPuddleSceneTests
{
    private static readonly uint[] Oids=[0x1EB686,0x1EB682];

    [TestCase(.05f,SanctityRouteProfile.LegacyPractice)] [TestCase(.7f,SanctityRouteProfile.LegacyPractice)]
    [TestCase(.05f,SanctityRouteProfile.PinnedAsuRoutes)] [TestCase(.7f,SanctityRouteProfile.PinnedAsuRoutes)]
    public void EightOriginalPuddlesFollowTheirRealResolvedPositionsAndNativeStateWindow(float dt,SanctityRouteProfile profile)
    {
        using var f=new Fixture(dt,profile);f.Advance(129.8f);var puddles=f.Puddles;
        Assert.That(puddles,Has.Length.EqualTo(8));var ids=puddles.Select(a=>a.EntityId).ToArray();
        Assert.That(ids.Distinct().Count(),Is.EqualTo(8));
        foreach(var oid in Oids)
        {
            var action=oid==0x1EB686?28591:25575;
            var cues=f.Scenario.Encounter.Cues.Where(c=>c.Kind=="Resolve"&&c.ActionId==action).ToArray();
            Assert.That(cues,Has.Length.EqualTo(4));
            var remaining=cues.Select(c=>c.Position).ToList();
            foreach(var p in puddles.Where(p=>p.EObjRowId==oid))
            {
                var index=remaining.FindIndex(c=>Math.Abs(c.X-p.Position.X)<.001f&&Math.Abs(c.Y-p.Position.Z)<.001f);
                Assert.That(index,Is.GreaterThanOrEqualTo(0));remaining.RemoveAt(index);
            }
            Assert.That(remaining,Is.Empty);
            Assert.That(puddles.Where(p=>p.EObjRowId==oid).All(p=>p.SpawnConfig.TimelineState==0&&p.SpawnConfig.Hidden==false),Is.True);
        }
        Assert.That(f.Controls(ids,1),Is.Empty);f.Advance(133);Assert.That(f.Controls(ids,1),Has.Length.EqualTo(8));
        f.Advance(144.8f);Assert.That(f.Controls(ids,0),Is.Empty);f.Advance(146.2f);
        Assert.That(f.Controls(ids,1),Has.Length.EqualTo(8));Assert.That(f.Controls(ids,0),Has.Length.EqualTo(8));
        f.Advance(147);Assert.That(puddles.All(p=>!p.IsActive&&p.EntityId==0),Is.True);
        Assert.That(f.Fake.Timeline.Rows.Count(r=>r["kind"]=="eobj_spawn"&&Oids.Contains(uint.Parse(r["id"]))),Is.EqualTo(8));
        Assert.That(f.Game.World.Party.AllMembers().All(a=>a.ActiveStatuses.All(s=>s.StatusId is not(2945 or 2946))),Is.True);
        using var snapshot=JsonDocument.Parse(JsonSerializer.Serialize(f.Scenario.SanctityPuddleSceneSnapshot));
        Assert.That(snapshot.RootElement.GetProperty("PeriodicDamageCalibrated").GetBoolean(),Is.False);
    }

    [Test]
    public void LateFirstObservationInsideActiveWindowUsesCurrentNativeSpawnStateOnce()
    {
        using var f=new Fixture();f.Advance(133);var scene=new DsrSanctityPuddleScene();scene.Update(f.Scenario.Encounter,f.Game.World);
        var cue=f.Scenario.Encounter.Cues.First(c=>c.ActionId==28591&&c.Kind=="Resolve");var before=f.Puddles.Select(p=>p.EntityId).ToHashSet();
        scene.Observe(cue,f.Scenario.Encounter,f.Game.World);scene.Observe(cue,f.Scenario.Encounter,f.Game.World);
        var extra=f.Puddles.Single(p=>!before.Contains(p.EntityId));var id=extra.EntityId;
        Assert.That(extra.SpawnConfig.TimelineState,Is.EqualTo(1));Assert.That(f.Controls([id],1),Is.Empty);
        scene.Clear();Assert.That(f.Controls([id],0),Has.Length.EqualTo(1));Assert.That(extra.IsActive,Is.False);
    }

    [Test]
    public void AlreadyExpiredOriginalResolveCannotRespawnAnOldPuddle()
    {
        using var f=new Fixture();f.Advance(147);var scene=new DsrSanctityPuddleScene();scene.Update(f.Scenario.Encounter,f.Game.World);
        var cue=f.Scenario.Encounter.Cues.First(c=>c.ActionId==25575&&c.Kind=="Resolve");var before=f.SpawnCount;
        scene.Observe(cue,f.Scenario.Encounter,f.Game.World);scene.Observe(cue,f.Scenario.Encounter,f.Game.World);
        Assert.That(f.SpawnCount,Is.EqualTo(before));scene.Clear();
    }

    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")]
    public void RunBoundaryStopsAndRemovesOnlyItsOwnedPuddleStates(string operation)
    {
        using var f=new Fixture();f.Advance(133);var puddles=f.Puddles;var ids=puddles.Select(p=>p.EntityId).ToArray();
        var unrelated=f.Game.World.SpawnEventObject(new(){EObjId=0x1EB686,Placement=new(new System.Numerics.Vector3(30,0,30),0)})!;
        var unrelatedId=unrelated.EntityId;
        if(operation=="leave")f.Game.Leave();
        else f.Game.StartScenario(new(new DsrScenario(operation=="jump"?DsrStart.P3Nidhogg:DsrStart.P2Thordan,()=>true),new LocalPartyProvider(),null,0,19));
        for(var i=0;i<10;i++)f.Frame();
        Assert.That(puddles.All(p=>!p.IsActive),Is.True);Assert.That(f.Controls(ids,0),Has.Length.EqualTo(8));
        Assert.That(f.Controls([unrelatedId],0),Is.Empty);
    }

    [Test]
    public void OtherPhaseAndSameNumberedUnrelatedResolveDoNotCreateNativeObjects()
    {
        using var f=new Fixture();var scene=new DsrSanctityPuddleScene();var e=new DsrEncounter(19);e.SelectPhase(Phase.P3Nidhogg);
        scene.Update(e,f.Game.World);scene.Observe(new Cue{Kind="Resolve",ActionId=28591,AssociatedHazard=new(){ActionId=28591}},e,f.Game.World);
        Assert.That(f.SpawnCount,Is.Zero);
        f.Advance(133);scene.Update(f.Scenario.Encounter,f.Game.World);var before=f.SpawnCount;
        scene.Observe(new Cue{Kind="Resolve",ActionId=28591,AssociatedHazard=new(){ActionId=28591,Resolve=42}},f.Scenario.Encounter,f.Game.World);
        Assert.That(f.SpawnCount,Is.EqualTo(before));scene.Clear();
    }

    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};
        internal readonly DsrScenario Scenario;private readonly float dt;
        internal SimEventObject[] Puddles=>Game.World.Children.OfType<SimEventObject>().Where(p=>p.IsActive&&Oids.Contains(p.EObjRowId)).ToArray();
        internal int SpawnCount=>Fake.Timeline.Rows.Count(r=>r["kind"]=="eobj_spawn"&&Oids.Contains(uint.Parse(r["id"])));
        internal Fixture(float dt=.05f,SanctityRouteProfile profile=SanctityRouteProfile.LegacyPractice)
        {
            this.dt=dt;Fake.Timeline.Clock=()=>Game.Events.Elapsed;
            DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>Game.Events.Elapsed));DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Fake.BattleCharas.Player.ClassJob=28;Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();Scenario=new(DsrStart.P2Thordan,()=>true,sanctityProfile:profile);
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,19));Frame();
        }
        internal Dictionary<string,string>[] Controls(uint[] ids,uint state)=>Fake.Timeline.Rows.Where(r=>r["kind"]=="ac"&&r["id"]=="0x199"&&
            ids.Contains(uint.Parse(r["actor"],NumberStyles.HexNumber))&&r["p"]==SimTimeline.Params(state)).ToArray();
        internal void Frame()
        {
            foreach(var a in Game.World.Children.OfType<SimEnemy>())if(a.Proxy is{} p&&Fake.BattleCharas.ActorAt(p.Slot)is{} n)n.IsModelReady=a.BNpcBaseId!=0x233C;
            Fake.Frame(dt,Game.Tick);
        }
        internal void Advance(float t){var budget=(int)Math.Ceiling(Math.Max(0,t-Scenario.Encounter.Time)/dt)+100;while(Scenario.Encounter.Time<t){Assert.That(budget--,Is.GreaterThan(0));Frame();}}
        public void Dispose()=>Game.Dispose();
    }
}
