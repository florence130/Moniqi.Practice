using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrHolyBladedanceRegressionTests
{
    [TestCase("six-hit-rules")] [TestCase("bash-control-intent")]
    public void FirstStrengthMustHaveActualRepeatedConeJudgementsAndTheOriginalBashControlIntent(string check)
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
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();game.StartScenario(new(scenario,new LocalPartyProvider(),null,0,19));Frame();
        while(scenario.Encounter.Time<(check=="six-hit-rules"?64:58.5f))Frame();
        if(check=="six-hit-rules")
        {
            var hits=scenario.Encounter.Cues.Where(c=>c.Kind=="Resolve"&&c.ActionId==25299).ToArray();
            Assert.That(hits,Has.Length.EqualTo(12));Assert.That(hits.All(c=>c.AssociatedHazard!=null&&c.ResolvedHitSlots!=null),Is.True);
            Assert.That(fake.Timeline.Rows.Count(r=>r["kind"]=="ability"&&r["id"]=="25299"),Is.EqualTo(12));
        }
        else Assert.That(scenario.Encounter.Party.Take(2).All(p=>p.StatusStacks.ContainsKey(3165)),Is.True,
            "Protected practice keeps the actual rule intent while the native boundary ignores action/movement control.");
    }
}
