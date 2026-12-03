using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
namespace AnoMech.Tests;
public sealed class DsrPierceExecutionTests
{
    [TestCase(false)] [TestCase(true)]
    public void PierceKillsOwnedHaurchefantUnlessProtectedWithoutNominalDamage(bool protectedAtExecution)
    {
        var fake=FakeGame.Install(); using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());
        DalamudServices.Install(nameof(Plugin.Game),game);
        fake.BattleCharas.Player.ClassJob=24;
        void Frame()=>fake.Frame(1f/60f,game.Tick);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local,_=>{});Frame();
        var protect=true;
        var scenario=new DsrScenario(DsrStart.P4Rescue,()=>protect);
        game.StartScenario(new(scenario,new LocalPartyProvider(),null,0,7),_=>{});Frame();
        Assert.That(scenario.Encounter.EnableNominalRescueDamage,Is.False);
        while(scenario.Encounter.Time<70)Frame();
        var haur=game.World.Children.OfType<SimEnemy>().Single(a=>a.BNpcBaseId==0x333D);
        Assert.That(haur.Health,Is.GreaterThan(0));
        protect=protectedAtExecution;
        for(var i=0;i<90;i++)Frame();
        Assert.That(scenario.Encounter.Failures.Any(f=>f.Reason.Contains("圣枪贯穿")),Is.True);
        Assert.That(haur.Health>0,Is.EqualTo(protectedAtExecution));
        Assert.That(haur.Dead,Is.EqualTo(!protectedAtExecution));
        Assert.That(scenario.Encounter.HaurchefantHP>0,Is.EqualTo(protectedAtExecution));
    }
}
