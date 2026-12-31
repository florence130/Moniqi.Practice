using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class ConfirmedEnemyDamageTests
{
    private sealed class Hit(SimWorld world, SimCharacter recipient, uint amount) : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext context, IReadOnlyList<SimCharacter> hits)
            => context.TakeConfirmedHealth(world, recipient, amount, DamageKind.Magic);
    }

    [TestCase("complete")] [TestCase("zero-receipt")] [TestCase("new-context")]
    [TestCase("new-life")] [TestCase("source-died")] [TestCase("pierces-shields")]
    public void ExactShieldSpendingAndDelayedHpRequireTheOriginalReleasedHit(string operation)
    {
        var fake = FakeGame.Install(); using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        void Step(float seconds) { for (var left = seconds; left > .0001f; left -= .01f) fake.Frame(MathF.Min(.01f, left), game.Tick); }
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Step(.05f);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new LocalPartyProvider(), null, 0, 7)); Step(.05f);
        foreach (var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>()) bot.AiEnabled = false;
        var recipient = game.World.Party.AllMembers().OfType<SimPartyNpc>().First();
        var native = fake.BattleCharas.ActorAt(recipient.Proxy!.Slot)!;
        native.Health = native.MaxHealth = 100000;
        var caster = game.World.SpawnEnemy(new EnemySpawnConfig(11810))!;
        var transport = new OwnedWorldCombatTransport(game.World, Guid.NewGuid(), () => 1, () => true, () => true);
        game.World.PrepareEnemyDamageAbsorption = transport.PrepareEncounterShieldAbsorption;
        transport.TryBind(recipient, out var token);
        Assert.That(transport.RegisterExactShield(token!, token!, 1457, 20000, 30, "Controlled exact shield fixture", out var why), Is.True, why);
        var confirmations = new List<EnemyDamageConfirmation>();
        game.World.EnemyDamageConfirmed += rows => confirmations.AddRange(rows);
        ((FakeBattleChara)caster.Proxy!).ActionEffectReceiptOverride = e => e.ActionId == 25368 && operation == "zero-receipt" ? 0u : null;
        caster.Cast(new EnemyAction(25368)
        {
            PiercesShields = operation == "pierces-shields",
            Area = new() { AdjustTargets = (_, _) => [recipient] },
            Effects = [new Hit(game.World, recipient, 50000)],
            Timing = new() { DamageDelay = .43f },
            CaptureActorState = true
        });
        Step(.1f);
        Assert.That(recipient.Health, Is.EqualTo(100000), "HP must wait for the hit's application delay.");
        Assert.That(recipient.ActiveStatuses.Any(s => s.StatusId == 1457), Is.EqualTo(operation is "zero-receipt" or "pierces-shields"));
        if (operation == "new-context") game.World.SetDamageContext("replacement");
        if (operation == "new-life") { recipient.ApplyDamage(recipient.Health, 7); recipient.ClearRunState(); }
        if (operation == "source-died") caster.Defeat();
        Step(.5f);
        var pierces = operation == "pierces-shields";
        Assert.That(recipient.Health, Is.EqualTo(pierces ? 50000 : operation is "complete" or "source-died" ? 70000 : 100000));
        if (operation == "complete" || pierces)
        {
            Assert.That(confirmations, Has.Count.EqualTo(1));
            Assert.That(confirmations[0].GlobalSequence, Is.GreaterThan(0));
            Assert.That(confirmations[0].ShieldAbsorbed, Is.EqualTo(pierces ? 0 : 20000));
            Assert.That(confirmations[0].HealthBefore - confirmations[0].HealthAfter, Is.EqualTo(pierces ? 50000 : 30000));
            Assert.That(recipient.ActiveStatuses.Any(s => s.StatusId == 1457), Is.EqualTo(pierces));
        }
        else Assert.That(confirmations, Is.Empty);
    }
}
