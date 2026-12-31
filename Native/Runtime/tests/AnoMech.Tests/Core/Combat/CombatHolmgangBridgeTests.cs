using AnoMech.Tests.Core.Combat;
using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
namespace AnoMech.Tests;

public sealed class CombatHolmgangBridgeTests
{
    private bool uncertain; private FakeGame fake = null!; private Game game = null!; private OwnedWorldCombatTransport owned = null!; private EmbeddedJobEngine engine = null!; private CombatJobModelBridge war = null!; private SimPartyNpc actor = null!; private SimEnemy boss = null!; private CombatActorToken source = null!, enemy = null!;
    private FakeCharacter Native => fake.BattleCharas.Find(source.EntityId)!;
    [SetUp]
    public void Start()
    {
        fake = FakeGame.Install();
        game = new();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local);
        fake.Frame(.1f, game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new LocalPartyProvider(), null, 0, 7));
        fake.Frame(.1f, game.Tick);
        foreach (var a in game.World.Party.AllMembers())
        {
            if (a is SimPartyNpc npc)
                npc.AiEnabled = false;
            a.SetPosition(Vector3.Zero);
        }
        actor = (SimPartyNpc)game.World.Party.Get(0)!;
        fake.BattleCharas.Find(actor.EntityId)!.Health = 1000;
        owned = new(game.World, Guid.NewGuid(), () => 1, () => true, () => game.LastRun is { Ended: false });
        owned.TryBind(actor, out var token);
        source = token!;
        boss = game.World.Children.OfType<SimEnemy>().First(e => e.Targetable && e.SpawnConfig.IsHostile);
        boss.SetPosition(Vector3.Zero);
        owned.TryBind(boss, out token);
        enemy = token!;
        engine = new();
        var data = CombatJobNativeData.LoadEmbedded();
        NpcCombatPresets.TryGet(21, out var preset);
        war = new(engine.Dispatch, owned, data.Action, _ => { }, "holm", "WAR", source, preset!.Profile, preset.Action.Formula, nativeData: data);
        war.SetFriendlyParty([source]);
    }
    [TearDown]
    public void Stop()
    {
        try
        {
            if (uncertain)
            {
                Assert.Throws<InvalidOperationException>(() => war.Dispose());
                Assert.Throws<InvalidOperationException>(() => game.Dispose());
            }
            else
            {
                war.Dispose();
                game.Dispose();
            }
        }
        finally { engine.Dispose(); uncertain = false; }
    }
    private void KillBoss()
    {
        var proxy = boss.Proxy ?? throw new AssertionException("The selected enemy must still be spawned.");
        boss.ApplyDamage(proxy.Health, 100);
    }
    private void Step(double time)
    {
        for (var t = 0d; t < time - 1e-6; t += .1)
        {
            var dt = Math.Min(.1, time - t);
            fake.Frame((float)dt, d => { game.Events.Advance(d); game.World.Tick(d); });
            war.Advance(dt);
        }
    }
    private void Holm(CombatActorToken? target = null)
    {
        target ??= source;
        Assert.That(war.Press("HOLMGANG", "holm", [target], target == source, true, [source]), Is.True);
        Assert.That(war.CompleteInput("holm"), Is.True);
        Step(.7);
        Assert.That(war.Faulted, Is.False, war.Failure);
        Assert.That(Native.Statuses.Keys.Any(k => k.StatusId == 409 && k.Source == source.EntityId), Is.True);
    }
    private CombatResolutionRequest Hit(CombatLethalProtectionApplicability policy = CombatLethalProtectionApplicability.Eligible) => new(Guid.NewGuid(), enemy, source, 100, null, new Dictionary<uint, int>(), CombatResolutionFormula.IncomingDamage, null, new(100, 0, 0, 0, 1, "Explicit synthetic protection eligibility, no retail boss-damage claim"), new(false, 100, "Synthetic fixture"), ExclusiveResponseOwnership: true, IncomingDamage: IncomingDamageCalculatorTests.Fixture(source.EntityId, source.GameObjectId), LethalProtection: policy);
    [Test]
    public void OriginalDelayedSelfInputGrantsFloorThenOriginalTimerExpiresWithoutKoOrReplay()
    {
        Assert.That(war.Press("HOLMGANG", "holm", [source], true, true, [source]), Is.True);
        war.CompleteInput("holm");
        Step(.3);
        Assert.That(Native.Statuses.Keys.Any(k => k.StatusId == 409), Is.False);
        Step(.3);
        var service = new CombatResolutionService(new CombatActionCatalog([]), owned);
        var request = Hit();
        var result = service.Resolve(request);
        Assert.That(result.State, Is.EqualTo("applied"), result.Reason);
        Assert.That(Native.Health, Is.EqualTo(1));
        Assert.That(service.Resolve(request), Is.EqualTo(result));
        Step(10);
        Assert.That(actor.Dead, Is.False);
        Assert.That(Native.Health, Is.EqualTo(1));
        Assert.That(Native.Statuses.Keys.Any(k => k.StatusId == 409), Is.False);
        Assert.That(Native.EffectLease.Active, Is.False);
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 43), Is.EqualTo(1));
    }
    [Test]
    public void UnknownLethalAttackRefusesAndExplicitBypassStillKillsAndRetires()
    {
        Holm();
        var service = new CombatResolutionService(new CombatActionCatalog([]), owned);
        var count = fake.BattleCharas.ActionEffects.Count;
        Assert.That(service.Resolve(Hit(CombatLethalProtectionApplicability.Unknown)).State, Is.EqualTo("unsupported"));
        Assert.That(Native.Health, Is.EqualTo(1000));
        Assert.That(fake.BattleCharas.ActionEffects.Count, Is.EqualTo(count));
        Assert.That(service.Resolve(Hit(CombatLethalProtectionApplicability.Bypass)).State, Is.EqualTo("applied"));
        Assert.That(actor.Dead, Is.True);
        Assert.That(Native.EffectLease.Active, Is.False);
    }
    [Test]
    public void SelectedHostileDeathRetiresOnlyItsExactSourceFloorWithoutInventingBossBind()
    {
        Holm(enemy);
        Assert.That(fake.BattleCharas.Find(enemy.EntityId)!.Statuses.Keys.Any(k => k.StatusId == 88), Is.False);
        KillBoss();
        Assert.That(actor.Dead, Is.False);
        Assert.That(Native.Statuses.Keys.Any(k => k.StatusId == 409), Is.False);
        Assert.That(Native.EffectLease.Active, Is.False);
        Assert.That(war.Snapshot.GetProperty("deathProtection").GetProperty("retired").GetBoolean(), Is.True);
    }
    [Test]
    public void SelectedHostileInitialRangeIsCheckedButNoUnprovenPostCastRangeBreakIsInvented()
    {
        boss.SetPosition(new Vector3(100, 0, 0));
        Assert.Throws<InvalidOperationException>(() => war.Press("HOLMGANG", "too-far", [enemy], false, true, [source]));
        Assert.That(war.Actions().Single(a => a.Key == "HOLMGANG").Ready, Is.True);
        boss.SetPosition(Vector3.Zero);
        Holm(enemy);
        boss.SetPosition(new Vector3(100, 0, 0));
        Step(1);
        Assert.That(Native.Statuses.Keys.Any(k => k.StatusId == 409), Is.True);
    }
    [Test]
    public void SelectedTargetDyingBeforeOriginalApplicationCannotLeaveAnUntargetedSelfFallback()
    {
        Assert.That(war.Press("HOLMGANG", "holm", [enemy], false, true, [source]), Is.True);
        war.CompleteInput("holm");
        KillBoss();
        Step(.7);
        Assert.That(war.Faulted, Is.False, war.Failure);
        Assert.That(war.CancelledTargets, Is.EqualTo(1));
        Assert.That(Native.EffectLease.Active, Is.False);
        Assert.That(Native.Statuses.Keys.Any(k => k.StatusId == 409), Is.False);
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 43), Is.EqualTo(1));
        Assert.That(war.Actions().Single(a => a.Key == "HOLMGANG").Ready, Is.False);
    }
    [Test]
    public void CancelledOriginalInputCannotGainFloorOnDuplicateCompleteOrRefundCooldown()
    {
        Assert.That(war.Press("HOLMGANG", "cancel", [source], true, true, [source]), Is.True);
        war.CancelInput("cancel");
        war.CompleteInput("cancel");
        Step(1);
        Assert.That(Native.EffectLease.Active, Is.False);
        Assert.That(Native.Statuses.Keys.Any(k => k.StatusId == 409), Is.False);
        Assert.That(war.Actions().Single(a => a.Key == "HOLMGANG").Ready, Is.False);
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 43), Is.Zero);
    }
    [Test]
    public void WholeLeaveRemovesOwnerFloorAndReleasesItsLeaseBeforeMapRestoration()
    {
        Holm(enemy);
        var native = Native;
        game.Leave();
        fake.Frame(.1f, game.Tick);
        Assert.That(game.Zone, Is.Null);
        Assert.That(native.Statuses.Keys.Any(k => k.StatusId == 409), Is.False);
        Assert.That(native.EffectLease.Active, Is.False);
    }
    [TestCase(false)]
    [TestCase(true)]
    public void LocalCancelledInputUsesOnlyItsStillOwnedDeadTargetOrRetainsUncertainAcknowledgement(bool despawn)
    {
        war.Dispose();
        var player = game.World.Party.Player!;
        fake.BattleCharas.Find(player.EntityId)!.ClassJob = 21;
        owned.TryBind(player, out var token);
        var local = token!;
        var data = CombatJobNativeData.LoadEmbedded();
        NpcCombatPresets.TryGet(21, out var preset);
        var receipts = new List<CombatResolutionResult>();
        war = new(engine.Dispatch, owned, data.Action, receipts.Add, "local-holm", "WAR", local, preset!.Profile, preset.Action.Formula, nativeData: data, localPlayer: true);
        war.SetFriendlyParty([local]);
        Assert.That(war.Press("HOLMGANG", "accepted", [enemy], false, true, [local], nativeSequence: 17), Is.True);
        war.CompleteInput("accepted");
        KillBoss();
        if (despawn)
        {
            boss.Despawn();
            Assert.Throws<InvalidOperationException>(() => Step(.7));
        }
        else
            Step(.7);
        Assert.That(fake.BattleCharas.Find(local.EntityId)!.Statuses.Keys.Any(k => k.StatusId == 409), Is.False);
        Assert.That(war.Snapshot.GetProperty("deathProtection").GetProperty("retired").GetBoolean(), Is.True);
        var emitted = fake.BattleCharas.ActionEffects.Where(e => e.Effect.ActionId == 43).ToArray();
        if (despawn)
        {
            uncertain = true;
            var lease = fake.BattleCharas.Find(local.EntityId)!.EffectLease;
            Assert.That(lease.Active, Is.True);
            Assert.That(lease.AcceptedInputSequence, Is.EqualTo(17));
            Assert.That(lease.NativeSequence, Is.Zero);
            Assert.That(lease.ResponseConfirmed, Is.False);
            Assert.That(lease.MutationStarted, Is.False);
            Assert.That(war.Faulted, Is.True);
            Assert.That(war.DeathProtectionReason, Does.Contain("no current original target"));
            Assert.That(emitted, Is.Empty);
        }
        else
        {
            Assert.That(war.Faulted, Is.False, war.Failure);
            Assert.That(emitted, Has.Length.EqualTo(1));
            Assert.That(emitted[0].Effect.SourceSequence, Is.EqualTo(17));
            Assert.That(emitted[0].Effect.Targets!.Single().Id.Id, Is.EqualTo(enemy.GameObjectId));
            Assert.That(receipts.Single().State, Is.EqualTo("cancelled"));
        }
        if (despawn)
            Assert.Throws<InvalidOperationException>(() => war.CompleteInput("accepted"));
        else
            war.CompleteInput("accepted");
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 43), Is.EqualTo(emitted.Length));
    }

    [Test]
    public void PartialNativeFloorConfirmationRetainsTheSamePureOwnerAndCannotReplayOrRestore()
    {
        Holm();
        var service = new CombatResolutionService(new CombatActionCatalog([]), new CombatDeathProtectionBridgeTests.FailConfirmation(owned));
        var request = Hit();
        var result = service.Resolve(request);
        uncertain = true;
        Assert.That(result.State, Is.EqualTo("partial"));
        Assert.That(Native.Health, Is.EqualTo(1));
        Assert.That(Native.EffectLease.Active, Is.True);
        Assert.That(Native.EffectLease.MutationStarted, Is.True);
        Assert.That(Native.EffectLease.Failure, Is.Not.Null);
        Assert.That(war.Faulted, Is.True);
        var count = fake.BattleCharas.ActionEffects.Count;
        Assert.That(service.Resolve(request), Is.EqualTo(result));
        Assert.That(fake.BattleCharas.ActionEffects.Count, Is.EqualTo(count));
    }

}
