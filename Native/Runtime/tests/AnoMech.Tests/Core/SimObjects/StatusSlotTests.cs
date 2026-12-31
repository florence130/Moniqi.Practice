using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class StatusSlotTests
{
    [Test]
    public void HiddenGrantsReserveSlotsAndTheFirstHoleIsReusedEvenBeforeCleanup()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        game.ZoneIn(DsrZone.Instance, SessionMode.Local, _ => { });
        fake.Frame(1f / 60, game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P4Eyes), new LocalPartyProvider(), null, 0, 7), _ => { });
        fake.Frame(1f / 60, game.Tick);
        var actor = game.World.Party.Get(0)!;
        foreach (var grant in actor.ActiveStatuses) grant.Despawn();
        Assert.That(actor.AddStatus(SimOnlyStatus.First, 30)!.Slot, Is.EqualTo(-1));
        SimStatus Add(uint source) => actor.AddStatus(2775, 30, sourceObject: new() { ObjectId = source }, hidden: source == 1)!;
        var grants = Enumerable.Range(1, 60).Select(i => Add((uint)i)).ToArray();
        Assert.That(grants.Select(g => g.Slot), Is.EqualTo(Enumerable.Range(0, 60)));
        Assert.That(Add(61).Slot, Is.EqualTo(-1));
        grants[59].Despawn();
        grants[31].Despawn();
        Assert.That(Add(62).Slot, Is.EqualTo(31));
        Assert.That(Add(63).Slot, Is.EqualTo(59));
        Assert.That(Add(64).Slot, Is.EqualTo(-1));
    }
}
