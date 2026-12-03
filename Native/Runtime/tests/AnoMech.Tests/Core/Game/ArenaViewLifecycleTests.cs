using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class ArenaViewLifecycleTests
{
    [TestCase(SessionMode.Local, 1)]
    [TestCase(SessionMode.Peer, 0)]
    public void OnlyAnExplicitLocalStartRequestsArenaOrientation(SessionMode mode, int requests)
    {
        var fake=FakeGame.Install(); using var game=new Game { GodMode=true };
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());
        DalamudServices.Install(nameof(Plugin.Game),game);
        void Frame()=>fake.Frame(.1f,game.Tick);
        game.ZoneIn(DsrZone.Instance,mode); Frame();
        Assert.That(fake.Zone.ArenaViewRequests,Is.Zero);
        var scenario=new DsrScenario(DsrStart.P4Eyes);
        game.StartScenario(new(scenario,new LocalPartyProvider(),null,0,7)); Frame();
        Assert.That(fake.Zone.ArenaViewRequests,Is.EqualTo(requests));
        if(mode==SessionMode.Local)
        {
            Assert.That(fake.Zone.ArenaViewCenter,Is.EqualTo(new Vector3(100,0,100)));
            scenario.Encounter.SelectPhase(AnoMech.Scenarios.Dsr.Rules.Phase.P4Rescue);
            Frame(); Assert.That(fake.Zone.ArenaViewRequests,Is.EqualTo(1));
            game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,8)); Frame();
            Assert.That(fake.Zone.ArenaViewRequests,Is.EqualTo(2));
            Assert.That(fake.Zone.ArenaViewInitializations,Is.EqualTo(1));
        }
        game.Leave(); Frame();
        Assert.That(fake.Zone.ArenaViewInitializations,Is.EqualTo(requests));
    }
}
