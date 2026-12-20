using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P4Eyes;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongBleedingStatusTests
{
    private bool previousDebug, previousSeats;
    [SetUp]
    public void SaveControls() { previousDebug = DebugBotControl.Enabled; previousSeats = PerRole.ForceSeats; }
    [TearDown]
    public void RestoreControls() { DebugBotControl.Enabled = previousDebug; PerRole.ForceSeats = previousSeats; }

    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal SimWorld World => Game.World;
        internal SimCharacter Target => World.Party.Get(PartyRole.RegenHealer)!;
        internal Fixture(bool sixth = false)
        {
            DebugBotControl.Enabled = true;
            PerRole.ForceSeats = true;
            Fake.BattleCharas.Player.ClassJob = 30;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = false });
            DalamudServices.Install(nameof(Plugin.Game), Game);
            IScenario scenario = sixth ? new DragonsongP6TouchdownScenario() : new DragonsongP4EyesScenario();
            Game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
            Game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 2026));
            Frames(3);
        }
        internal SimEnemy Source()
        {
            var actor = World.SpawnEnemy(new EnemySpawnConfig(0x333F, IsHostile: false, MaxHealth: 100000))!;
            Frames(3);
            return actor;
        }
        internal EnemyAction Action(float duration = 6f, float delay = .4f) => new(ActionId.Resentment)
        {
            Area = new() { AdjustTargets = (_, _) => [Target] },
            Effects = [EnemyActionEffects.ApplyImpactStatus(2951, duration)],
            Timing = new() { DamageDelay = delay },
        };
        internal void Frames(int count) { for (var index = 0; index < count; index++) Fake.Frame(.02f, Game.Tick); }
        internal void Until(float at)
        {
            while (Game.Events.Elapsed + .0001f < at) Fake.Frame(MathF.Min(.02f, at - Game.Events.Elapsed), Game.Tick);
        }
        public void Dispose() => Game.Dispose();
    }

    private static SimStatus? Bleeding(SimCharacter target) => target.ActiveStatuses.FirstOrDefault(status => status.StatusId == 2951);

    private static CombatStatusReadback[] Native(SimCharacter target)
        => ((ICombatStatusReadback)target.Proxy!).ReadCombatStatuses()!.Where(status => status.StatusId == 2951).ToArray();

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void ActualScenarioReleaseCarriesBleedingWithItsOwnSourceDurationAndImpact(bool sixth, bool shockwave)
    {
        using var f = new Fixture(sixth);
        var action = shockwave ? ActionId.ShockwaveP7 : ActionId.Resentment;
        var castAt = shockwave ? DragonsongP6State.ShockwaveAt - 107f
            : sixth ? DragonsongP6State.EyesMoveAt - 107f : DragonsongP4EyesState.ResentmentAt;
        var delay = shockwave ? .334f : 1.3f;
        var duration = shockwave ? 9f : 6f;
        f.Until(castAt - .05f);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(packet => packet.Effect.ActionId == action), Is.False);
        f.Until(castAt + .2f);
        var packets = f.Fake.BattleCharas.ActionEffects.Where(packet => packet.Effect.ActionId == action).ToArray();
        Assert.That(packets, Has.Length.EqualTo(1));
        var packet = packets[0];
        Assert.That(packet.Effect.Targets, Has.Count.EqualTo(8));
        Assert.That(packet.Effect.Targets!.All(target => target.Effects!.Count(entry => entry.Type == 0x0E && entry.Value == 2951) == 1), Is.True);
        Assert.That(f.World.Party.AllMembers().SelectMany(Native), Is.Empty);
        f.Until(castAt + delay + .05f);
        foreach (var target in f.World.Party.AllMembers())
        {
            var native = Native(target);
            Assert.That(native, Has.Length.EqualTo(1));
            Assert.That(native[0].SourceEntityId, Is.EqualTo(packet.Source));
            Assert.That(native[0].RemainingTime, Is.InRange(duration - .12f, duration));
            Assert.That(Bleeding(target)?.SourceObject.ObjectId, Is.EqualTo(packet.Source));
        }
        f.Until(castAt + delay + duration + .1f);
        Assert.That(f.World.Party.AllMembers().SelectMany(Native), Is.Empty);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count(effect => effect.Effect.ActionId == action), Is.EqualTo(1));
    }

    [TestCase(6f, 0f)]
    [TestCase(6f, .4f)]
    [TestCase(9f, 0f)]
    [TestCase(9f, .4f)]
    public void InstantAndDelayedReleasesAttachAtImpactAndCountTheFullDurationFromIt(float duration, float delay)
    {
        using var f = new Fixture();
        var source = f.Source();
        var start = f.Game.Events.Elapsed;
        var hp = f.Target.Health;
        Assert.That(source.TryResolveAndReleaseNow(f.Action(duration, delay), source), Is.True);
        if (delay > 0) Assert.That(Bleeding(f.Target), Is.Null);
        f.Until(start + delay + .04f);
        Assert.That(Native(f.Target).Single().SourceEntityId, Is.EqualTo(source.EntityId));
        Assert.That(Bleeding(f.Target)!.RemainingTime, Is.InRange(duration - .1f, duration));
        f.Until(start + delay + duration - .1f);
        Assert.That(Bleeding(f.Target), Is.Not.Null);
        f.Until(start + delay + duration + .1f);
        Assert.That(Native(f.Target), Is.Empty);
        Assert.That(f.Target.Health, Is.EqualTo(hp), "Status delivery does not fabricate uncalibrated periodic damage.");
    }

    [TestCase(0f)]
    [TestCase(.4f)]
    public void ZeroNativeReleaseCannotCreateLogicalOrVisibleBleeding(float delay)
    {
        using var f = new Fixture();
        var source = f.Source();
        f.Fake.BattleCharas.Find(source.EntityId)!.ActionEffectReceipt = (_, _) => 0;
        Assert.That(source.TryResolveAndReleaseNow(f.Action(delay: delay), source), Is.True);
        f.Frames(30);
        Assert.That(Bleeding(f.Target), Is.Null);
        Assert.That(Native(f.Target), Is.Empty);
    }

    [Test]
    public void ResetAfterReleaseCannotAttachTheOldApplicationToTheNewRun()
    {
        using var f = new Fixture();
        var source = f.Source();
        Assert.That(source.TryResolveAndReleaseNow(f.Action(), source), Is.True);
        f.Game.Reset();
        f.Frames(30);
        Assert.That(f.World.Party.AllMembers().SelectMany(Native), Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ARecipientDeathOrRaiseBeforeImpactCannotInheritTheOldGrant(bool revive)
    {
        using var f = new Fixture();
        var source = f.Source();
        Assert.That(source.TryResolveAndReleaseNow(f.Action(), source), Is.True);
        f.Game.GodMode = false;
        f.Target.ApplyDamage(f.Target.Health, 7, source: source);
        Assert.That(f.Target.Dead, Is.True);
        if (revive)
        {
            Assert.That(f.Target, Is.InstanceOf<SimPartyNpc>());
            var deathRevision = f.Target.LifeRevision;
            f.Target.AcceptOwnedResurrection(deathRevision, f.Target.MaxHealth, f.Target.Proxy!.MaxMana);
            Assert.That(f.Target.Dead, Is.False);
            Assert.That(f.Target.Health, Is.GreaterThan(0));
            Assert.That(f.Target.LifeRevision, Is.EqualTo(deathRevision + 1));
        }
        f.Frames(30);
        Assert.That(Bleeding(f.Target), Is.Null);
        Assert.That(Native(f.Target), Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RetiredOrDeadOriginalSourceCannotCommitADeferredApplication(bool dead)
    {
        using var f = new Fixture();
        var source = f.Source();
        Assert.That(source.TryResolveAndReleaseNow(f.Action(), source), Is.True);
        if (dead) source.ApplyDamage(source.Health, 7); else source.Despawn();
        f.Frames(30);
        Assert.That(Bleeding(f.Target), Is.Null);
        Assert.That(Native(f.Target), Is.Empty);
    }

    [Test]
    public void ARecipientOmittedFromTheActualPacketCannotAcquireItsQueuedStatus()
    {
        using var f = new Fixture();
        var source = f.Source();
        var target = f.Target;
        var action = f.Action() with { PrepareExternalResponse = _ => target.Despawn() };
        Assert.That(source.TryResolveAndReleaseNow(action, source), Is.True);
        var packet = f.Fake.BattleCharas.ActionEffects.Last(effect => effect.Source == source.EntityId);
        Assert.That(packet.Effect.Targets!.Any(recipient => recipient.Effects!.Any(entry => entry.Type == 0x0E)), Is.False);
        f.Frames(30);
        Assert.That(Bleeding(target), Is.Null);
    }

    [Test]
    public void AnotherRealReleaseRefreshesTheSameSourceInstanceWithoutStackingOrReplayingTheFirst()
    {
        using var f = new Fixture();
        var source = f.Source();
        var start = f.Game.Events.Elapsed;
        Assert.That(source.TryResolveAndReleaseNow(f.Action(delay: 0), source), Is.True);
        var original = f.Target.FindStatus(2951, source.GameObjectId)!;
        f.Until(start + 2f);
        var revision = original.Revision;
        Assert.That(source.TryResolveAndReleaseNow(f.Action(delay: 0), source), Is.True);
        Assert.That(f.Target.FindStatus(2951, source.GameObjectId), Is.SameAs(original));
        Assert.That(original.Revision, Is.GreaterThan(revision));
        Assert.That(original.Stacks, Is.EqualTo(1));
        f.Until(start + 6.1f);
        Assert.That(Native(f.Target), Has.Length.EqualTo(1));
        f.Until(start + 8.1f);
        Assert.That(Native(f.Target), Is.Empty);
    }

    [Test]
    public void IndependentOriginalSourcesKeepTheirOwnStatusIdentityAndExpiry()
    {
        using var f = new Fixture();
        var first = f.Source();
        var second = f.Source();
        var start = f.Game.Events.Elapsed;
        Assert.That(first.TryResolveAndReleaseNow(f.Action(delay: 0), first), Is.True);
        Assert.That(second.TryResolveAndReleaseNow(f.Action(9f, 0), second), Is.True);
        Assert.That(Native(f.Target).Select(status => status.SourceEntityId), Is.EquivalentTo(new[] { first.EntityId, second.EntityId }));
        f.Until(start + 6.1f);
        Assert.That(Native(f.Target).Single().SourceEntityId, Is.EqualTo(second.EntityId));
        f.Until(start + 9.1f);
        Assert.That(Native(f.Target), Is.Empty);
    }

    [Test]
    public void FullNativeStatusCapacityCannotLeaveAnInvisibleLogicalBleedingGrant()
    {
        using var f = new Fixture();
        var source = f.Source();
        f.Game.GodMode = false;
        for (ushort status = 1; status < 500 && f.Target.ActiveStatuses.Count(s => s.Slot >= 0) < 60; status++)
            if (Natives.Data.Status(status) != null) f.Target.AddStatus(status, 100f);
        Assert.That(f.Target.ActiveStatuses.Count(status => status.Slot >= 0), Is.EqualTo(60));
        var before = f.Target.ActiveStatuses.Where(status => status.IsActive).Select(status => status.StatusId).ToArray();
        Assert.That(source.TryResolveAndReleaseNow(f.Action(delay: 0), source), Is.True);
        Assert.That(Bleeding(f.Target), Is.Null);
        Assert.That(Native(f.Target), Is.Empty);
        Assert.That(f.Target.ActiveStatuses.Where(status => status.IsActive).Select(status => status.StatusId), Is.EquivalentTo(before));
    }

    [Test]
    public void ExistingImmediateStatusAuthoringKeepsItsOriginalResolveTimeBehavior()
    {
        using var f = new Fixture();
        var source = f.Source();
        var action = f.Action() with { Effects = [EnemyActionEffects.ApplyStatus(43, 6f)] };
        Assert.That(source.TryResolveAndReleaseNow(action, source), Is.True);
        Assert.That(f.Target.FindStatus(43), Is.Not.Null);
    }

    [Test]
    public void AStatusOutsideTheNativeEffectEntryCapacityCannotBeCommitted()
    {
        using var f = new Fixture();
        var source = f.Source();
        var action = f.Action(delay: 0) with
        {
            Effects = [EnemyActionEffects.ApplyStatus(43, 10f), EnemyActionEffects.ApplyStatus(44, 10f),
                EnemyActionEffects.ApplyStatus(45, 10f), EnemyActionEffects.ApplyStatus(46, 10f),
                EnemyActionEffects.ApplyStatus(47, 10f), EnemyActionEffects.ApplyImpactStatus(2951, 6f)],
        };
        Assert.That(source.TryResolveAndReleaseNow(action, source), Is.True);
        var packet = f.Fake.BattleCharas.ActionEffects.Last(effect => effect.Source == source.EntityId);
        Assert.That(packet.Effect.Targets!.SelectMany(target => target.Effects!).Any(entry => entry.Type == 0x0E && entry.Value == 2951), Is.False);
        Assert.That(Bleeding(f.Target), Is.Null);
    }
}
