using System.Text.Json;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Dsr;
using ActionType = FFXIVClientStructs.FFXIV.Client.Game.ActionType;

namespace AnoMech.Tests;

public sealed class ManualQueueBoundaryTests
{
    [TestCase(.05f, 1)]
    [TestCase(.050001f, 0)]
    public void RetryUsesSchedulerPrecisionAtOriginalDeadline(float remaining, int expectedReleases)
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
        game.Events.Advance(1f - game.Events.Elapsed);
        Assert.That(game.Events.Elapsed, Is.EqualTo(1f));
        static CombatJobModelAction Locked(float seconds) => new("CURE", 120, false, 0, 2.5f, 400,
            JsonSerializer.SerializeToElement(new
            {
                timeTillAvailable = seconds,
                status = new { unavailableReasons = new[] { "blocked by CD, animation lock or caster tax" } }
            }), ResolvedKey: "CURE");

        ManualActionQueue.Retry? first = null;
        Assert.That(queue.Hold(game.World, input, actor, actor, Locked(.1f), null,
            (next, release) => { if (release == input) first = next; }), Is.True);
        Assert.That(queue.TryCommit(input), Is.True);
        game.Events.Tick(.2f);
        Assert.That(first, Is.Not.Null);

        var releases = 0;
        double? deadline = null;
        var held = queue.Hold(game.World, input, actor, actor, Locked(remaining), first, (next, release) =>
        {
            Assert.That(next.QueuedAt, Is.EqualTo(first?.QueuedAt));
            Assert.That(next.InitialDelay, Is.EqualTo(.1f));
            deadline = next.Deadline;
            if (release == input) releases++;
        });
        Assert.That(held, Is.EqualTo(expectedReleases == 1));
        Assert.That(queue.TryCommit(input), Is.EqualTo(held));
        Assert.That(queue.TryCommit(input), Is.EqualTo(held));
        game.Events.Tick(.05f);
        Assert.That(releases, Is.EqualTo(expectedReleases));
        Assert.That(queue.HasPending, Is.False);
        if (held) Assert.That(deadline, Is.EqualTo(first?.Deadline));
    }
}
