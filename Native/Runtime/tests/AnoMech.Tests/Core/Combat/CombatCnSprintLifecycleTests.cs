using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class CombatCnSprintLifecycleTests
{
    private FakeGame fake = null!;
    private Game game = null!;
    private SimPartyNpc actor = null!;
    private CombatCnSprintLifecycle sprint = null!;
    private bool combat;

    [SetUp] public void Start()
    {
        fake = FakeGame.Install(); game = new();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); fake.Frame(.1f, game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new LocalPartyProvider(), null, 0, 7));
        fake.Frame(.1f, game.Tick);
        foreach (var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>()) bot.AiEnabled = false;
        actor = game.World.Party.AllMembers().OfType<SimPartyNpc>().First();
        combat = false;
        sprint = new(actor, new(31, 17), () => combat);
    }

    [TearDown] public void Stop() { sprint.Dispose(); game.Dispose(); }
    private SimStatus? Status(ushort id) => actor.FindStatus(id, actor.GameObjectId);
    private void Expire() => Status(50)!.Tick(21);

    [TestCase(false, 20)][TestCase(true, 10)]
    public void StartFreezesDurationAtUse(bool fighting, int duration)
    {
        combat = fighting;
        Assert.That(sprint.TryApply(), Is.True);
        Assert.That(Status(50)!.RemainingTime, Is.EqualTo(duration));
        Assert.That(Status(50)!.Stacks, Is.EqualTo(31));
        combat = !combat; sprint.Tick();
        Assert.That(Status(50)!.RemainingTime, Is.EqualTo(duration));
    }

    [Test] public void OutOfCombatExpiryCreatesPermanentJogWithExplicitParameter()
    {
        sprint.TryApply(); Expire();
        Assert.That(Status(4209), Is.Not.Null);
        Assert.That(Status(4209)!.Stacks, Is.EqualTo(17));
        Status(4209)!.Tick(10000);
        Assert.That(Status(4209)!.IsActive, Is.True);
    }

    [Test] public void EnteringCombatRemovesJogAndLeavingDoesNotRestoreIt()
    {
        sprint.TryApply(); Expire(); combat = true; sprint.Tick();
        Assert.That(Status(4209), Is.Null);
        combat = false; sprint.Tick(); Assert.That(Status(4209), Is.Null);
    }

    [Test] public void ExpiryReadsCurrentCombatWithoutWaitingForLifecycleTick()
    {
        sprint.TryApply(); combat = true; Expire();
        Assert.That(Status(4209), Is.Null);
    }

    [Test] public void EarlyLossNeverGrantsJog()
    {
        sprint.TryApply(); Status(50)!.Despawn(); Assert.That(Status(4209), Is.Null);
    }

    [Test] public void ReappliedForeignRevisionIsNeitherConvertedNorRemoved()
    {
        sprint.TryApply(); var original = Status(50)!; original.Reapply(30, 1);
        Assert.That(sprint.TryApply(), Is.False);
        sprint.Dispose(); Assert.That(original.IsActive, Is.True);
        original.Tick(31); Assert.That(Status(4209), Is.Null);
    }

    [Test] public void ForeignJogIsNeitherAdoptedNorRemoved()
    {
        var foreign = actor.AddStatus(4209, 0, 8)!;
        Assert.That(sprint.TryApply(), Is.False);
        combat = true; sprint.Tick(); sprint.Dispose(); Assert.That(foreign.IsActive, Is.True);
    }

    [Test] public void RefreshAndDisposalDoNotTriggerExpiryFollowup()
    {
        sprint.TryApply(); var prior = Status(50)!;
        sprint.TryApply(); Assert.That(prior.IsActive, Is.False);
        Assert.That(Status(4209), Is.Null);
        sprint.Dispose(); Assert.That(Status(50), Is.Null); Assert.That(Status(4209), Is.Null);
    }

    [Test] public void DeadActorHasNoSprintOrJogWrites()
    {
        fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!.Health = 0;
        Assert.That(sprint.TryApply(), Is.False); sprint.Tick();
        Assert.That(Status(50), Is.Null); Assert.That(Status(4209), Is.Null);
    }
}
