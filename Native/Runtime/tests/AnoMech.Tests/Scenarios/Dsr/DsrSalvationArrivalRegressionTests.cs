using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrSalvationArrivalRegressionTests
{
    [TestCase(.05f)] [TestCase(.7f)]
    public void OriginalDeathstormAndSalvationBodiesReleaseOnceWithoutExtraDoomOrPools(float dt)
    {
        var fake=FakeGame.Install();using var game=new Game{GodMode=true};fake.BattleCharas.PacketSpawnFrames=dt>.1f?(1,1):(3,3);fake.Timeline.Clock=()=>game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        fake.BattleCharas.Player.ClassJob=28;game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(dt,game.Tick);
        var scenario=new DsrScenario(DsrStart.P5Thordan,()=>true);game.StartScenario(new(scenario,new LocalPartyProvider(),null,0,19));fake.Frame(dt,game.Tick);
        while(scenario.Encounter.Time<123)
        {
            foreach(var actor in game.World.Children.OfType<SimEnemy>())if(actor.Proxy is{} p&&fake.BattleCharas.ActorAt(p.Slot)is{} native){native.IsModelReady=actor.BNpcBaseId!=0x233C;native.HoldCastUntilResponse=true;}
            fake.Frame(dt,game.Tick);
        }
        var vid=game.World.Children.OfType<SimEnemy>().Where(a=>a.IsActive&&a.BNpcBaseId==0x3157).ToArray();
        Assert.That(vid,Has.Length.EqualTo(1),"Original Death Vidofnir source must exist before its Wings cast.");
        foreach(var action in new uint[]{27540,27541})Assert.That(fake.BattleCharas.ActionEffects.Count(p=>p.Effect.ActionId==action),Is.EqualTo(1),$"Original self action {action}");
        Assert.That(scenario.Encounter.Party.Count(p=>p.Doom),Is.EqualTo(4));
        Assert.That(scenario.Encounter.Hazards.Count(h=>h.ActionId==27542),Is.EqualTo(4));
    }
}
