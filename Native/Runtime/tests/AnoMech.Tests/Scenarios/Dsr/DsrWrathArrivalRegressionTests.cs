using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrWrathArrivalRegressionTests
{
    [TestCase(.05f)] [TestCase(.7f)]
    public void ExistingSeventeenWrathResolvesRetainTheirFirstNativeResponseWithDelayedPackets(float dt)
    {
        var fake=FakeGame.Install();using var game=new Game{GodMode=true};fake.BattleCharas.PacketSpawnFrames=(3,3);fake.Timeline.Clock=()=>game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        void Frame(){foreach(var a in game.World.Children.OfType<SimEnemy>())if(a.Proxy is{} p&&fake.BattleCharas.ActorAt(p.Slot)is{} n)n.IsModelReady=a.BNpcBaseId!=0x233C;fake.Frame(dt,game.Tick);}
        fake.BattleCharas.Player.ClassJob=28;game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();var scenario=new DsrScenario(DsrStart.P5Thordan,()=>true);
        game.StartScenario(new(scenario,new LocalPartyProvider(),null,0,19));Frame();while(scenario.Encounter.Time<71.5f)Frame();
        int[] actions=[27533,27534,25306,25547,25573,27536];
        Assert.That(scenario.Encounter.Cues.Count(c=>c.Kind=="Resolve"&&actions.Contains(c.ActionId)),Is.EqualTo(17));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e=>actions.Contains((int)e.Effect.ActionId)),Is.EqualTo(17));
    }
}
