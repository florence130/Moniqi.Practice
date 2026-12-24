using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Top;

namespace AnoMech.Tests;

public sealed partial class TopPlayerCombatTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void SecondSolarRayRecognizesOnlyTheHitTanksOwnHolmgang(bool protectedPractice)
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopControlDuty.P5,
            countdown: true, delegatePlayer: false);
        var game = session.Game;
        game.GodMode = protectedPractice;
        var world = game.World;
        var boss = session.Run.Boss!;
        var tank = world.Party.Get(PartyRole.MainTank)!;
        var other = world.Party.Get(PartyRole.OffTank)!;
        tank.AddStatus(TopConstants.StatusId.MagicVulnerabilityUp, 4);
        var ray = TopActions.DynamisRaySecondF;
        EnemyActionContext Snapshot()
        {
            var context = new EnemyActionContext(ray, boss, tank, default, world.Party, 0,
                world.Numbers, world: world) { Hits = [tank] };
            ray.Effects[0].Apply(context, [tank]);
            return context;
        }
        Assert.That(Snapshot().IsKilled(tank), Is.True);
        tank.AddStatus(409, 10, sourceObject: other.GameObjectId);
        Assert.That(Snapshot().IsKilled(tank), Is.True);
        tank.RemoveStatus(409);
        tank.AddStatus(409, 10, sourceObject: tank.GameObjectId);
        var covered = Snapshot();
        Assert.That(covered.IsKilled(tank), Is.False);
        Assert.That(covered.Outcomes.Single().ConfirmedDamage != null, Is.EqualTo(!protectedPractice));
        if (protectedPractice) Assert.That(covered.Outcomes.Single().Damage?.Amount, Is.Zero);
    }
}
