using System.Numerics;
using System.Text.Json;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrP5SalvationSceneTests
{
    [TestCase(.05f,1,SanctityRouteProfile.LegacyPractice)] [TestCase(.05f,3,SanctityRouteProfile.LegacyPractice)]
    [TestCase(.7f,1,SanctityRouteProfile.LegacyPractice)] [TestCase(.05f,3,SanctityRouteProfile.PinnedAsuRoutes)]
    public void ActualOriginalBodiesOwnOnceSelfVisualsWithoutPartyResponseOrRulesChanges(float dt,int frames,SanctityRouteProfile profile)
    {
        using var f=new Fixture(dt,frames,profile);f.Advance(110);Assert.That(f.Snapshot.GetProperty("DeathstormSubmitted").GetBoolean(),Is.False);
        f.Advance(113);var vid=f.Vid;var dark=f.Dark;
        Assert.That(f.Game.World.Children.OfType<SimEnemy>().Count(a=>a.IsActive&&a.BNpcBaseId==0x3156),Is.EqualTo(1));
        Assert.That(vid.Position.X,Is.EqualTo(23));Assert.That(vid.Position.Z,Is.EqualTo(0));Assert.That(vid.Rotation,Is.EqualTo(-MathF.PI/2));
        Assert.That(f.Appearance(vid),Is.EqualTo(1));Assert.That(f.Packets.Where(p=>p.Effect.ActionId==27540).Single().Source,Is.EqualTo(dark.EntityId));
        f.Advance(116.5f);Assert.That(f.Rows("cast",27541),Has.Length.EqualTo(1));Assert.That(vid.Proxy!.CastActionId,Is.EqualTo(27541));
        f.Advance(123);
        foreach(var action in new uint[]{27540,27541})
        {
            var p=f.Packets.Single(p=>p.Effect.ActionId==action);Assert.That(p.Source,Is.EqualTo(action==27540?dark.EntityId:vid.EntityId));
            Assert.That(p.Effect.AnimationTarget!.Value.ObjectId,Is.EqualTo(p.Source));
            Assert.That(p.Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EquivalentTo(new[]{p.Source}));
            Assert.That(p.Effect.Targets!.SelectMany(t=>t.Effects!).All(e=>e.Type==0x1B),Is.True);
        }
        Assert.That(f.Scenario.Encounter.Party.Count(p=>p.Doom),Is.EqualTo(4));Assert.That(f.Scenario.Encounter.Hazards.Count(h=>h.ActionId==27542),Is.EqualTo(4));
        Assert.That(f.Scenario.Encounter.Actors.Any(a=>a.OID==0x3157),Is.False);Assert.That(vid.Targetable,Is.False);
        Assert.That(f.Snapshot.GetProperty("DeathstormAt").GetSingle(),Is.EqualTo(111.61f).Within(.001));Assert.That(f.Snapshot.GetProperty("WingsAt").GetSingle(),Is.EqualTo(120.96f).Within(.001));
        Assert.That(f.Snapshot.GetProperty("WingsCastAt").GetSingle(),Is.EqualTo(115.66f).Within(.001));
        f.Advance(148);Assert.That(vid.IsActive,Is.False);Assert.That(f.Snapshot.GetProperty("Retired").GetBoolean(),Is.True);
    }

    [TestCase("darkscale")] [TestCase("vidofnir")]
    public void DeadOriginalOwnerCannotFallBackOrRespawn(string which)
    {
        using var f=new Fixture();f.Advance(which=="darkscale"?111:117);var actor=which=="darkscale"?f.Dark:f.Vid;
        var native=f.Fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!;actor.ApplyDamage(actor.Health,9);f.Frame();
        if(which=="vidofnir")Assert.That(native.IsCasting,Is.False);
        f.Advance(124);Assert.That(f.Packets.Any(p=>p.Effect.ActionId==(which=="darkscale"?27540:27541)),Is.False);
        Assert.That(f.Fake.Timeline.Rows.Count(r=>r["kind"]=="spawn"&&r["id"]==actor.BNpcBaseId.ToString()&&float.Parse(r["t"],System.Globalization.CultureInfo.InvariantCulture)>105),Is.EqualTo(1));
    }

    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")]
    public void BoundaryCancelsPendingOriginalReleaseAndDoesNotRetainVidofnir(string operation)
    {
        using var f=new Fixture();f.Advance(117);var vid=f.Vid;var native=f.Fake.BattleCharas.ActorAt(vid.Proxy!.Slot)!;Assert.That(native.IsCasting,Is.True);
        var count=f.Fake.BattleCharas.ActionEffects.Count;
        if(operation=="leave")f.Game.Leave();else f.Game.StartScenario(new(new DsrScenario(operation=="jump"?DsrStart.P6Dragons:DsrStart.P5Thordan,()=>true),new LocalPartyProvider(),null,0,19));
        for(var i=0;i<30;i++)f.Frame();Assert.That(native.IsCasting,Is.False);Assert.That(vid.IsActive,Is.False);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Skip(count).Any(p=>p.Effect.ActionId is 27540 or 27541),Is.False);
    }

    [TestCase("packet")] [TestCase("model")]
    public void LateBindingCannotReplayPastDeathstormOrWingsEvenWhenModelsBecomeReady(string delay)
    {
        using var f=new Fixture(.7f);if(delay=="packet")f.Fake.BattleCharas.PacketSpawnFrames=(18,18);else f.Ready=false;f.Advance(124);
        Assert.That(f.Packets.Any(p=>p.Effect.ActionId is 27540 or 27541),Is.False);Assert.That(f.Snapshot.GetProperty("DeathstormAttempted").GetBoolean(),Is.True);
        Assert.That(f.Snapshot.GetProperty("WingsMissedAtOriginalAnchor").GetBoolean(),Is.True);
        f.Ready=true;f.Advance(145);Assert.That(f.Vid.Proxy is{Exists:true,IsModelReady:true},Is.True);
        Assert.That(f.Packets.Any(p=>p.Effect.ActionId is 27540 or 27541),Is.False);Assert.That(f.Rows("cast",27541),Is.Empty);
    }

    [Test]
    public void UnreadyAppearanceWaitsForModelAndNeverUsesOpeningVisualIdentity()
    {
        using var f=new Fixture();f.Ready=false;f.Advance(114);Assert.That(f.Appearance(f.Vid),Is.EqualTo(0));
        Assert.That(f.Packets.Any(p=>p.Effect.ActionId==27540),Is.False);f.Ready=true;f.Advance(123);
        Assert.That(f.Appearance(f.Vid),Is.EqualTo(1));Assert.That(f.Packets.Count(p=>p.Effect.ActionId==27541),Is.EqualTo(1));
        Assert.That(f.Packets.Any(p=>p.Effect.ActionId==27540),Is.False);Assert.That(f.Game.World.Children.OfType<SimEnemy>().Any(a=>a.IsActive&&a.BNpcBaseId is 0x3167 or 0x3168),Is.False);
    }

    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};internal readonly DsrScenario Scenario;
        internal bool Ready=true;private readonly float dt;private readonly int before;
        internal SimEnemy Vid=>Game.World.Children.OfType<SimEnemy>().Single(a=>a.IsActive&&a.BNpcBaseId==0x3157);
        internal SimEnemy Dark=>Game.World.Children.OfType<SimEnemy>().Single(a=>a.IsActive&&a.BNpcBaseId==0x3156);
        internal IReadOnlyList<(uint Source,ActionEffectData Effect)> Packets=>Fake.BattleCharas.ActionEffects.Skip(before).ToArray();
        internal JsonElement Snapshot{get{using var d=JsonDocument.Parse(JsonSerializer.Serialize(Scenario.P5SalvationSceneSnapshot));return d.RootElement.Clone();}}
        internal Fixture(float dt=.05f,int frames=1,SanctityRouteProfile profile=SanctityRouteProfile.LegacyPractice)
        {
            this.dt=dt;Fake.BattleCharas.PacketSpawnFrames=(frames,frames);Fake.Timeline.Clock=()=>Game.Events.Elapsed;
            DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Fake.BattleCharas.Player.ClassJob=28;Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();Scenario=new(DsrStart.P5Thordan,()=>true,sanctityProfile:profile);
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,19));Frame();Advance(105);before=Fake.BattleCharas.ActionEffects.Count;
        }
        internal void Frame(){foreach(var a in Game.World.Children.OfType<SimEnemy>())if(a.Proxy is{} p&&Fake.BattleCharas.ActorAt(p.Slot)is{} n){n.IsModelReady=Ready&&a.BNpcBaseId!=0x233C;n.HoldCastUntilResponse=true;}Fake.Frame(dt,Game.Tick);}
        internal Dictionary<string,string>[] Rows(string kind,int action)=>Fake.Timeline.Rows.Where(r=>r["kind"]==kind&&r["id"]==action.ToString()&&float.Parse(r["t"],System.Globalization.CultureInfo.InvariantCulture)>105).ToArray();
        internal int Appearance(SimEnemy actor)=>Fake.Timeline.Rows.Count(r=>r["kind"]=="ac"&&r["actor"]==actor.EntityId.ToString("X8")&&r["id"]=="0x197"&&r["p"]==SimTimeline.Params(7748u)&&float.Parse(r["t"],System.Globalization.CultureInfo.InvariantCulture)>105);
        internal void Advance(float time){var budget=(int)Math.Ceiling(Math.Max(0,time-Scenario.Encounter.Time)/dt)+100;while(Scenario.Encounter.Time<time){Assert.That(budget--,Is.GreaterThan(0));Frame();}}
        public void Dispose()=>Game.Dispose();
    }
}
