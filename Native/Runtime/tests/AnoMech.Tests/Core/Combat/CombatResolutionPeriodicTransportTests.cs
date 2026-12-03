using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Dsr;
namespace AnoMech.Tests;

public sealed class CombatResolutionPeriodicTransportTests
{
    [Test]
    public void OwnedStatusTracksIndependentSourcesDispelExpiryAndStaleGeneration()
    {
        var fake=FakeGame.Install(); using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration()); DalamudServices.Install(nameof(Plugin.Game),game);
        fake.BattleCharas.Player.ClassJob=24;
        game.ZoneIn(DsrZone.Instance,SessionMode.Local,_=>{}); fake.Frame(1f/60,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7),_=>{}); fake.Frame(1f/60,game.Tick);
        long generation=1;
        var transport=new OwnedWorldCombatTransport(game.World,Guid.NewGuid(),()=>generation,()=>true,()=>true);
        var first=game.World.Party.Get(0)!; var second=game.World.Party.Get(1)!; var target=game.World.Party.Get(4)!;
        Assert.That(transport.TryBind(first,out var a),Is.True); Assert.That(transport.TryBind(second,out var b),Is.True); Assert.That(transport.TryBind(target,out var t),Is.True);
        Assert.That(transport.AddPeriodicStatus(a!,t!,158,2),Is.True); Assert.That(transport.AddPeriodicStatus(b!,t!,158,2),Is.True);
        Assert.That(target.ActiveStatuses.Count(s=>s.StatusId==158),Is.EqualTo(2));
        target.RemoveStatus(158,first.GameObjectId);
        Assert.That(transport.PeriodicStatusState(a!,t!,158),Is.EqualTo(CombatPeriodicStatusState.Removed));
        Assert.That(transport.PeriodicStatusState(b!,t!,158),Is.EqualTo(CombatPeriodicStatusState.Active));
        fake.Frame(3,target.Tick);
        Assert.That(transport.PeriodicStatusState(b!,t!,158),Is.EqualTo(CombatPeriodicStatusState.Expired));
        Assert.That(transport.AddPeriodicStatus(b!,t!,158,2),Is.True);
        generation++;
        var rows=fake.BattleCharas.Timeline.Rows.Count;
        Assert.That(transport.PeriodicStatusState(b!,t!,158),Is.EqualTo(CombatPeriodicStatusState.Missing));
        transport.RemovePeriodicStatus(b!,t!,158);
        Assert.That(fake.BattleCharas.Timeline.Rows.Count,Is.EqualTo(rows));
        game.Leave(); fake.Frame(1f/60,game.Tick);
    }
}
