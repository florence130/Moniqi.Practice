using AnoMech.Core.Combat;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    [Test]
    public void RequiredMitigationDoesNotQueryActionsWhileSourceLockedAndRecoversWhenReady()
    {
        Start("WAR", enemyArea: true);
        Assert.That(bridge.Press("RAMPART", "lock", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("lock"), Is.True);
        var revision = engine.DispatchRevision;
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        var intent = new DsrNpcActionIntent(7535, source, "Reprisal");
        for (var i = 0; i < 30; i++)
            Assert.That(resolver.TryPrepareRequiredAction(game.World, source, preset!, intent, out _), Is.False);
        Assert.That(engine.DispatchRevision, Is.EqualTo(revision));
        bridge.Advance(1);
        Assert.That(resolver.TryPrepareRequiredAction(game.World, source, preset!, intent, out var plan), Is.True);
        Assert.That(plan!.ActionId, Is.EqualTo(7535));
        resolver.CancelPrepared(source, plan);
    }
}
