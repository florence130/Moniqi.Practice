using System;
using System.Collections.Generic;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public sealed class EnemyActionExecutionIdentityTests
{
    private sealed class EmptyScenario : IScenario
    {
        public string Name => "Action identity fixture";
        public IPhase Phase => DragonsongZone.Nidhogg;
        public bool SupportsSolo => true;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        public void Run(SimWorld world, int? selectedAi) => world.Events.Add(100, () => { });
    }

    private sealed class Listener : IWorldEventListener
    {
        public readonly List<ActionResolved> Resolved = [];
        public readonly List<ActionReleased> Released = [];
        public readonly List<DamageApplied> Damage = [];
        public void OnActionResolved(ActionResolved resolved) => Resolved.Add(resolved);
        public void OnActionReleased(ActionReleased released) => Released.Add(released);
        public void OnDamageApplied(DamageApplied damage) => Damage.Add(damage);
    }

    private sealed class Mark : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext context, IReadOnlyList<SimCharacter> hits)
        {
            foreach (var hit in hits) context.MarkHit(hit);
        }
    }

    private sealed class Damage : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext context, IReadOnlyList<SimCharacter> hits)
        {
            foreach (var hit in hits)
            {
                context.TakeHealth(hit, 123, DamageKind.Magic);
                context.ShowDamage(hit, 123, DamageKind.Magic);
            }
        }
    }

    private sealed class Fixture : IDisposable
    {
        public readonly FakeGame Fake = FakeGame.Install();
        public readonly Game Game = new() { GodMode = true };
        public readonly Listener Events = new();
        public readonly SimEnemy Source;
        public SimCharacter Target => Game.World.Party.Get(PartyRole.OffTank)!;
        public Fixture()
        {
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            var scenario = new EmptyScenario();
            Game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
            Game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 2026));
            Step(.1f);
            Game.World.SimEvents.Listener = Events;
            Source = Game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.NidhoggDrake, Level: 90))!;
            Step(.05f);
        }
        public void Step(float seconds)
        {
            for (var left = seconds; left > .0001f; left -= 1f / 60)
                Fake.Frame(MathF.Min(left, 1f / 60), Game.Tick);
        }
        public void Dispose() => Game.Dispose();
    }

    private static EnemyAction Action(float bar) => new(26378)
    {
        Cast = new() { CastSecondsOverride = bar },
        Area = new() { CastTypeOverride = CastType.SingleTarget },
        Effects = [new Mark()],
    };

    [Test]
    public void OlderSameActionResolveRetainsItsIdentityAfterAReplacementBegins()
    {
        using var fixture = new Fixture();
        fixture.Source.Cast(Action(.2f), fixture.Target);
        var first = fixture.Source.Casting.ActionExecutionId;
        fixture.Step(.05f);
        fixture.Source.Cast(Action(.4f), fixture.Target);
        var second = fixture.Source.Casting.ActionExecutionId;
        Assert.That(first, Is.Not.Null);
        Assert.That(second, Is.Not.EqualTo(first));
        fixture.Step(.25f);
        Assert.That(fixture.Events.Resolved, Has.Count.EqualTo(1));
        Assert.That(fixture.Events.Resolved[0].ExecutionId, Is.EqualTo(first));
        Assert.That(fixture.Source.Casting.ActionExecutionId, Is.EqualTo(second));
        fixture.Step(.3f);
        Assert.That(fixture.Events.Resolved, Has.Count.EqualTo(2));
        Assert.That(fixture.Events.Resolved[1].ExecutionId, Is.EqualTo(second));
    }

    [Test]
    public void InstantActionReplacesExecutionEvenWithoutANewNativeBar()
    {
        using var fixture = new Fixture();
        fixture.Source.Cast(Action(0), fixture.Target);
        var first = fixture.Source.Casting.ActionExecutionId;
        var nativeBar = fixture.Source.Casting.Revision;
        fixture.Source.Cast(Action(0), fixture.Target);
        var second = fixture.Source.Casting.ActionExecutionId;
        Assert.That(first, Is.Not.Null);
        Assert.That(second, Is.Not.EqualTo(first));
        Assert.That(fixture.Source.Casting.Revision, Is.EqualTo(nativeBar));
        fixture.Step(.02f);
        Assert.That(fixture.Events.Resolved.ConvertAll(e => e.ExecutionId), Is.EqualTo(new[] { first, second }));
    }

    [Test]
    public void CancellationInvalidatesTheExposedExecutionAndSuppressesItsResolve()
    {
        using var fixture = new Fixture();
        fixture.Source.Cast(Action(.4f), fixture.Target);
        fixture.Step(.1f);
        fixture.Source.CancelCast(CastCancelReason.Interrupted);
        Assert.That(fixture.Source.Casting.ActionExecutionId, Is.Null);
        fixture.Step(1);
        Assert.That(fixture.Events.Resolved, Is.Empty);
    }

    [Test]
    public void InlineReleaseExposesTheSameExecutionAsItsResolveEvent()
    {
        using var fixture = new Fixture();
        fixture.Game.GodMode = false;
        var before = fixture.Target.Health;
        var action = Action(.4f) with { Effects = [new Damage()], Timing = new() { DamageDelay = 0 } };
        Assert.That(fixture.Source.TryResolveAndReleaseNow(action, fixture.Target), Is.True);
        var execution = fixture.Source.Casting.ActionExecutionId;
        fixture.Step(.02f);
        Assert.That(execution, Is.Not.Null);
        Assert.That(fixture.Events.Resolved, Has.Count.EqualTo(1));
        Assert.That(fixture.Events.Resolved[0].ExecutionId, Is.EqualTo(execution));
        Assert.That(fixture.Target.Health, Is.EqualTo(before - 123));
        Assert.That(fixture.Events.Damage, Has.Count.EqualTo(1));
        Assert.That(fixture.Events.Damage[0].ExecutionId, Is.EqualTo(execution));
        Assert.That(fixture.Events.Released, Has.Count.EqualTo(1));
        Assert.That(fixture.Events.Released[0].ExecutionId, Is.EqualTo(execution));
        Assert.That(fixture.Events.Released[0].Sequence, Is.GreaterThan(0));
    }

    [Test]
    public void SnapshotAndNativeReleaseAreSeparateEventsWithOneExecution()
    {
        using var fixture = new Fixture();
        fixture.Source.Cast(Action(.2f), fixture.Target);
        fixture.Step(.25f);
        Assert.That(fixture.Events.Resolved, Has.Count.EqualTo(1));
        Assert.That(fixture.Events.Released, Is.Empty);
        fixture.Step(.3f);
        Assert.That(fixture.Events.Released, Has.Count.EqualTo(1));
        Assert.That(fixture.Events.Released[0].ExecutionId, Is.EqualTo(fixture.Events.Resolved[0].ExecutionId));
        Assert.That(fixture.Events.Released[0].WorldTime, Is.GreaterThan(fixture.Game.Events.Elapsed - .1f));
    }

    [Test]
    public void CancellationAfterSnapshotCannotPublishANativeRelease()
    {
        using var fixture = new Fixture();
        fixture.Source.Cast(Action(.2f), fixture.Target);
        fixture.Step(.25f);
        Assert.That(fixture.Events.Resolved, Has.Count.EqualTo(1));
        fixture.Source.CancelCast(CastCancelReason.Interrupted);
        fixture.Step(.5f);
        Assert.That(fixture.Events.Released, Is.Empty);
    }

    [TestCase(false)][TestCase(true)]
    public void ZeroOrThrowingNativeReceiptCannotPublishASuccessfulRelease(bool throws)
    {
        using var fixture = new Fixture();
        fixture.Fake.BattleCharas.Find(fixture.Source.EntityId)!.ActionEffectReceipt = (_, _) =>
            throws ? throw new InvalidOperationException("Explicit uncertain native release") : 0u;
        fixture.Source.Cast(Action(.2f), fixture.Target);
        fixture.Step(.8f);
        Assert.That(fixture.Events.Resolved, Has.Count.EqualTo(1));
        Assert.That(fixture.Events.Released, Is.Empty);
    }

    [TestCase(EnemyActionResponseDisposition.Owned)][TestCase(EnemyActionResponseDisposition.Uncertain)]
    public void ExternalOwnershipDoesNotFabricateTheDefaultNativeReceipt(EnemyActionResponseDisposition disposition)
    {
        using var fixture = new Fixture();
        var action = Action(0) with { PrepareExternalResponse = context => context.RegisterExternalResponse(() => disposition) };
        Assert.That(fixture.Source.TryResolveAndReleaseNow(action, fixture.Target), Is.True);
        fixture.Step(.02f);
        Assert.That(fixture.Events.Released, Is.Empty);
    }
}
