using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dsr.Rules;
using System.Numerics;

namespace AnoMech.Tests;

public sealed class DsrMercyHelperCastTests
{
    [TestCase(13f)] [TestCase(48.4f)]
    public void EightOriginalHelpersCastOnceBeforeTheRetainedImpact(float impact)
    {
        using var f = new Fixture();
        f.Advance(impact - 1.6f);
        Assert.That(f.Game.World.Children.OfType<SimEnemy>().Any(a=>a.Proxy is {IsCasting:true,CastActionId:25545}), Is.False);
        f.Advance(impact - 1.4f);
        var hazards = f.Scenario.Encounter.Hazards.Where(h => h.ActionId == 25545 && Math.Abs(h.Resolve-impact)<.001f).ToArray();
        var helpers = f.Game.World.Children.OfType<SimEnemy>().Where(a => a.Proxy is {IsCasting:true,CastActionId:25545}).ToArray();
        Assert.That(hazards, Has.Length.EqualTo(8));
        Assert.That(helpers, Has.Length.EqualTo(8));
        Assert.That(helpers.All(a => a.BNpcBaseId == 0x233C && !a.Targetable && a.SpawnConfig.Visibility == SpawnVisibility.InvisibleHelper && a.Proxy!.TotalCastTime > 1.1f), Is.True);
        var ids = helpers.Select(a => a.EntityId.ToString("X8")).ToHashSet();
        var casts = f.Fake.Timeline.Rows.Where(r => r["kind"]=="cast" && r["id"]=="25545" && ids.Contains(r["actor"])).ToArray();
        Assert.That(casts, Has.Length.EqualTo(8));
        Assert.That(casts.All(r => r["target"]==r["actor"]), Is.True);
        f.Advance(impact+.6f);
        var packets = f.Fake.Timeline.Rows.Where(r => r["kind"]=="ability" && r["id"]=="25545" && ids.Contains(r["actor"])).ToArray();
        Assert.That(packets, Has.Length.EqualTo(8));
        Assert.That(packets.All(r => r["target"]==r["actor"]), Is.True);
        foreach(var packet in packets)
        {
            var helper=helpers.Single(a=>a.EntityId.ToString("X8")==packet["actor"]);
            var hazard=hazards[Array.IndexOf(helpers,helper)];
            Assert.That(packet["targets"].Split(' ',StringSplitOptions.RemoveEmptyEntries), Is.EquivalentTo(hazard.ResolvedHitSlots.Select(slot=>f.Game.World.Party.Get(slot)!.EntityId.ToString("X8"))));
        }
        Assert.That(hazards.All(h => h.Resolved && h.NativeCastAlreadyPresented && h.Radius==50 && Math.Abs(h.HalfAngle-MathF.PI/12)<.001f), Is.True);
        f.Advance(impact+2);
        Assert.That(helpers.All(a => !a.IsActive), Is.True);
    }

    [TestCase(false,false)] [TestCase(true,false)] [TestCase(false,true)] [TestCase(true,true)]
    public void InFlightCastCannotReleaseAfterLeaveOrPhaseJump(bool jump,bool source)
    {
        using var f = new Fixture(source); f.Advance(11.6f);
        var helpers=f.Game.World.Children.OfType<SimEnemy>().Where(a=>a.Proxy is {IsCasting:true,CastActionId:25545}).ToArray();
        Assert.That(helpers,Has.Length.EqualTo(8));
        if(jump)f.Game.StartScenario(new(new DsrScenario(DsrStart.P3Nidhogg,()=>true),new LocalPartyProvider(),null,0,19));
        else f.Game.Leave();
        for(var i=0;i<100;i++)f.Frame();
        Assert.That(helpers.All(a=>!a.IsActive),Is.True);
        Assert.That(f.Fake.Timeline.Rows.Count(r=>r["kind"]=="ability"&&r["id"]=="25545"),Is.Zero);
    }

    [TestCase(13f)] [TestCase(48.4f)]
    public void DevelopmentMeshlessHelpersKeepTheirCastFacingWhenTheBaitMovesAfterTheSnapshot(float impact)
    {
        using var f=new Fixture(true);f.Advance(impact-1.4f);
        var helpers=f.Game.World.Children.OfType<SimEnemy>().Where(a=>a.Proxy is{IsCasting:true,CastActionId:25545}).ToArray();
        Assert.That(helpers,Has.Length.EqualTo(8));Assert.That(helpers.All(a=>a.Proxy is{Exists:true,IsModelReady:false}),Is.True);
        var frozen=helpers.ToDictionary(a=>a.EntityId,a=>a.Casting.Rotation);
        var hazards=f.Scenario.Encounter.Hazards.Where(h=>h.ActionId==25545&&Math.Abs(h.Resolve-impact)<.001f).ToArray();
        Assert.That(hazards.All(h=>!h.FollowFacing),Is.True);
        f.Game.World.Party.Get(0)!.SetPosition(new Vector3(-15,0,0));f.Advance(impact+.5f);
        var packets=f.Fake.BattleCharas.ActionEffects.Where(p=>p.Effect.ActionId==25545&&frozen.ContainsKey(p.Source)).ToArray();
        Assert.That(packets,Has.Length.EqualTo(8));
        foreach(var p in packets)
        {
            Assert.That(p.Effect.AnimationTarget!.Value.ObjectId,Is.EqualTo(p.Source));
            Assert.That(MathF.Sin(p.Effect.Rotation),Is.EqualTo(MathF.Sin(frozen[p.Source])).Within(.001));
            Assert.That(MathF.Cos(p.Effect.Rotation),Is.EqualTo(MathF.Cos(frozen[p.Source])).Within(.001));
        }
    }

    [Test]
    public void DevelopmentHelpersUnboundAtTheOriginalImpactCannotFallBackOrReplayAfterBinding()
    {
        using var f=new Fixture(true);f.Advance(11.3f);f.Fake.BattleCharas.PacketSpawnFrames=(200,200);
        f.Advance(13.6f);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(p=>p.Effect.ActionId==25545),Is.False);
        f.Fake.BattleCharas.PacketSpawnFrames=(0,0);f.Advance(18);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(p=>p.Effect.ActionId==25545),Is.False);
    }

    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install(); internal readonly Game Game=new(){GodMode=true};
        internal readonly DsrScenario Scenario;
        internal Fixture(bool source=false)
        {
            Scenario=new(DsrStart.P2Thordan,()=>true,profileSet:source?DsrProfileSet.PinnedDevelopment:DsrProfileSet.Independent);
            Fake.Timeline.Clock=()=>Game.Events.Elapsed;
            DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config),new Configuration()); DalamudServices.Install(nameof(Plugin.Game),Game);
            Fake.BattleCharas.Player.ClassJob=24; Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,19));Frame();
        }
        internal void Frame()=>Fake.Frame(.025f,Game.Tick);
        internal void Advance(float time){while(Scenario.Encounter.Time<time)Frame();}
        public void Dispose()=>Game.Dispose();
    }
}
