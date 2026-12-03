using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dsr;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class DragonsongPlannedActionsTests
{
    private sealed class Resolver : IDsrNpcCombatResolver
    {
        public bool OwnsRequiredActions => true;
        public bool Ready = true, Begins = true, Succeeds = true, WrongAction, Ordinary;
        public Func<SimPartyNpc, DsrNpcActionIntent, bool>? Available;
        public int Prepared, Begun, Cancelled, Released;
        public readonly List<DsrNpcActionIntent> Intents = [];
        public bool TryPrepareRequiredAction(SimWorld world, SimPartyNpc source, NpcCombatPreset preset,
            DsrNpcActionIntent intent, out DsrNpcCastPlan? plan)
        {
            Prepared++;
            Intents.Add(intent);
            var ready = Ready && (Available?.Invoke(source, intent) ?? true);
            plan = ready ? new(0, .65f, 0, 30, WrongAction ? 9u : intent.ActionId, SourceOwnedMana: true) : null;
            return ready;
        }
        public bool TryPrepare(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, out DsrNpcCastPlan? plan)
        { plan = Ordinary ? new(0, 10, 0, 30, 9, SourceOwnedMana: true) : null; return Ordinary; }
        public bool BeginPrepared(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, DsrNpcCastPlan plan)
        { Begun++; return Begins; }
        public void CancelPrepared(SimPartyNpc source, DsrNpcCastPlan plan) => Cancelled++;
        public bool Resolve(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId)
            => throw new InvalidOperationException();
        public bool ResolvePrepared(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset,
            Guid executionId, DsrNpcCastPlan plan) => Release(source, target, plan);
        public bool ResolveSupportPrepared(SimWorld world, SimPartyNpc source, SimCharacter target, NpcCombatPreset preset,
            Guid executionId, DsrNpcCastPlan plan) => Release(source, target, plan);
        private bool Release(SimPartyNpc source, SimCharacter target, DsrNpcCastPlan plan)
        {
            if (!Succeeds) return false;
            Released++;
            source.Casting.NativeActionEffect(plan.ActionId, 0, (ushort)plan.ActionId, 0, ActionType.Action, 0,
                animationTargetId: target.GameObjectId,
                targets: [new(target.GameObjectId, [ActionEffectEntry.ActionMarker(plan.ActionId)])]);
            return true;
        }
    }

    internal sealed class Probe(IPhase phase, float duration = 1000, uint bossBaseId = DragonsongConstants.BNpcBaseId.KingThordan) : IScenario
    {
        public string Name => "combat resource probe";
        public IPhase Phase => phase;
        public bool SupportsSolo => true;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        public SimEnemy Boss = null!;
        public void Run(SimWorld world, int? ai)
        {
            Boss = world.SpawnEnemy(new EnemySpawnConfig(bossBaseId, Level: 90, Targetable: true))!;
            Boss.SetPosition(new Vector3(0, 0, 2));
            world.Events.Add(duration, () => { });
        }
    }

    private FakeGame fake = null!;
    private Game game = null!;
    private Probe scenario = null!;
    private Resolver resolver = null!;
    private DragonsongPartyCombat combat = null!;
    private SimPartyNpc source = null!;
    private DragonsongFight Fight => DragonsongFight.Of(game.World)!;

    [SetUp]
    public void Start()
    {
        fake = FakeGame.Install();
        game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        scenario = new(DragonsongZone.Thordan);
        game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        fake.Frame(.05f, game.Tick);
        game.StartScenario(new(scenario, new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsA }, null, 0, 7));
        fake.Frame(.05f, game.Tick);
        foreach (var member in game.World.Party.AllMembers())
        {
            member.SetPosition(Vector3.Zero);
            if (member is SimPartyNpc bot) bot.AiEnabled = false;
        }
        source = (SimPartyNpc)game.World.Party.Get(PartyRole.MainTank)!;
        source.AiEnabled = true;
        resolver = new();
        combat = new(resolver);
    }

    [TearDown] public void Stop() => game.Dispose();
    private void Queue(DragonsongFight.Move move, PartyRole role = PartyRole.MainTank, PartyRole? target = null)
    {
        DragonsongFight.Plan(game.World, 0, role, move, () => scenario.Boss, target);
        game.Events.Tick(0);
    }
    private void Release() => fake.Frame(.7f, game.Tick);

    [TestCase("success")][TestCase("not-ready")][TestCase("begin-rejected")][TestCase("release-rejected")][TestCase("wrong-action")]
    public void PlannedProvokeChangesEnmityOnlyAfterTheOwnedRelease(string mode)
    {
        var other = game.World.Party.Get(PartyRole.OffTank)!;
        Fight.Provoke(scenario.Boss, other);
        resolver.Ready = mode != "not-ready";
        resolver.Begins = mode != "begin-rejected";
        resolver.Succeeds = mode != "release-rejected";
        resolver.WrongAction = mode == "wrong-action";
        Queue(DragonsongFight.Move.Provoke);
        combat.Update(game.World);
        Assert.That(Fight.Holder(scenario.Boss), Is.SameAs(other));
        Release();
        Assert.That(Fight.Holder(scenario.Boss), Is.SameAs(mode == "success" ? source : other));
        Assert.That(resolver.Released, Is.EqualTo(mode == "success" ? 1 : 0));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 7533), Is.EqualTo(mode == "success" ? 1 : 0));
        if (mode is "begin-rejected" or "release-rejected" or "wrong-action") Assert.That(resolver.Cancelled, Is.EqualTo(1));
    }

    [Test]
    public void AnOrdinaryDecisionBudgetCannotDelayTwoRequiredReleases()
    {
        var other = (SimPartyNpc)game.World.Party.Get(PartyRole.OffTank)!;
        other.AiEnabled = true;
        Queue(DragonsongFight.Move.Rampart);
        Queue(DragonsongFight.Move.Rampart, PartyRole.OffTank);
        combat = new(resolver, ordinaryDecisionBudget: 1);
        combat.Update(game.World);
        Assert.That(resolver.Begun, Is.EqualTo(2));
        Release();
        Assert.That(resolver.Released, Is.EqualTo(2));
    }

    [Test]
    public void UnavailablePlanCanBecomeReadyWithinItsWindowWithoutAFreeKitEffect()
    {
        resolver.Ready = false;
        Queue(DragonsongFight.Move.Rampart);
        combat.Update(game.World);
        Assert.That(source.FindStatus(1191), Is.Null);
        resolver.Ready = true;
        combat.Update(game.World);
        Release();
        Assert.That(resolver.Released, Is.EqualTo(1));
        Assert.That(source.FindStatus(1191), Is.Null, "Only the source resolver owns effects; the planner never synthesizes a status.");
        Assert.That(Fight.Press(game.World, source, DragonsongFight.Move.Rampart, scenario.Boss), Is.False);
        combat.Update(game.World);
        Release();
        Assert.That(resolver.Released, Is.EqualTo(1));
    }

    [Test]
    public void ExpiredPlanDoesNotWaitForTheNextCooldown()
    {
        resolver.Ready = false;
        Queue(DragonsongFight.Move.Rampart);
        combat.Update(game.World);
        fake.Frame(2.1f, game.Tick);
        resolver.Ready = true;
        combat.Update(game.World);
        Release();
        Assert.That(resolver.Prepared, Is.EqualTo(1));
        Assert.That(resolver.Released, Is.Zero);
    }

    [Test]
    public void PlannedAbilityCanWeaveWhileTheOrdinaryGlobalThrottleIsRunning()
    {
        resolver.Ordinary = true;
        combat.Update(game.World);
        Release();
        Assert.That(resolver.Released, Is.EqualTo(1));
        resolver.Ordinary = false;
        Queue(DragonsongFight.Move.Rampart);
        combat.Update(game.World);
        Release();
        Assert.That(resolver.Released, Is.EqualTo(2));
    }

    [TestCase("phase")][TestCase("disabled")][TestCase("dead")][TestCase("despawned-target")][TestCase("range")]
    public void LostReservationCannotCommitOrFallBack(string mode)
    {
        Queue(DragonsongFight.Move.Provoke);
        combat.Update(game.World);
        if (mode == "phase") DragonsongZone.Nidhogg.Run(game.World);
        if (mode == "disabled") source.AiEnabled = false;
        if (mode == "dead") source.OnKilled(false);
        if (mode == "despawned-target") scenario.Boss.Despawn();
        if (mode == "range") source.SetPosition(new Vector3(50, 0, 50));
        Release();
        combat.Update(game.World);
        Assert.That(resolver.Released, Is.Zero);
        Assert.That(resolver.Cancelled, Is.EqualTo(1));
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == 7533), Is.False);
    }

    [Test]
    public void FriendlyPlanRetainsItsSelectedPartyRecipient()
    {
        var healer = (SimPartyNpc)game.World.Party.Get(PartyRole.RegenHealer)!;
        healer.AiEnabled = true;
        source.AiEnabled = false;
        Queue(DragonsongFight.Move.TankShield, PartyRole.RegenHealer, PartyRole.MainTank);
        combat.Update(game.World);
        Assert.That(resolver.Intents.Single().Target, Is.SameAs(source));
        Assert.That(resolver.Intents.Single().ActionId, Is.EqualTo(7432));
        Release();
        Assert.That(resolver.Released, Is.EqualTo(1));
        Assert.That(source.FindStatus(1218), Is.Null);
    }

    [Test]
    public void PartyPlanTriesAnotherProviderWhenTheFirstHasNoSourceResource()
    {
        DragonsongZone.Nidhogg.Run(game.World);
        var other = (SimPartyNpc)game.World.Party.Get(PartyRole.OffTank)!;
        other.AiEnabled = true;
        resolver.Available = (bot, _) => bot == other;
        ((IDutyNumbers)Fight).ActionStarted(new EnemyAction(26377), scenario.Boss, 2.5f, game.World);
        game.Events.Tick(0);
        combat.Update(game.World);
        Release();
        Assert.That(resolver.Intents.Select(i => i.ActionId), Is.EqualTo(new uint[] { 7388, 3540 }));
        Assert.That(resolver.Released, Is.EqualTo(1));
        Assert.That(fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == 3540).Source,
            Is.EqualTo(other.GameObjectId.ObjectId));
    }

    [Test]
    public void SourceOwnedConditionalHealingCannotAlsoUseTheLogFittedRecovery()
    {
        combat.Update(game.World);
        game.GodMode = false;
        source.AddStatus(1220, 45);
        source.ApplyDamage(source.MaxHealth * 3 / 4, 25541, source: scenario.Boss);
        var before = source.Health;
        ((IDutyNumbers)Fight).Damaged(source);
        Assert.That(source.Health, Is.EqualTo(before));
        Assert.That(source.FindStatus(1220), Is.Not.Null);
    }

    [Test]
    public void NaturalPhaseChangeKeepsCooldownsButRestartGetsANewResourceOwner()
    {
        var first = Fight;
        Assert.That(first.Press(game.World, source, DragonsongFight.Move.Rampart, scenario.Boss), Is.True);
        DragonsongZone.Nidhogg.Run(game.World);
        Assert.That(Fight, Is.SameAs(first));
        Assert.That(Fight.Phase, Is.EqualTo("P3"));
        Assert.That(Fight.Press(game.World, source, DragonsongFight.Move.Rampart, scenario.Boss), Is.False);
        game.StartScenario(new(scenario, new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsA }, null, 0, 8));
        fake.Frame(.05f, game.Tick);
        Assert.That(Fight, Is.Not.SameAs(first));
        Assert.That(Fight.Press(game.World, (SimPartyNpc)game.World.Party.Get(PartyRole.MainTank)!,
            DragonsongFight.Move.Rampart, scenario.Boss), Is.True);
    }

    [Test]
    public void ContinuousRunKeepsThePartyAndResourceOwnerAcrossItsNaturalPhaseBoundary()
    {
        var first = new Probe(DragonsongZone.Thordan, .5f);
        var next = new Probe(DragonsongZone.Nidhogg);
        var run = new DragonsongRun([first, next]);
        game.StartScenario(new(run, new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsA }, null, 0, 8));
        fake.Frame(.05f, game.Tick);
        var owner = Fight;
        var party = game.World.Party.AllMembers().ToArray();
        var tank = (SimPartyNpc)game.World.Party.Get(PartyRole.MainTank)!;
        Assert.That(owner.Press(game.World, tank, DragonsongFight.Move.Rampart, first.Boss), Is.True);
        for (var i = 0; i < 100 && run.BlockIndex == 0; i++) fake.Frame(.05f, game.Tick);
        Assert.That(run.BlockIndex, Is.EqualTo(1));
        Assert.That(game.World.Party.AllMembers(), Is.EqualTo(party));
        Assert.That(Fight, Is.SameAs(owner));
        Assert.That(Fight.Phase, Is.EqualTo("P3"));
        Assert.That(Fight.Press(game.World, tank, DragonsongFight.Move.Rampart, next.Boss), Is.False);
    }
}
