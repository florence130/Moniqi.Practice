using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
namespace AnoMech.Tests;
public sealed class DsrMeteorLifecycleTests
{
    [TestCase("killed")] [TestCase("normal-timeout")] [TestCase("protected-timeout")] [TestCase("partial-protected")]
    public void MeteorOutcomeControlsBossReappearanceAndNativeLifecycle(string outcome)
    {
        var fake=FakeGame.Install();using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());
        DalamudServices.Install(nameof(Plugin.Game),game);
        fake.BattleCharas.Player.ClassJob=24;
        void Frame()=>fake.Frame(1f/60f,game.Tick);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local,_=>{});Frame();
        var protect=true;var scenario=new DsrScenario(DsrStart.P5Thordan,()=>protect);
        game.StartScenario(new(scenario,new LocalPartyProvider(),null,0,7),_=>{});Frame();
        for(var i=0;i<9000 && scenario.Encounter.Time<140.2f;i++)Frame();
        Assert.That(scenario.Encounter.Time,Is.GreaterThanOrEqualTo(140.2f));
        var meteors=game.World.Children.OfType<SimEnemy>().Where(a=>a.BNpcBaseId==0x3660).ToArray();
        Assert.That(meteors,Has.Length.EqualTo(8));
        var boss=scenario.Encounter.Actors.Single(a=>a.Key=="BossP5");
        Assert.That(boss.Targetable,Is.False);
        if(outcome=="killed")
        {
            foreach(var meteor in meteors)meteor.ApplyDamage(meteor.Health,31);
            Frame();
            Assert.That(boss.Targetable,Is.True);
            Assert.That(scenario.Encounter.Time,Is.LessThan(145));
            Assert.That(scenario.Encounter.Timeline.Single(e=>e.Name=="Meteors enrage").At,Is.LessThan(145));
        }
        else
        {
            if(outcome=="partial-protected") { foreach(var meteor in meteors.Take(3))meteor.ApplyDamage(meteor.Health,31); Frame(); }
            for(var i=0;i<1000 && scenario.Encounter.Time<154.7f;i++)Frame();
            protect=outcome!="normal-timeout";
        }
        for(var i=0;i<1000 && scenario.Encounter.Time<155.5f && !scenario.Encounter.Failed;i++)Frame();
        var impacts=scenario.Encounter.Cues.Where(c=>c.ActionId==27544).ToArray();
        Assert.That(impacts.Length,Is.EqualTo(outcome=="killed"?0:outcome=="partial-protected"?5:8));
        Assert.That(fake.BattleCharas.Timeline.Rows.Count(r=>r["kind"]=="ability" && r["id"]=="27544"),Is.EqualTo(outcome=="killed"?0:outcome=="partial-protected"?5:8));
        Assert.That(scenario.Encounter.Failures.Any(f=>f.Reason=="圣陨石未全部击破"),Is.EqualTo(outcome!="killed"));
        if(outcome=="normal-timeout")
        {
            Assert.That(scenario.Encounter.Failed,Is.True);
            Assert.That(boss.Targetable,Is.False);
            Assert.That(meteors.All(m=>m.Health>0),Is.True);
        }
        if(outcome is "protected-timeout" or "partial-protected")
        {
            Assert.That(scenario.Encounter.Failed,Is.False);
            Assert.That(scenario.Encounter.Time,Is.GreaterThan(155));
            Assert.That(boss.Targetable,Is.True);
            Assert.That(meteors.All(m=>!m.IsActive),Is.True);
            Assert.That(scenario.Encounter.Actors.Any(a=>a.Key.StartsWith("Meteor")),Is.False);
            Assert.That(scenario.Encounter.CoverageGaps.Any(g=>g.Contains("非击杀")||g.Contains("不视为击杀")),Is.True);
            Assert.That(DsrNpcCombat.SelectTarget(scenario.Encounter,0),Is.EqualTo("BossP5"));
        }
    }
}
