using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Tests.Core.Combat;

namespace AnoMech.Tests;

public sealed class DsrTowerShieldAbsorptionTests
{
    [TestCase(true, 34956u, 9486u, 297u)]
    [TestCase(true, 32854u, 11588u, 297u)]
    [TestCase(true, 32853u, 11589u, 1218u)]
    [TestCase(false, 34956u, 9486u, 1218u)]
    public void TankTowerConsumesTheEarlierBarrierWhenNoOrderWasReviewed(bool selected, uint damage, uint remaining, uint remainingStatus)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 25;
        game.ZoneIn(DsrZone.Instance, SessionMode.Local, _ => { });
        fake.Frame(1f / 60, game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new LocalPartyProvider(), null, 0, 7), _ => { });
        fake.Frame(1f / 60, game.Tick);
        var transport = new OwnedWorldCombatTransport(game.World, Guid.NewGuid(), () => 1, () => true, () => true)
            { JobSync = selected ? CombatJobSync.Level90Item605V1 : CombatJobSync.Standalone };
        SimPartyNpc Member(uint job) => game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(p => p.ClassJob == job);
        CombatActorToken Bind(SimPartyNpc member)
        {
            Assert.That(transport.TryBind(member, out var token), Is.True);
            return token!;
        }
        var target = Member(19);
        var native = fake.BattleCharas.ActorAt(target.Proxy!.Slot)!;
        native.MaxHealth = native.Health = 98277;
        var tank = Bind(target);
        var scholar = Bind(Member(28));
        var warrior = Bind(Member(21));
        var whiteMage = Bind(Member(24));
        CombatResolutionResult Receipt(Guid execution, CombatActorToken source, uint action, uint sequence, uint nominal = 0) =>
            new(execution, "applied", "Confirmed shield grant", nominal, 0, target.Health, target.Health, sequence, true,
                ActionId: action, SourceEntityId: source.EntityId, TargetEntityId: tank.EntityId);

        var succor = transport.PrepareHealerBarrier(scholar, tank, 28, 186, 90, 7243, false, false, out var reason);
        Assert.That(succor, Is.Not.Null, reason);
        Assert.That(transport.CommitHealerBarrier(succor!, Receipt(succor!.Execution, scholar, 186, 1, 7243)).State, Is.EqualTo("registered"));
        Assert.That(target.ConfirmedShieldHp, Is.EqualTo(11588));
        var shake = transport.PrepareDsrShake(warrior, tank, CombatShieldDefinitions.DsrShakeProfile, 90, 15, 30, Guid.NewGuid(), out reason);
        Assert.That(shake, Is.Not.Null, reason);
        Assert.That(transport.CommitPercentBarrier(shake!, Receipt(shake!.Execution, warrior, 7388, 2)).State, Is.EqualTo("registered"));
        var benison = transport.PrepareDsrBenison(whiteMage, tank, CombatDsrHealerSupportRules.Profile90, 90, 18113, 15, Guid.NewGuid(), out reason);
        Assert.That(benison, Is.Not.Null, reason);
        Assert.That(transport.CommitDsrBenison(benison!, Receipt(benison!.Execution, whiteMage, 7432, 3)).State, Is.EqualTo("registered"));
        Assert.That(target.ConfirmedShieldHp, Is.EqualTo(44442));

        var hit = transport.PrepareEncounterShieldAbsorption(target, damage);
        Assert.That(hit, Is.Not.Null);
        Assert.That(hit!.HealthDamage, Is.Zero);
        Assert.That(hit.IsCurrent(), Is.True);
        Assert.That(target.ConfirmedShieldHp, Is.EqualTo(44442));
        var execution = Guid.NewGuid();
        Assert.That(hit.Commit(execution), Is.True);
        hit.Confirm(execution);
        foreach (var (status, owner) in new[] { (297u, Member(28)), (1218u, Member(24)), (1457u, Member(21)) })
            Assert.That(target.FindStatus((ushort)status, owner.GameObjectId), status == remainingStatus ? Is.Not.Null : Is.Null);
        Assert.That(target.ConfirmedShieldHp, Is.EqualTo(remaining));
        Assert.That(transport.TryPrepareShield(tank, remaining, remaining + 1, out var next, out reason), Is.True, reason);
        Assert.That(next!.Preview.RemainingDamage, Is.EqualTo(1));
    }
}
