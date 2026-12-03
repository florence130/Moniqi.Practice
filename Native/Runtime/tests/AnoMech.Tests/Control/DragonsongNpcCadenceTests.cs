using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    private sealed class CadenceResolver(DragonsongSourcePlannedActionsTests fixture, params string[] actions) : IDsrNpcCombatResolver
    {
        public bool OwnsRequiredActions => true;
        public readonly List<(float Time, string Key, DsrNpcCastPlan Plan)> Began = [];
        public int Completed;

        public bool TryPrepare(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset,
            out DsrNpcCastPlan? plan)
        {
            plan = null;
            if (Began.Count >= actions.Length) return false;
            var action = fixture.bridge.Actions().Single(a => a.Key == actions[Began.Count]);
            if (!action.Ready) return false;
            return fixture.runtime.BuildModelPlan(source, target, fixture.bridge, action, false, out plan);
        }

        public bool BeginPrepared(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, DsrNpcCastPlan plan)
        {
            var accepted = (bool)typeof(ClientCombatRuntime).GetMethod("BeginModel", Private)!
                .Invoke(fixture.runtime, [source, plan])!;
            if (accepted) Began.Add((world.Events.Elapsed, actions[Began.Count], plan));
            return accepted;
        }

        public bool ResolvePrepared(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset,
            Guid executionId, DsrNpcCastPlan plan)
        {
            var resolved = (bool)typeof(ClientCombatRuntime).GetMethod("ResolveModel", Private)!
                .Invoke(fixture.runtime, [source, target, plan])!;
            if (resolved) Completed++;
            return resolved;
        }

        public bool Resolve(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId)
            => throw new InvalidOperationException("Source cadence must use its exact prepared action.");

        public void CancelPrepared(SimPartyNpc source, DsrNpcCastPlan plan) => fixture.runtime.CancelPrepared(source, plan);
    }

    [TestCase("WAR", "HEAVY_SWING", "UPHEAVAL")]
    [TestCase("WHM", "GLARE_III", "ASSIZE")]
    public void AnAvailableAbilityCanWeaveBeforeThePreviousGcdRecovers(string job, string gcd, string ability)
    {
        Start(job);
        var cadence = new CadenceResolver(this, gcd, ability);
        combat = new DragonsongPartyCombat(cadence);
        combat.Update(game.World);
        Assert.That(cadence.Began.Count, Is.EqualTo(1));
        var first = cadence.Began[0];
        Step(first.Plan.CastSeconds + .8);
        if (cadence.Began.Count == 1)
            Assert.That(bridge.Actions().Single(a => a.Key == ability).Ready, Is.True,
                "This fixture must establish actual embedded-source availability inside the GCD.");
        Assert.That(cadence.Began.Select(a => a.Key), Is.EqualTo(new[] { gcd, ability }));
        Assert.That(cadence.Began[1].Time - first.Time, Is.LessThan(first.Plan.RecastSeconds));
        Assert.That(bridge.Actions().Single(a => a.Key == gcd).Ready, Is.False);
        Step(1);
        Assert.That(cadence.Completed, Is.EqualTo(2));
        foreach (var action in cadence.Began)
        {
            var responses = fake.BattleCharas.ActionEffects.Where(e => e.Source == source.EntityId && e.Effect.ActionId == action.Plan.ActionId).ToArray();
            var damageType = ActionEffectEntry.Damage(1, 5).Type;
            Assert.That(responses.SelectMany(e => e.Effect.Targets ?? [])
                .Count(t => t.Id == boss.GameObjectId && t.Effects?.Any(e => e.Type == damageType) == true), Is.EqualTo(1));
            if (action.Key != "ASSIZE") continue;
            var healingType = ActionEffectEntry.Healing(1).Type;
            foreach (var friend in game.World.Party.AllMembers())
                Assert.That(responses.SelectMany(e => e.Effect.Targets ?? [])
                    .Count(t => t.Id == friend.GameObjectId && t.Effects?.Any(e => e.Type == healingType) == true), Is.EqualTo(1));
        }
        TestContext.Progress.WriteLine(string.Join("; ", cadence.Began.Select(a => $"{a.Key}@{a.Time:F3}")));
    }

    [TestCase("WAR", "UPHEAVAL", "HEAVY_SWING")]
    [TestCase("WHM", "ASSIZE", "GLARE_III")]
    public void ActualSourceAnimationLockPreventsAnImmediateGcdAfterAnAbility(string job, string ability, string gcd)
    {
        Start(job);
        var cadence = new CadenceResolver(this, ability, gcd);
        combat = new DragonsongPartyCombat(cadence);
        combat.Update(game.World);
        Assert.That(cadence.Began.Count, Is.EqualTo(1));
        Step(.2);
        Assert.That(cadence.Began.Count, Is.EqualTo(1));
        Assert.That(bridge.Actions().Single(a => a.Key == gcd).Ready, Is.False);
        Step(.6);
        Assert.That(cadence.Began.Select(a => a.Key), Is.EqualTo(new[] { ability, gcd }));
        Step(2);
        Assert.That(cadence.Completed, Is.EqualTo(2));
    }

    [TestCase("WAR", "HEAVY_SWING", "MAIM")]
    [TestCase("WHM", "GLARE_III", "DIA")]
    public void ActualSourceCooldownStillPreventsAnEarlySecondGcd(string job, string firstGcd, string secondGcd)
    {
        Start(job);
        var cadence = new CadenceResolver(this, firstGcd, secondGcd);
        combat = new DragonsongPartyCombat(cadence);
        combat.Update(game.World);
        Assert.That(cadence.Began.Count, Is.EqualTo(1));
        Step(2);
        Assert.That(cadence.Began.Count, Is.EqualTo(1));
        Assert.That(bridge.Actions().Single(a => a.Key == secondGcd).Ready, Is.False);
        Step(1);
        Assert.That(cadence.Began.Select(a => a.Key), Is.EqualTo(new[] { firstGcd, secondGcd }));
        Assert.That(cadence.Began[1].Time - cadence.Began[0].Time, Is.GreaterThanOrEqualTo(2.2f));
    }
}
