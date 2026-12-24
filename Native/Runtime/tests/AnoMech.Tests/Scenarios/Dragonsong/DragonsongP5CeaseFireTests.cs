using System.Numerics;
using System.Reflection;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using AnoMech.Scenarios.Dsr;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongP5CeaseFireTests
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal readonly DragonsongRun Run = new([new DragonsongP5DeathOfTheHeavensScenario(), new DragonsongP6WyrmsbreathScenario()]);
        internal SimEnemy Boss => Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.KingThordanP5);
        internal SimPartyNpc Caster;
        internal Fixture()
        {
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Game.ZoneIn(Run.Phase.Zone, SessionMode.Local);
            Game.StartScenario(new(Run, new LocalPartyProvider(), null, 0, 2026));
            Frame();
            foreach (var npc in Game.World.Party.AllMembers().OfType<SimPartyNpc>()) npc.AiEnabled = false;
            Caster = Game.World.Party.AllMembers().OfType<SimPartyNpc>().First(n => n.ClassJob == 24);
            Caster.AiEnabled = true;
            Caster.SetPosition(Vector3.Zero);
            Fake.BattleCharas.Find(Caster.EntityId)!.Mana = Fake.BattleCharas.Find(Caster.EntityId)!.MaxMana = 10000;
        }
        internal void Frame(float seconds = .05f) => Fake.Frame(seconds, Game.Tick);
        internal void Yield()
        {
            var target = Boss;
            target.ApplyDamage(target.Health - target.MaxHealth / 40, 7, source: Game.Player);
            Frame();
            Assert.That(DragonsongPartyCombat.CeaseFire(Game.World), Is.True);
        }
        public void Dispose() => Game.Dispose();
    }

    private sealed class Resolver(SimPartyNpc caster, bool healing = false, bool refuseSupport = false) : IDsrNpcCombatResolver
    {
        internal int Begins, Cancels, Releases;
        internal readonly List<uint> Attempts = [];
        public bool TryPrepare(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, out DsrNpcCastPlan? plan)
        { plan = new(2, 2.5f, 0, 30, 25859); return source == caster; }
        public bool TryPrepareSupport(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, out DsrNpcSupportPlan? plan)
        { plan = healing ? new(caster, new(2, 2.5f, 0, 30, 120, SourceOwnedCadence: refuseSupport)) : null; return plan != null; }
        public bool BeginPrepared(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, DsrNpcCastPlan plan)
        { Attempts.Add(plan.ActionId); Begins++; return !refuseSupport || plan.ActionId != 120; }
        public void CancelPrepared(SimPartyNpc source, DsrNpcCastPlan plan) => Cancels++;
        public bool Resolve(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId)
        { Releases++; target.ApplyDamage(100, 25859, source: source); return true; }
        public bool ResolveSupportPrepared(SimWorld world, SimPartyNpc source, SimCharacter target, NpcCombatPreset preset, Guid executionId, DsrNpcCastPlan plan)
        { Releases++; return true; }
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void HealerDecisionOnlyFallsBackAfterARefusedSupportInput(bool refuse, bool surrendered)
    {
        using var f = new Fixture();
        f.Fake.BattleCharas.Find(f.Caster.EntityId)!.Health = f.Caster.MaxHealth / 2;
        var resolver = new Resolver(f.Caster, healing: true, refuseSupport: refuse);
        var combat = new DragonsongPartyCombat(resolver) { OrdinaryTarget = _ => DragonsongPartyCombat.Target(f.Game.World) };
        if (surrendered) f.Yield();
        combat.Update(f.Game.World);
        Assert.That(resolver.Attempts, Is.EqualTo(refuse && !surrendered ? new uint[] { 120, 25859 } : [120u]));
        Assert.That(resolver.Cancels, Is.EqualTo(refuse ? 1 : 0));
        for (var i = 0; i < 50; i++) f.Frame();
        Assert.That(resolver.Releases, Is.EqualTo(surrendered ? 0 : 1));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SurrenderCancelsPendingOffenseButLetsHealingFinish(bool healing)
    {
        using var f = new Fixture();
        // Keep the Cure necessary throughout the surrender. A full target is a separate cancellation reason.
        if (healing) f.Fake.BattleCharas.Find(f.Caster.EntityId)!.Health = f.Caster.MaxHealth / 2;
        var resolver = new Resolver(f.Caster, healing);
        var combat = new DragonsongPartyCombat(resolver);
        combat.Update(f.Game.World);
        Assert.That(resolver.Begins, Is.EqualTo(1));
        f.Yield();
        combat.CancelUnavailable(f.Game.World);
        var health = f.Boss.Health;
        for (var i = 0; i < 50; i++) f.Frame();
        Assert.That(resolver.Cancels, Is.EqualTo(healing ? 0 : 1));
        Assert.That(resolver.Releases, Is.EqualTo(healing ? 1 : 0));
        Assert.That(f.Boss.Health, Is.EqualTo(health));
        Assert.That(f.Boss.Targetable, Is.True);
        Assert.That(DragonsongPartyCombat.Target(f.Game.World), Is.Null);
        Assert.That(DragonsongPartyCombat.Target(f.Game.World, f.Game.Player!), Is.Null);
        combat.Update(f.Game.World);
        Assert.That(resolver.Begins, Is.EqualTo(healing ? 2 : 1));
    }

    [Test]
    public void HealerDecisionStopsAnUnneededCureBeforeTheSlidecastWindow()
    {
        using var f = new Fixture();
        var target = f.Fake.BattleCharas.Find(f.Caster.EntityId)!;
        target.Health = target.MaxHealth / 2;
        var resolver = new Resolver(f.Caster, healing: true);
        var combat = new DragonsongPartyCombat(resolver);
        combat.Update(f.Game.World);
        Assert.That(resolver.Attempts, Is.EqualTo(new uint[] { 120 }));
        f.Frame();
        combat.CancelUnavailable(f.Game.World);
        Assert.That(resolver.Cancels, Is.Zero);
        target.Health = target.MaxHealth;
        combat.CancelUnavailable(f.Game.World);
        Assert.That(resolver.Cancels, Is.EqualTo(1));
        for (var i = 0; i < 50; i++) f.Frame();
        Assert.That(resolver.Releases, Is.Zero);
    }

    [Test]
    public void ReleaseRechecksSurrenderEvenWithoutAnInterveningDecisionTick()
    {
        using var f = new Fixture();
        var resolver = new Resolver(f.Caster);
        new DragonsongPartyCombat(resolver).Update(f.Game.World);
        f.Yield();
        for (var i = 0; i < 50; i++) f.Frame();
        Assert.That(resolver.Releases, Is.Zero);
        Assert.That(resolver.Cancels, Is.EqualTo(1));
    }

    [Test]
    public void RuntimeCancelsThePendingCastBeforeItsThrottledModelStep()
    {
        using var f = new Fixture();
        using var runtime = new ClientCombatRuntime(f.Game);
        var resolver = new Resolver(f.Caster);
        var combat = new DragonsongPartyCombat(resolver);
        combat.Update(f.Game.World);
        f.Yield();
        typeof(ClientCombatRuntime).GetField("dragonsongCombat", Private)!.SetValue(runtime, combat);
        typeof(ClientCombatRuntime).GetField("previousModelTime", Private)!.SetValue(runtime, (double)f.Game.Events.Elapsed);
        typeof(ClientCombatRuntime).GetMethod("TickModels", Private)!.Invoke(runtime, [(double)f.Game.Events.Elapsed]);
        Assert.That(resolver.Cancels, Is.EqualTo(1));
        Assert.That(resolver.Releases, Is.Zero);
    }

    [Test]
    public void CeaseFireDoesNotBlockManualDamageOrSurviveARestart()
    {
        using var f = new Fixture();
        f.Yield();
        var health = f.Boss.Health;
        Assert.That(f.Boss.ApplyDamage(100, 7, source: f.Game.Player), Is.EqualTo(100));
        Assert.That(f.Boss.Health, Is.EqualTo(health - 100));
        f.Game.StartScenario(new(f.Run, new LocalPartyProvider(), null, 0, 2026));
        f.Frame();
        Assert.That(DragonsongPartyCombat.CeaseFire(f.Game.World), Is.False);
        Assert.That(DragonsongPartyCombat.Target(f.Game.World, f.Game.Player!), Is.SameAs(f.Boss));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void BothRuntimeClocksStopNewAutosAndKeepReleasedPoisonTicks(bool incomingClock)
    {
        using var f = new Fixture();
        f.Caster = f.Game.World.Party.AllMembers().OfType<SimPartyNpc>().First(n => n.ClassJob == 23);
        f.Caster.SetPosition(Vector3.Zero);
        using var engine = new EmbeddedJobEngine();
        using var runtime = new ClientCombatRuntime(f.Game);
        var transport = new OwnedWorldCombatTransport(f.Game.World, Guid.NewGuid(), () => 1, () => true, () => true);
        transport.TryBind(f.Caster, out var caster);
        transport.TryBind(f.Boss, out var target);
        NpcCombatPresets.TryGet(23, out var preset);
        var data = CombatJobNativeData.LoadEmbedded();
        var model = new CombatJobModelBridge(engine.Dispatch, transport, id => new(id, 30, 1), _ => { },
            "yield-brd", "BRD", caster!, preset!.Profile, preset.Action.Formula, new { procMode = "Never" }, data,
            autoAttack: CombatAutoAttackProfiles.Find(23));
        model.SetAutoTarget(target);
        typeof(ClientCombatRuntime).GetField("transport", Private)!.SetValue(runtime, transport);
        var models = (Dictionary<SimPartyNpc, CombatJobModelBridge>)typeof(ClientCombatRuntime).GetField("liveJobModels", Private)!.GetValue(runtime)!;
        models.Add(f.Caster, model);
        typeof(ClientCombatRuntime).GetField("previousModelTime", Private)!.SetValue(runtime, f.Game.Events.Elapsed);
        Assert.That(model.Press("CAUSTIC_BITE", "before-yield", [target!], false, true), Is.True);
        Assert.That(model.CompleteInput("before-yield"), Is.True);
        void Advance()
        {
            f.Frame();
            if (incomingClock)
                typeof(ClientCombatRuntime).GetMethod("AdvanceEncounterIncomingOwner", Private)!.Invoke(runtime, [model, (double)f.Game.Events.Elapsed]);
            else typeof(ClientCombatRuntime).GetMethod("TickModels", Private)!.Invoke(runtime, [(double)f.Game.Events.Elapsed]);
            Assert.That(model.Faulted, Is.False, model.Failure);
        }
        for (var i = 0; i < 80; i++) Advance();
        var before = f.Fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 8);
        Assert.That(before, Is.GreaterThan(0));
        f.Yield();
        var health = f.Boss.Health;
        for (var i = 0; i < 70; i++) Advance();
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 8), Is.EqualTo(before));
        Assert.That(f.Boss.Health, Is.LessThan(health), "Previously released poison must still deal its periodic damage.");
        Assert.That(f.Boss.Targetable, Is.True);
        Assert.That(model.Snapshot.GetProperty("time").GetDouble(), Is.GreaterThan(5));
    }

    [TestCase(42, 100, 9, 1.0, true)]
    [TestCase(43, 100, 9, 1.0, false)]
    [TestCase(42, 101, 9, 1.0, false)]
    [TestCase(42, 100, 10, 1.0, false)]
    [TestCase(42, 100, 0, 1.0, false)]
    [TestCase(42, 100, 9, .5, false)]
    [TestCase(42, 100, 9, .2, false)]
    public void NativeCancelRequiresTheSameAutomaticCastOutsideItsCommittedWindow(int action, int target, int sequence, double remaining, bool cancel)
        => Assert.That(ClientCombatRuntime.CanCancelAutomaticCast((uint)action, (ulong)target, (ushort)sequence, remaining, .5, 42, 100, 9), Is.EqualTo(cancel));
}
