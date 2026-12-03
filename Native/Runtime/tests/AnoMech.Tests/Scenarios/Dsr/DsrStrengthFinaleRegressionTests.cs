using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrStrengthFinaleRegressionTests
{
    [TestCase("original-guides")] [TestCase("ground-bars")]
    public void FirstStrengthSecondHalfCannotLoseItsOriginalGuideActorsOrFullGroundCastWindows(string check)
    {
        var fake=FakeGame.Install();using var game=new Game{GodMode=true};
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        var scenario=new DsrScenario(DsrStart.P2Thordan,()=>true);fake.BattleCharas.Player.ClassJob=28;
        void Frame()
        {
            foreach(var a in game.World.Children.OfType<SimEnemy>())if(a.Proxy is{} p&&fake.BattleCharas.ActorAt(p.Slot) is{} native)native.IsModelReady=true;
            fake.Frame(.05f,game.Tick);
        }
        void Advance(float time){while(scenario.Encounter.Time<time)Frame();}
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();game.StartScenario(new(scenario,new LocalPartyProvider(),null,0,19));Frame();
        Advance(24.2f);uint[] oids=[0x3139,0x3158,0x313A,0x315C];
        var originals=game.World.Children.OfType<SimEnemy>().Where(a=>oids.Contains(a.BNpcBaseId)).ToArray();
        Assert.That(originals,Has.Length.EqualTo(4));
        if(check=="original-guides")
        {
            Advance(45);Assert.That(originals.All(a=>a.IsActive),Is.True,"The authored later actors must be the actual four introduction instances.");
            foreach(var a in originals)Assert.That(fake.Timeline.Rows.Count(r=>r["kind"]=="ac"&&r["actor"]==a.EntityId.ToString("X8")&&r["id"]=="0x197"&&r["p"]==SimTimeline.Params(7747)),Is.EqualTo(1));
        }
        else
        {
            Advance(54);Assert.That(fake.Timeline.Rows.Count(r=>r["kind"]=="cast"&&r["id"]=="25564"),Is.EqualTo(3));
            Assert.That(fake.Timeline.Rows.Count(r=>r["kind"]=="cast"&&r["id"]=="25567"),Is.EqualTo(8));
            Assert.That(fake.Timeline.Rows.Any(r=>r["kind"]=="ability"&&r["id"] is "25564" or "25567"),Is.False,"Preparing their full original native bars cannot resolve the unchanged future rule hits early.");
        }
    }
}

