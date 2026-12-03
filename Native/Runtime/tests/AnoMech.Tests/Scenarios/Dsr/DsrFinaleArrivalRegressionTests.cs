using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrFinaleArrivalRegressionTests
{
    [TestCase(.05f)] [TestCase(.7f)]
    public void ThreeOriginalFinalKnightsExistBeforeTheirOriginalCastWindow(float dt)
    {
        var fake=FakeGame.Install();using var game=new Game{GodMode=true};fake.BattleCharas.PacketSpawnFrames=(3,3);fake.Timeline.Clock=()=>game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        void Frame(){foreach(var a in game.World.Children.OfType<SimEnemy>())if(a.Proxy is{} p&&fake.BattleCharas.ActorAt(p.Slot)is{} n)n.IsModelReady=a.BNpcBaseId!=0x233C;fake.Frame(dt,game.Tick);}
        fake.BattleCharas.Player.ClassJob=28;game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();var scenario=new DsrScenario(DsrStart.P5Thordan,()=>true);
        game.StartScenario(new(scenario,new LocalPartyProvider(),null,0,19));Frame();while(scenario.Encounter.Time<132)Frame();
        uint[] oids=[0x313A,0x313B,0x315F];var bodies=game.World.Children.OfType<SimEnemy>().Where(a=>a.IsActive&&oids.Contains(a.BNpcBaseId)).ToArray();
        Assert.That(bodies.Select(a=>a.BNpcBaseId),Is.EquivalentTo(oids));Assert.That(bodies.All(a=>a.Proxy is{Exists:true}),Is.True);
    }
}
