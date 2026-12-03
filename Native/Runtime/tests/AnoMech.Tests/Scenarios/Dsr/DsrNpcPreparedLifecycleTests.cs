using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class DsrNpcPreparedLifecycleTests
{
    private sealed class LifecycleResolver : IDsrNpcCombatResolver
    {
        public readonly NpcOrdinaryState State = new();
        public readonly List<(DsrNpcCastPlan Plan, float At)> Started = new();
        public readonly List<DsrNpcCastPlan> Released = new();
        public readonly List<DsrNpcCastPlan> Canceled = new();
        public int PrepareCalls;
        public int LegacyResolveCalls;
        public int FailuresRemaining;
        public bool ThrowOnFailure;
        public float? CastOverride;

        public bool TryPrepare(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, out DsrNpcCastPlan? plan)
        {
            PrepareCalls++;
            var numeric = State.Prepare(preset, 10000, world.Events.Elapsed, true);
            plan = numeric.Supported ? new(CastOverride ?? numeric.CastMilliseconds / 1000f,
                numeric.RecastMilliseconds / 1000f, (uint)numeric.ManaCost, 100, numeric.ActionId, numeric) : null;
            return plan != null;
        }

        public bool BeginPrepared(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, DsrNpcCastPlan plan)
        {
            if (plan.NumericPlan == null || !State.MarkStarted(plan.NumericPlan)) return false;
            Started.Add((plan, world.Events.Elapsed));
            return true;
        }

        public void CancelPrepared(SimPartyNpc source, DsrNpcCastPlan plan)
        {
            Canceled.Add(plan);
            if (plan.NumericPlan != null) State.CancelStarted(plan.NumericPlan);
        }

        public bool Resolve(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId)
        {
            LegacyResolveCalls++;
            throw new InvalidOperationException("A frozen action must not be reselected at release.");
        }

        public bool ResolvePrepared(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId, DsrNpcCastPlan plan)
        {
            Released.Add(plan);
            if (FailuresRemaining-- > 0)
            {
                if (ThrowOnFailure) throw new InvalidOperationException("Explicit failed-resolution fixture.");
                return false;
            }
            if (plan.NumericPlan == null || !State.Commit(plan.NumericPlan, world.Events.Elapsed)) return false;
            source.Casting.NativeActionEffect(plan.ActionId, .6f, (ushort)plan.ActionId, 0, ActionType.Action, 0,
                animationTargetId: target.GameObjectId, targets: [new(target.GameObjectId,
                    [ActionEffectEntry.Damage(100, 1), ActionEffectEntry.ActionMarker(plan.ActionId)])]);
            target.ApplyDamage(100, plan.ActionId);
            return true;
        }
    }

    private sealed class Fixture : IDisposable
    {
        public readonly FakeGame Fake = FakeGame.Install();
        public readonly Game Game = new();
        public readonly DsrScenario Scenario;
        public readonly SimPartyNpc Source;
        public readonly Dictionary<string, SimEnemy> Actors;
        public readonly LifecycleResolver Resolver = new();
        public readonly DsrNpcCombat Combat;
        public SimWorld World => Game.World;
        public Fixture(int slot)
        {
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Fake.BattleCharas.Player.ClassJob = 24;
            Game.ZoneIn(DsrZone.Instance, SessionMode.Local, _ => { });
            Fake.Frame(1f / 60f, Game.Tick);
            Scenario = new(DsrStart.P1Knights);
            Game.StartScenario(new(Scenario, new LocalPartyProvider(), null, 0, 7), _ => { });
            Fake.Frame(1f / 60f, Game.Tick);
            foreach (var member in World.Party.ActiveMembers().OfType<SimPartyNpc>()) member.AiEnabled = false;
            Source = (SimPartyNpc)World.Party.Get(slot)!;
            Source.AiEnabled = true;
            Fake.BattleCharas.ActorAt(Source.Proxy!.Slot)!.Mana = 10000;
            Fake.BattleCharas.ActorAt(Source.Proxy.Slot)!.MaxMana = 10000;
            Actors = Scenario.Encounter.Actors.ToDictionary(actor => actor.Key,
                actor => World.Children.OfType<SimEnemy>().Single(native => native.BNpcBaseId == actor.OID));
            Combat = new(Resolver);
        }
        public void Update() => Combat.Update(Scenario.Encounter, World, Actors);
        public void Elapse(float seconds)
        {
            Source.Casting.Tick(seconds);
            World.Events.Tick(seconds);
            Fake.BattleCharas.Tick(seconds);
        }
        public void Dispose() => Game.Dispose();
    }

    [Test]
    public void ReleaseUsesFrozenComboActionEvenAfterOldContinuationTimerExpires()
    {
        using var f = new Fixture(1);
        f.Update();
        Assert.That(f.Resolver.Started.Single().Plan.ActionId, Is.EqualTo(9));
        f.Elapse(.31f);
        f.Elapse(2.2f);
        f.Update();
        var frozen = f.Resolver.Started.Last().Plan;
        Assert.That(frozen.ActionId, Is.EqualTo(15));
        Assert.That(frozen.NumericPlan!.ActiveComboActionId, Is.EqualTo(9));
        var prepares = f.Resolver.PrepareCalls;
        f.Elapse(31);
        Assert.That(f.Resolver.Released.Last(), Is.SameAs(frozen));
        Assert.That(f.Resolver.PrepareCalls, Is.EqualTo(prepares));
        Assert.That(f.Resolver.LegacyResolveCalls, Is.Zero);
        Assert.That(f.Resolver.State.Revision, Is.EqualTo(2));
    }

    [TestCase(960, false)] [TestCase(960, true)]
    [TestCase(3480, false)] [TestCase(3480, true)]
    public void ElementWindowCancelsUnreleasedActionsAndResumesAfterCleanse(int status, bool updateBeforeRelease)
    {
        using var f = new Fixture(6);
        f.Update();
        var pending = f.Resolver.Started.Single().Plan;
        var prepares = f.Resolver.PrepareCalls;
        f.Scenario.Encounter.ObserveStatus(6, status, 1, 30);
        if (updateBeforeRelease) f.Update();
        f.Elapse(.31f); f.Update();
        Assert.That(f.Resolver.Canceled.Single(), Is.SameAs(pending));
        Assert.That(f.Resolver.Released, Is.Empty);
        Assert.That(f.Resolver.PrepareCalls, Is.EqualTo(prepares));
        Assert.That(f.Resolver.State.Revision, Is.Zero);
        f.Scenario.Encounter.ObserveStatus(6, status, 0, 0);
        f.Elapse(3); f.Update();
        Assert.That(f.Resolver.Started, Has.Count.EqualTo(2));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void FailedOrThrowingReleaseReleasesManagedBardReservationWithoutFallbackPacket(bool throws)
    {
        using var f = new Fixture(6);
        f.Resolver.FailuresRemaining = 1;
        f.Resolver.ThrowOnFailure = throws;
        f.Update();
        var failed = f.Resolver.Started.Single().Plan;
        f.Elapse(.31f);
        Assert.That(f.Resolver.Canceled, Has.Count.EqualTo(1));
        Assert.That(f.Resolver.Canceled[0], Is.SameAs(failed));
        Assert.That(f.Resolver.State.Revision, Is.Zero);
        Assert.That(f.Fake.BattleCharas.Timeline.Rows.Count(row => row["kind"] == "ability" && row["id"] == "16495"), Is.Zero);
        f.Elapse(.31f);
        f.Update();
        Assert.That(f.Resolver.Started, Has.Count.EqualTo(2));
        Assert.That(f.Resolver.Started.Last().Plan.ActionId, Is.EqualTo(110));
        f.Elapse(.31f);
        Assert.That(f.Resolver.State.Revision, Is.EqualTo(1));
        Assert.That(f.Resolver.LegacyResolveCalls, Is.Zero);
    }

    [Test]
    public void OldInstantReleaseCallbackCannotRemoveNewPendingActionAfterCancellation()
    {
        using var f = new Fixture(0);
        f.Update();
        var old = f.Resolver.Started.Single().Plan;
        f.World.Events.Advance(3);
        f.Source.AiEnabled = false;
        f.Update();
        Assert.That(f.Resolver.Canceled.Single(), Is.SameAs(old));
        Assert.That(f.Resolver.State.Revision, Is.Zero);
        f.Source.AiEnabled = true;
        f.Update();
        var current = f.Resolver.Started.Last().Plan;
        Assert.That(current, Is.Not.SameAs(old));
        f.Elapse(0);
        Assert.That(f.Resolver.Released, Is.Empty);
        f.Update();
        Assert.That(f.Resolver.Started, Has.Count.EqualTo(2));
        f.Elapse(.31f);
        Assert.That(f.Resolver.Released.Single(), Is.SameAs(current));
        Assert.That(f.Resolver.State.Revision, Is.EqualTo(1));
    }

    [Test]
    public void LateCancellationOfOldBardPlanDoesNotClearTheNewReservation()
    {
        using var f = new Fixture(6);
        f.Update();
        var old = f.Resolver.Started.Single().Plan;
        f.World.Events.Advance(.61f);
        f.Source.AiEnabled = false;
        f.Update();
        f.Source.AiEnabled = true;
        f.Update();
        var current = f.Resolver.Started.Last().Plan;
        Assert.That(current.ActionId, Is.EqualTo(110));
        f.Resolver.CancelPrepared(f.Source, old);
        f.Elapse(0);
        Assert.That(f.Resolver.Released, Is.Empty);
        f.Elapse(.31f);
        Assert.That(f.Resolver.Released.Single(), Is.SameAs(current));
        Assert.That(f.Resolver.State.Revision, Is.EqualTo(1));
    }

    [Test]
    public void MovingDuringCastCancelsFrozenPlanWithoutAdvancingComboOrApplyingDamage()
    {
        using var f = new Fixture(0);
        f.Resolver.CastOverride = 1.5f;
        var health = f.Actors.Values.Sum(actor => (long)actor.Health);
        f.Update();
        var first = f.Resolver.Started.Single().Plan;
        f.Source.SetPosition(f.Source.Position + new System.Numerics.Vector3(1, 0, 0));
        f.Update();
        Assert.That(f.Resolver.Canceled.Single(), Is.SameAs(first));
        f.Elapse(3);
        Assert.That(f.Resolver.Released, Is.Empty);
        Assert.That(f.Resolver.State.Revision, Is.Zero);
        Assert.That(f.Actors.Values.Sum(actor => (long)actor.Health), Is.EqualTo(health));
        f.Update();
        Assert.That(f.Resolver.Started, Has.Count.EqualTo(2));
        Assert.That(f.Resolver.Started.Last().Plan.ActionId, Is.EqualTo(first.ActionId));
    }

    [Test]
    public void BardSchedulerInterleavesAbilityWithoutWaitingFifteenSecondsForNextGlobalAction()
    {
        using var f = new Fixture(6);
        f.Update();
        for (var i = 0; i < 1200; i++) { f.Elapse(1f / 60f); f.Update(); }
        var starts = f.Resolver.Started;
        Assert.That(starts[0].Plan.ActionId, Is.EqualTo(16495));
        Assert.That(starts[1].Plan.ActionId, Is.EqualTo(110));
        Assert.That(starts[2].Plan.ActionId, Is.EqualTo(16495));
        Assert.That(starts[2].At - starts[1].At, Is.LessThan(3));
        var global = starts.Where(start => start.Plan.ActionId == 16495).ToArray();
        var abilities = starts.Where(start => start.Plan.ActionId == 110).ToArray();
        Assert.That(global.Length, Is.GreaterThanOrEqualTo(8));
        Assert.That(abilities.Length, Is.EqualTo(2));
        for (var i = 1; i < global.Length; i++)
            Assert.That(global[i].At - global[i - 1].At, Is.GreaterThanOrEqualTo(global[i - 1].Plan.RecastSeconds - .001f));
        Assert.That(abilities[1].At - abilities[0].At, Is.GreaterThanOrEqualTo(15 - .001f));
        var abilityRows = f.Fake.BattleCharas.Timeline.Rows.Count(row => row["kind"] == "ability" && row["id"] is "16495" or "110");
        Assert.That(abilityRows, Is.EqualTo(f.Resolver.Released.Count));
        Assert.That(f.Resolver.Canceled, Is.Empty);
        Assert.That(f.Resolver.LegacyResolveCalls, Is.Zero);
    }
}
