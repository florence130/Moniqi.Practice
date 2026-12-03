using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Control;
namespace AnoMech.Tests;
public sealed class DsrWrathFirstArrivalRegressionTests
{
    [TestCase(.05f)] [TestCase(.7f)]
    public void SelectableOriginalFirstTrioOwnsRealBodiesAndCompleteFirstDiveSignalChain(float dt)
    {
        var fake=FakeGame.Install();using var game=new Game{GodMode=true};fake.BattleCharas.PacketSpawnFrames=(1,1);
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);fake.BattleCharas.Player.ClassJob=28;
        var duty=new DsrControlDuty(game,()=>true,()=>true);ControlOutcome? outcome=null;
        void Frame(){foreach(var actor in game.World.Children.OfType<SimEnemy>())if(actor.Proxy is{} proxy&&fake.BattleCharas.ActorAt(proxy.Slot)is{} native){native.IsModelReady=actor.BNpcBaseId!=0x233C;native.HoldCastUntilResponse=true;}fake.Frame(dt,game.Tick);}
        duty.Enter(value=>outcome=value);Frame();duty.Start("P5Thordan:PinnedFirstTrio",19,value=>outcome=value);Frame();
        Assert.That(outcome?.Succeeded,Is.True,"Explicit original-first-trio profile must be selectable through actual Control duty.");
        var scene=(DsrScenario)game.ActiveScenario!;while(scene.Encounter.Time<70)Frame();
        Assert.That(scene.Encounter.Cues.Count(c=>c.Kind=="Resolve"&&c.ActionId==27531&&c.At<70),Is.EqualTo(1));
        foreach(var (action,count) in new[]{(27531u,1),(27530u,2),(29346u,1),(27535u,1)})Assert.That(fake.BattleCharas.ActionEffects.Count(p=>p.Effect.ActionId==action),Is.EqualTo(count));
        game.Leave();Frame();Assert.That(game.ActiveScenario,Is.Null);
    }
}
