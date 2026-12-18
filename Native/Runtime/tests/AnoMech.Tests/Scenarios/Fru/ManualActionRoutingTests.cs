using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Training;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class ManualActionRoutingTests
{
    private static void InTraining(byte job, Action<FakeGame, Game, SimEnemy> check)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = job;
        fake.BattleCharas.Player.Level = 100;
        fake.BattleCharas.Player.MaxHealth = fake.BattleCharas.Player.Health = 150000;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(TrainingZone.Instance, SessionMode.Local);
        fake.Frame(.05f, game.Tick);
        var arena = new Training100Scenario(1, false);
        game.StartScenario(new RunScenarioParams(arena, new LocalPartyProvider { Solo = true }, null, 0, 7));
        Advance(fake, game, 10);
        var dummy = arena.DamageTargets.Single();
        game.Player!.SetPosition(dummy.Position);
        check(fake, game, dummy);
    }

    private static void Advance(FakeGame fake, Game game, int frames)
    {
        for (int i = 0; i < frames; i++) fake.Frame(.05f, game.Tick);
    }

    private static void Submit(Game game, SimEnemy dummy, uint action, ushort sequence)
    {
        var driver = game.PartyCombat!;
        // Preserve the selected enemy on both halves of the original manual request.
        var input = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, action, dummy.GameObjectId.Id,
            SourceSequence: sequence);
        Assert.That(driver.OwnsPlayerAction(input), Is.True, $"Shared model must own action {action}");
        driver.AcceptPlayer(input);
        Assert.That(driver.ReleasePlayer(input), Is.EqualTo(PlayerActionResponseDisposition.Owned),
            $"Manual response for action {action}, sequence {sequence}");
    }

    [TestCase((byte)31, 2876u, 851)]
    [TestCase((byte)31, 7548u, 1209)]
    [TestCase((byte)31, 7414u, 3864)]
    [TestCase((byte)22, 7548u, 1209)]
    public void EnemySelectedSelfActionGrantsOnlyThePlayer(byte job, uint action, int status) =>
        InTraining(job, (fake, game, dummy) =>
        {
            var player = game.Player!;
            var model = game.PartyCombat!.Model(player)!;
            if (action == 7414)
            {
                // Barrel Stabilizer requires combat. Let the opening shot actually land.
                Submit(game, dummy, 7411, 1);
                Advance(fake, game, 30);
                Assert.That(dummy.Health, Is.LessThan(dummy.MaxHealth));
            }
            Assert.That(player.FindStatus((ushort)status, player.GameObjectId), Is.Null);
            Submit(game, dummy, action, 2);
            Advance(fake, game, 30);
            Assert.That(model.Faulted, Is.False, model.Failure);

            void AssertSelfGrant(ushort id)
            {
                var grants = model.ConfirmedGrants().Where(g => g.ActionId == action && g.StatusId == id).ToArray();
                Assert.That(grants, Has.Length.EqualTo(1), $"Shared grant {action} -> {id}");
                Assert.That(grants[0].Recipients.Single().EntityId, Is.EqualTo(player.EntityId));
                Assert.That(player.FindStatus(id, player.GameObjectId), Is.Not.Null);
                Assert.That(dummy.FindStatus(id, player.GameObjectId), Is.Null);
                var native = ((ICombatStatusReadback)player.Proxy!).ReadCombatStatuses()!;
                Assert.That(native.Count(s => s.StatusId == id && s.SourceEntityId == player.EntityId && s.RemainingTime > 0), Is.EqualTo(1));
            }

            AssertSelfGrant((ushort)status);
            if (action == 7414) AssertSelfGrant(3866);
            if (action == 7548) Assert.That(player.HasConfirmedKnockbackImmunity, Is.True);
        });

    [Test]
    public void AirAnchorQueuedNearEndOfFirstGcdIsOwnedAndFiresOnce() =>
        InTraining(31, (fake, game, dummy) =>
        {
            var player = game.Player!;
            var driver = game.PartyCombat!;
            var model = driver.Model(player)!;
            var hits = new List<CombatResolutionResult>();
            driver.ObserveSettlement = hits.Add;
            int Hits(uint action) => hits.Count(h => h.ActionId == action && h.SourceEntityId == player.EntityId &&
                h.TargetEntityId == dummy.EntityId && h.State == "applied" && h.HealthAfter < h.HealthBefore);
            double Remaining() => CombatJobActionPolicy.GcdRemaining(model);

            Submit(game, dummy, 7411, 1);
            Assert.That(Remaining(), Is.GreaterThan(1));
            for (int frame = 0; frame < 60 && Remaining() > .151; frame++) fake.Frame(.05f, game.Tick);
            Assert.That(Remaining(), Is.InRange(.049, .151), "Submit about 100 ms before the first GCD expires");
            Assert.That(Hits(7411), Is.EqualTo(1));
            Assert.That(model.Actions(16500).Any(a => a.Ready), Is.False);
            Submit(game, dummy, 16500, 2);
            Assert.That(Remaining(), Is.InRange(.001, .151), "Queue acceptance must not restart the GCD early");
            Assert.That(model.Resource("BATTERY_GAUGE"), Is.Zero);

            // Advance the world only. No second press or release should be necessary.
            Advance(fake, game, 10);
            Assert.That(Remaining(), Is.GreaterThan(1), "The queued weaponskill started its own GCD");
            Assert.That(model.Resource("BATTERY_GAUGE"), Is.EqualTo(20));
            Advance(fake, game, 70);
            Assert.That(model.Faulted, Is.False, model.Failure);
            Assert.That(Hits(16500), Is.EqualTo(1));
            Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Source == player.EntityId && e.Effect.ActionId == 16500), Is.EqualTo(1));
        });
}
