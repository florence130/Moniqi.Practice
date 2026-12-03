using System.Globalization;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrSanctityRouteSceneTests
{
    [TestCase(SanctityRouteProfile.LegacyPractice,.05f,0)]
    [TestCase(SanctityRouteProfile.PinnedAsuRoutes,.05f,0)]
    [TestCase(SanctityRouteProfile.LegacyPractice,.7f,1)]
    [TestCase(SanctityRouteProfile.PinnedAsuRoutes,.7f,1)]
    [TestCase(SanctityRouteProfile.LegacyPractice,.05f,3)]
    [TestCase(SanctityRouteProfile.PinnedAsuRoutes,.05f,3)]
    public void RealSixChargesAndFourSeversReuseTheThreeOriginalReturnedBodies(SanctityRouteProfile profile,float dt,int packetFrames)
    {
        using var f=new Fixture(profile,dt,packetFrames);f.Advance(99);var original=f.Originals;
        Assert.That(original,Has.Length.EqualTo(3));var ids=original.ToDictionary(a=>a.BNpcBaseId,a=>a.EntityId);
        f.Advance(106);foreach(var actor in original)Assert.That(f.Timeline(actor.EntityId,7747),Is.EqualTo(1));
        var plans=f.Scenario.Encounter.Hazards.Where(h=>h.ActionId==25570).ToArray();Assert.That(plans,Has.Length.EqualTo(6));
        var owner=plans.Select((h,i)=>(h,oid:profile==SanctityRouteProfile.PinnedAsuRoutes?(h.ActorKey=="SerAdelphel"?0x3139u:0x3158u):(i<3?0x3139u:0x3158u))).ToDictionary(p=>p.h,p=>p.oid);
        var marked=f.Scenario.Encounter.Hazards.Where(h=>h.ActionId==25571).Select(h=>h.TargetSlot).Distinct().ToHashSet();
        var dead=Enumerable.Range(0,8).Last(i=>!marked.Contains(i)&&f.Game.World.Party.Get(i)is SimPartyNpc);
        ((SimPartyNpc)f.Game.World.Party.Get(dead)!).OnKilled(false);
        f.Advance(116.6f);
        foreach(var action in new[]{25570,25571})
        {
            var cues=f.Scenario.Encounter.Cues.Where(c=>c.Kind=="Resolve"&&c.ActionId==action).ToArray();var rows=f.Rows(action);
            Assert.That(rows,Has.Length.EqualTo(action==25570?6:4));Assert.That(cues,Has.Length.EqualTo(rows.Length));
            for(var i=0;i<cues.Length;i++)
            {
                var cue=cues[i];var expected=action==25570?ids[owner[cue.AssociatedHazard]]:ids[0x3130];
                Assert.That(rows[i]["actor"],Is.EqualTo(Id(expected)));
                Assert.That(rows[i]["targets"].Split(' ',StringSplitOptions.RemoveEmptyEntries),Is.EquivalentTo(cue.ResolvedHitSlots!.Select(s=>Id(f.Game.World.Party.Get(s)!.EntityId))));
                Assert.That(cue.ResolvedHitSlots,Does.Not.Contain(dead));Assert.That(rows[i]["damage_type"],Is.Empty);
                if(action==25570)
                {
                    var h=cue.AssociatedHazard;var destination=h.Origin+Vec2.Direction(h.Facing)*h.Length;
                    var packet=f.Fake.BattleCharas.ActionEffects.Where(e=>e.Effect.ActionId==25570).ToArray()[i];
                    Assert.That(packet.Effect.Position.X,Is.EqualTo(destination.X+100).Within(.001));Assert.That(packet.Effect.Position.Z,Is.EqualTo(destination.Y+100).Within(.001));
                    Assert.That(F(rows[i]["x"]),Is.EqualTo(h.Origin.X+100).Within(.011));Assert.That(F(rows[i]["z"]),Is.EqualTo(h.Origin.Y+100).Within(.011));
                }
            }
        }
        foreach(var oid in new uint[]{0x3139,0x3158})Assert.That(f.Rows(25570).Count(r=>r["actor"]==Id(ids[oid])),Is.EqualTo(3));
        f.Advance(118.8f);Assert.That(original.All(a=>!a.IsActive),Is.True);Assert.That(f.Rows(25570),Has.Length.EqualTo(6));Assert.That(f.Rows(25571),Has.Length.EqualTo(4));
    }

    [Test]
    public void LandingUsesActualTimelineCompletionAndCannotGuessAnUnknownDuration()
    {
        using var f=new Fixture(SanctityRouteProfile.PinnedAsuRoutes);f.Advance(109.96f);
        var source=f.Originals.Single(a=>a.BNpcBaseId==0x3139);var cue=f.Scenario.Encounter.Cues.First(c=>c.ActionId==25570&&c.AssociatedHazard.ActorKey=="SerAdelphel");
        var h=cue.AssociatedHazard;var end=h.Origin+Vec2.Direction(h.Facing)*h.Length;var origin=source.Position;
        f.Advance(110.2f);Assert.That(source.Position,Is.EqualTo(origin),"Unread start must not be treated as completed.");
        var native=(FakeBattleChara)source.Proxy!;native.PlayingTimelines[3201]=.1f;f.Frame();native.PlayingTimelines.Remove(3201);f.Frame();
        Assert.That(Vector3.Distance(source.Position,new Vector3(end.X,0,end.Y)),Is.LessThan(.001));Assert.That(f.Rows(25570),Has.Length.EqualTo(2));
    }

    [TestCase(SanctityRouteProfile.LegacyPractice)] [TestCase(SanctityRouteProfile.PinnedAsuRoutes)]
    public void DeadOriginalCannotBecomeAGenericReplacementChargeCaster(SanctityRouteProfile profile)
    {
        using var f=new Fixture(profile);f.Advance(106);var source=f.Originals.Single(a=>a.BNpcBaseId==0x3158);var id=source.EntityId;
        source.ApplyDamage(source.Health,7,"source dies before original charge");f.Advance(116.5f);
        Assert.That(f.Rows(25570),Has.Length.EqualTo(3));Assert.That(f.Rows(25570).Any(r=>r["actor"]==Id(id)),Is.False);
        Assert.That(f.Scenario.Encounter.Cues.Count(c=>c.Kind=="Resolve"&&c.ActionId==25570),Is.EqualTo(6));
    }

    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")]
    public void BoundaryClearsOriginalsAndPendingObservedLandingsWithoutLateNativeReleases(string operation)
    {
        using var f=new Fixture(SanctityRouteProfile.PinnedAsuRoutes);f.Advance(109.96f);var originals=f.Originals;
        Assert.That(f.Rows(25570),Has.Length.EqualTo(2));var before=f.Rows(25570).Length;
        if(operation=="leave")f.Game.Leave();
        else f.Game.StartScenario(new(new DsrScenario(operation=="restart"?DsrStart.P2Thordan:DsrStart.P3Nidhogg,()=>true,sanctityProfile:SanctityRouteProfile.PinnedAsuRoutes),new LocalPartyProvider(),null,0,19));
        for(var i=0;i<30;i++)f.Frame();Assert.That(originals.All(a=>!a.IsActive),Is.True);Assert.That(f.Rows(25570),Has.Length.EqualTo(before));
    }

    [TestCase(SanctityRouteProfile.LegacyPractice)] [TestCase(SanctityRouteProfile.PinnedAsuRoutes)]
    public void ADeadMarkedRecipientSuppressesOnlyItsOwnTwoSeversWithoutRetargeting(SanctityRouteProfile profile)
    {
        using var f=new Fixture(profile);f.Advance(106);
        var marked=f.Scenario.Encounter.Hazards.Where(h=>h.ActionId==25571).Select(h=>h.TargetSlot).Distinct()
            .First(slot=>f.Game.World.Party.Get(slot)is SimPartyNpc);
        ((SimPartyNpc)f.Game.World.Party.Get(marked)!).OnKilled(false);f.Advance(116.6f);
        var cues=f.Scenario.Encounter.Cues.Where(c=>c.ActionId==25571&&c.Kind=="Resolve").ToArray();
        Assert.That(cues,Has.Length.EqualTo(4));Assert.That(cues.Count(c=>c.TargetSlot==marked),Is.EqualTo(2));
        Assert.That(f.Rows(25571),Has.Length.EqualTo(2));Assert.That(f.Rows(25570),Has.Length.EqualTo(6));
        Assert.That(f.Rows(25571).All(r=>r["target"]!=Id(f.Game.World.Party.Get(marked)!.EntityId)),Is.True);
    }

    private static float F(string s)=>float.Parse(s,CultureInfo.InvariantCulture);
    private static string Id(uint id)=>id.ToString("X8");
    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};
        internal readonly DsrScenario Scenario;private readonly float dt;
        internal SimEnemy[] Originals=>Game.World.Children.OfType<SimEnemy>().Where(a=>a.IsActive&&a.BNpcBaseId is 0x3139 or 0x3158 or 0x3130).ToArray();
        internal Fixture(SanctityRouteProfile profile,float dt=.05f,int frames=0)
        {
            this.dt=dt;Scenario=new(DsrStart.P2Thordan,()=>true,sanctityProfile:profile);Fake.BattleCharas.PacketSpawnFrames=(frames,frames);Fake.Timeline.Clock=()=>Game.Events.Elapsed;
            DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>Game.Events.Elapsed));DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Fake.BattleCharas.Player.ClassJob=28;Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,19));Frame();
        }
        internal void Frame()
        {
            foreach(var actor in Game.World.Children.OfType<SimEnemy>())if(actor.Proxy is{} p&&Fake.BattleCharas.ActorAt(p.Slot)is{} native)native.IsModelReady=actor.BNpcBaseId!=0x233C;
            Fake.Frame(dt,Game.Tick);
        }
        internal void Advance(float time)
        {
            var remaining=(int)Math.Ceiling(Math.Max(0,time-Scenario.Encounter.Time)/dt)+100;
            while(Scenario.Encounter.Time<time)
            {
                Assert.That(remaining--,Is.GreaterThan(0),$"Scenario clock stalled at {Scenario.Encounter.Time}: {string.Join(";",Scenario.Encounter.CoverageGaps)}");
                Frame();
            }
        }
        internal Dictionary<string,string>[] Rows(int action)=>Fake.Timeline.Rows.Where(r=>r["kind"]=="ability"&&r["id"]==action.ToString()).ToArray();
        internal int Timeline(uint id,ushort timeline)=>Fake.Timeline.Rows.Count(r=>F(r["t"])>=90&&r["kind"]=="ac"&&r["actor"]==Id(id)&&r["id"]=="0x197"&&r["p"]==SimTimeline.Params(timeline));
        public void Dispose()=>Game.Dispose();
    }
}
