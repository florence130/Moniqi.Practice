using System.Text.Json;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios.Dsr;
using ActionType = FFXIVClientStructs.FFXIV.Client.Game.ActionType;

namespace AnoMech.Tests;

public sealed class ResurrectionInputTests
{
    [Test]
    public void ProtectionRejectsQueueCommitRetryAndNewInputWithoutLockingMovement()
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

        var player = game.Player!;
        var queue = new ManualActionQueue();
        var availability = JsonSerializer.SerializeToElement(new
        {
            timeTillAvailable = .1f,
            status = new { unavailableReasons = new[] { "blocked by CD, animation lock or caster tax" } }
        });
        var skill = new CombatJobModelAction("CURE", 120, false, 0, 2.5f, 400, availability, ResolvedKey: "CURE");
        var retries = 0;
        PlayerAction Input(ushort sequence) => new(PlayerActionStep.Resolved, ActionType.Action, 120,
            player.GameObjectId.Id, SourceSequence: sequence);
        bool Hold(ushort sequence) => queue.Hold(game.World, Input(sequence), player, player, skill, null, (_, _) => retries++);

        var protection = player.AddStatus(418, 5, sourceObject: player.GameObjectId)!;
        Assert.That(UserActions.ResurrectionInputLocked, Is.False, "An unowned status must not block input.");
        Assert.That(Hold(1), Is.True);
        Assert.That(queue.TryCommit(Input(1)), Is.True);
        Assert.That(Hold(2), Is.True);
        player.ResurrectionProtection = protection;
        Assert.That(UserActions.ResurrectionInputLocked, Is.True);
        Assert.That(player.MovementLocked, Is.False);
        Assert.That(queue.TryCommit(Input(2)), Is.False);
        Assert.That(Hold(3), Is.False);
        game.Events.Tick(.2f);
        Assert.That(queue.HasPending, Is.False);
        Assert.That(retries, Is.Zero);
        protection.Tick(5);
        Assert.That(UserActions.ResurrectionInputLocked, Is.False);
        Assert.That(Hold(4), Is.True);
        Assert.That(queue.TryCommit(Input(4)), Is.True);
        game.Events.Tick(.2f);
        Assert.That(retries, Is.EqualTo(1));
    }
}
