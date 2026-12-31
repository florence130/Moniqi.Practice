using System.Text.Json;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Dsr;
using ActionType = FFXIVClientStructs.FFXIV.Client.Game.ActionType;

namespace AnoMech.Tests;

public sealed class ManualActionQueueTests
{
    [TestCase(.005f, 9, 1)]
    [TestCase(.026f, 9, 0)]
    [TestCase(.300f, 0, 1)]
    public void CommittedInputUsesOriginalUnlockBudgetAcrossFrames(float frame, int residualLocks, int expectedReleases)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local);
        fake.Frame(.1f, game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new LocalPartyProvider(), null, 0, 7));
        fake.Frame(.1f, game.Tick);
        var actor = game.Player!;
        var input = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 120, actor.GameObjectId.Id, SourceSequence: 17);
        var queue = new ManualActionQueue();
        var availability = JsonSerializer.SerializeToElement(new
        {
            timeTillAvailable = .004f,
            status = new { unavailableReasons = new[] { "blocked by CD, animation lock or caster tax" } }
        });
        var skill = new CombatJobModelAction("CURE", 120, false, 0, 2.5f, 400, availability, ResolvedKey: "CURE");
        int wakes = 0, releases = 0;
        var queuedAt = game.Events.CombatElapsed;
        var deadline = queuedAt + .004 + .15;
        void Resume(ManualActionQueue.Retry next, PlayerAction? release)
        {
            Assert.That(release, Is.EqualTo(input));
            Assert.That(next.Deadline, Is.EqualTo(deadline).Within(.000001));
            Assert.That(next.QueuedAt, Is.EqualTo(queuedAt));
            Assert.That(next.InitialDelay, Is.EqualTo(.004f));
            if (++wakes > residualLocks) { releases++; return; }
            if (queue.Hold(game.World, input, actor, actor, skill, next, Resume))
                Assert.That(queue.TryCommit(input), Is.True);
        }
        Assert.That(queue.Hold(game.World, input, actor, actor, skill, null, Resume), Is.True);
        Assert.That(queue.TryCommit(input), Is.True);
        Assert.That(queue.TryCommit(input), Is.True);
        for (int i = 0; i < 12; i++) game.Events.Tick(frame);
        Assert.That(queue.HasPending, Is.False);
        Assert.That(releases, Is.EqualTo(expectedReleases));
        Assert.That(wakes, Is.EqualTo(expectedReleases == 0 ? 6 : residualLocks + 1));
    }
}
