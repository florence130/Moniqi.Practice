using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Top;

namespace AnoMech.Tests;

public sealed partial class TopPlayerCombatTests
{
    [TestCase(3, 16534u, false)]
    [TestCase(3, 133u, false)]
    [TestCase(4, 3583u, false)]
    [TestCase(2, 16534u, true)]
    [TestCase(3, 186u, true)]
    [TestCase(3, 25861u, true)]
    public void Level90RaiseDistinguishesPlannedRecoveryFromProtection(int priority, uint action, bool defer)
    {
        Assert.That(ClientCombatRuntime.PlannedSupportBeforeRaise(CombatJobSync.Level90Item635V1, priority, action),
            Is.EqualTo(defer));
        Assert.That(ClientCombatRuntime.PlannedSupportBeforeRaise(CombatJobSync.Level80Item475V1, priority, action), Is.True);
    }

    [Test]
    public void Level90RaiseOffersTheLocalPlayerAChoiceWithAnInjuredSurvivor()
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopControlDuty.StackChasesFire,
            countdown: true, delegatePlayer: false);
        Plugin.Config.AiHealingPriority = 3;
        var party = session.Game.World.Party;
        var injured = party.Get(PartyRole.CasterDps)!;
        injured.ApplyDamage(injured.Health / 5, 7);
        var player = session.Game.Player!;
        player.OnKilled(false);
        var death = player.LifeRevision;
        for (var i = 0; i < 160 && !player.ResurrectionPending; ++i) session.Frames(1);
        Assert.That(player.ResurrectionPending, Is.True);
        Assert.That(player.Dead, Is.True);
        Assert.That(player.LifeRevision, Is.EqualTo(death));
        Assert.That(player.DecideResurrection(false), Is.True);
        session.Frames(20);
        Assert.That(player.DeclinedAutoRaiseLife, Is.EqualTo(death));
        Assert.That(player.ResurrectionPending, Is.False);
    }
}
