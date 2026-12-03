using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrDeathArrivalRegressionTests
{
    [TestCase(.05f)] [TestCase(.7f)]
    public void OriginalDeathTeamIsPreparedBeforeExistingSixteenResolves(float dt)
    {
        var fake=FakeGame.Install();using var game=new Game{GodMode=true};fake.BattleCharas.PacketSpawnFrames=(3,3);fake.Timeline.Clock=()=>game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        void Frame(){foreach(var a in game.World.Children.OfType<SimEnemy>())if(a.Proxy is{} p&&fake.BattleCharas.ActorAt(p.Slot)is{} n)n.IsModelReady=a.BNpcBaseId!=0x233C;fake.Frame(dt,game.Tick);}
        fake.BattleCharas.Player.ClassJob=28;game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();var scenario=new DsrScenario(DsrStart.P5Thordan,()=>true);
        game.StartScenario(new(scenario,new LocalPartyProvider(),null,0,19));Frame();while(scenario.Encounter.Time<112)Frame();
        uint[] oids=[0x315D,0x3166,0x3156,0x3130];var team=game.World.Children.OfType<SimEnemy>().Where(a=>a.IsActive&&oids.Contains(a.BNpcBaseId)).ToArray();
        Assert.That(team.Select(a=>a.BNpcBaseId),Is.EquivalentTo(oids));Assert.That(team.All(a=>a.Proxy is{Exists:true}),Is.True);
        while(scenario.Encounter.Time<129)Frame();
        Assert.That(scenario.Encounter.Cues.Count(c=>c.Kind=="Resolve"&&c.At>100.7f&&c.ActionId is 27531 or 27533 or 27539 or 25549 or >=25558 and <=25562),Is.EqualTo(16));
    }
}
