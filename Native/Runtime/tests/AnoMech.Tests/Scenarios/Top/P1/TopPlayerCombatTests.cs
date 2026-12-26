using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Top.P2PartySynergy;
using AnoMech.Scenarios.Top.P3;
using AnoMech.Scenarios.Top.P5;
using AnoMech.Scenarios.Top.P5Delta;
using AnoMech.Scenarios.Top.P6;
using FFXIVClientStructs.FFXIV.Client.Game;
using Moniqi.Control.Protocol;

namespace AnoMech.Tests;

public sealed partial class TopPlayerCombatTests
{
    // Synthetic target budget for combat integration only.
    private const uint FixtureHp = 10_000_000;

    [TestCase(TopControlDuty.StackChasesFire, false)]
    [TestCase(TopControlDuty.StackChasesFire, true)]
    [TestCase(TopControlDuty.Twins, true)]
    public void FirstManualAttackBindsAndSettlesOnceOnTheWaitingBoss(string phase, bool countdown)
    {
        var fake = FakeGame.Install();
        using var game = new Game { ManualPulls = true };
        fake.BattleCharas.Player.ClassJob = 22;
        fake.BattleCharas.Player.Level = 90;
        fake.BattleCharas.Player.MaxHealth = fake.BattleCharas.Player.Health = 150000;
        fake.BattleCharas.Player.MaxMana = fake.BattleCharas.Player.Mana = 10000;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        using var runtime = new ClientCombatRuntime(game);
        var duty = new TopControlDuty(game, TopRun.BeetleHealth);
        void Frames(int n)
        {
            for (var i = 0; i < n; i++) fake.Frame(.05f, dt => { game.Tick(dt); runtime.Tick(); });
        }
        duty.Enter(phase, result => Assert.That(result.Succeeded, Is.True, result.Message));
        Frames(4);
        duty.Start(phase, 2026, result => Assert.That(result.Succeeded, Is.True, result.Message));
        Frames(6);
        runtime.ConfigurePlayerAi(false);
        var boss = game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Targetable);
        if (countdown)
        {
            Assert.That(game.BeginCountdown(error => Assert.That(error, Is.Null)), Is.True);
            Frames(30);
        }
        game.Player!.SetPosition(boss.Position + new System.Numerics.Vector3(0, 0, 2));
        var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 75, boss.GameObjectId.Id, SourceSequence: 1);
        fake.Frame(.05f, _ =>
        {
            Assert.That(game.PullOnAttack(press.TargetId), Is.True);
            Assert.That(runtime.OwnsAction(press), Is.True);
            runtime.ObserveAccepted(press);
            Assert.That(runtime.Prepare(press)!.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        });
        Frames(24);
        var hit = runtime.Results.Single(h => h.SourceEntityId == game.Player.EntityId && h.ActionId == 75 && h.AppliedDelta > 0);
        Assert.That(hit.TargetEntityId, Is.EqualTo(boss.EntityId));
        Assert.That(hit.HealthBefore - hit.HealthAfter, Is.EqualTo(hit.AppliedDelta));
        game.Leave();
        Frames(3);
    }

    private sealed class Session : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game;
        internal readonly ClientCombatRuntime Runtime;
        internal readonly TopControlDuty Duty;
        private readonly bool delegatePlayer;
        internal System.Numerics.Vector3 PullPosition { get; private set; }
        internal TopRun Run => (TopRun)Game.ActiveScenario!;
        internal float CombatTime => Game.Events.Elapsed - Run.PullAt;

        internal Session(byte job = 22, uint? health = FixtureHp, string opening = TopControlDuty.Opening, int seed = 635,
            bool countdown = false, bool delegatePlayer = true, Action<Game>? configureParty = null, int? spawnDelay = null,
            bool enablePartyAi = true, int countdownSeconds = PullCountdown.Seconds)
        {
            this.delegatePlayer = delegatePlayer;
            Game = new() { ManualPulls = countdown };
            Fake.BattleCharas.Player.ClassJob = job;
            Fake.BattleCharas.Player.Level = 90;
            Fake.BattleCharas.Player.MaxHealth = Fake.BattleCharas.Player.Health = 150000;
            Fake.BattleCharas.Player.MaxMana = Fake.BattleCharas.Player.Mana = 10000;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Runtime = new(Game);
            Duty = new(Game, health);
            Duty.Enter(opening, result => Assert.That(result.Succeeded, Is.True, result.Message));
            Frames(4);
            configureParty?.Invoke(Game);
            if (spawnDelay is { } frames) Fake.BattleCharas.PacketSpawnFrames = (frames, frames);
            Start(opening, seed, enablePartyAi, countdownSeconds);
        }

        internal void Start(string opening = TopControlDuty.Opening, int seed = 635, bool enablePartyAi = true,
            int countdownSeconds = PullCountdown.Seconds)
        {
            Duty.Start(opening, seed, result => Assert.That(result.Succeeded, Is.True, result.Message));
            Frames(6);
            if (!Game.ManualPulls)
            {
                Game.Player!.SetPosition(new System.Numerics.Vector3(0, 0, 2));
                return;
            }
            // The panel delegates the player before the countdown. Some openings
            // issue their first movement order within a quarter of a second.
            Assert.That(Game.CanPull, Is.True);
            Runtime.ConfigurePlayerAi(delegatePlayer);
            PullPosition = Game.Player!.Position;
            Assert.That(Game.BeginCountdown(error => Assert.That(error, Is.Null), countdownSeconds), Is.True);
            var count = countdownSeconds * 20 + 3;
            if (enablePartyAi && Game.ActiveScenario is TopRun { IncludesPullCountdown: true } preparing)
            {
                Assert.That(preparing.PullAt, Is.EqualTo(countdownSeconds).Within(.05f));
                Frames(count - 12);
                Assert.That(Game.CountingDown, Is.True);
                Assert.That(preparing.Boss, Is.Null);
                Assert.That(Game.World.Party.LimitBreak.CurrentUnits, Is.Zero);
                Assert.That(Runtime.Results.Any(r => r.HealthAfter < r.HealthBefore), Is.False);
                Frames(12);
            }
            else if (enablePartyAi) Frames(count);
            else
                for (var i = 0; i < count; ++i)
                    Fake.Frame(.05f, dt =>
                    {
                        Game.Tick(dt);
                        foreach (var bot in Game.World.Party.AllMembers().OfType<SimPartyNpc>()) bot.AiEnabled = false;
                        Runtime.Tick();
                    });
            Assert.That(Game.ActiveScenario, Is.InstanceOf<TopRun>());
            Assert.That(CombatTime, Is.InRange(0f, .25f));
            Assert.That(Runtime.PlayerAiEnabled, Is.EqualTo(delegatePlayer));
        }

        internal void Frames(int count)
        {
            for (var i = 0; i < count; i++)
                Fake.Frame(.05f, dt => { Game.Tick(dt); Runtime.Tick(); });
        }

        public void Dispose()
        {
            Game.Leave();
            Frames(3);
            Runtime.Dispose();
            Game.Dispose();
        }
    }

    [TestCase(5, TopControlDuty.StackChasesFire)]
    [TestCase(15, TopControlDuty.FireChasesStack)]
    public void FullOpeningUsesTheChosenCountdownForTheActualFairySummon(int seconds, string opening)
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: opening,
            countdown: true, delegatePlayer: false, countdownSeconds: seconds);
        var game = session.Game;
        Assert.That(game.CountingDown, Is.False);
        Assert.That(game.World.Party.IsBotDriven(game.Player!), Is.False);
        Assert.That(game.Player!.Position, Is.EqualTo(session.PullPosition));
        var scholar = game.World.Party.Get(PartyRole.ShieldHealer)!;
        foreach (var member in game.World.Party.ActiveMembers().Where(game.World.Party.IsBotDriven))
            Assert.That(member.Position.Length(), Is.InRange(12.25f, 13.15f), $"{member} on the opening ring");
        Assert.That(game.World.Children.OfType<SimEnemy>().Count(p => p.IsActive &&
            p.SpawnConfig.PetOwnership is { PetRowId: 6 } pet && pet.OwnerEntityId == scholar.EntityId), Is.EqualTo(1));
        Assert.That(session.Run.Boss, Is.Not.Null);
        Assert.That(session.Run.PullAt, Is.EqualTo(seconds).Within(.05f));
        Assert.That(game.World.Party.LimitBreak.CurrentUnits, Is.Zero);
    }

    [Test]
    public void DelegatedMeleeIsInReachOutsideTheBeetleWhenTheCountdownEnds()
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopControlDuty.StackChasesFire,
            countdown: true, countdownSeconds: 5);
        var game = session.Game;
        var player = game.Player!;
        Assert.That(game.World.Party.IsBotDriven(player), Is.True);
        Assert.That(player.Position.Length(), Is.InRange(12.25f, 13.15f));
        Assert.That(session.Run.Boss!.Health, Is.EqualTo(TopRun.BeetleHealth));
    }

    [Test]
    public void PendingPlayerHitCannotFollowAReplacedBossAndTheNewTargetUsesTheSameClock()
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopControlDuty.StackChasesFire);
        var (game, runtime) = (session.Game, session.Runtime);
        var player = game.Player!;
        var boss = session.Run.Boss!;
        var model = runtime.RoomPlayerModel!;
        var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 75, boss.GameObjectId.Id, SourceSequence: 1);
        runtime.ObserveAccepted(press);
        Assert.That(runtime.Prepare(press)!.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        var remaining = CombatJobActionPolicy.GcdRemaining(model);
        Assert.That(remaining, Is.Positive);
        boss.ApplyDamage(uint.MaxValue, 75, source: game.World.Party.Get(PartyRole.MainTank));
        session.Frames(3);
        Assert.That(game.ActiveScenario, Is.SameAs(session.Run));
        Assert.That(session.Run.InTwins, Is.True);
        Assert.That(runtime.RoomPlayerModel, Is.SameAs(model));
        Assert.That(CombatJobActionPolicy.GcdRemaining(model), Is.InRange(.1, remaining));
        Assert.That(ClientCombatRuntime.ManualEnemies(game.World, player), Is.Empty);
        session.Frames(78);
        var twins = session.Run.Twins!;
        Assert.That(ClientCombatRuntime.ManualEnemies(game.World, player),
            Is.EquivalentTo(new[] { twins.FirstM, twins.FirstF }));
        Assert.That(ClientCombatRuntime.EncounterAutoTarget(session.Run, player, twins.FirstF!.GameObjectId.Id),
            Is.SameAs(twins.FirstF));
        Assert.That(runtime.Results.Any(h => h.SourceEntityId == player.EntityId && h.AppliedDelta > 0), Is.False);
        Assert.That(CombatJobActionPolicy.GcdRemaining(model), Is.Zero.Within(.01));
        Assert.That(model.Faulted, Is.False, model.Failure);
        player.SetPosition(new System.Numerics.Vector3(-4, 0, 2));
        session.Frames(94);
        Assert.That(ClientCombatRuntime.ManualEnemies(game.World, player), Is.EqualTo(new[] { twins.FirstM }));
        Assert.That(ClientCombatRuntime.EncounterAutoTarget(session.Run, player, twins.FirstF.GameObjectId.Id),
            Is.SameAs(twins.FirstM));
        var denied = press with { TargetId = twins.FirstF!.GameObjectId.Id, SourceSequence = 2 };
        runtime.ObserveAccepted(denied);
        runtime.Prepare(denied)!.Commit();
        session.Frames(18);
        Assert.That(runtime.Results.Any(h => h.SourceEntityId == player.EntityId && h.AppliedDelta > 0), Is.False);
        runtime.ConfigurePlayerAi(true);
        session.Frames(95);
        Assert.That(runtime.Results.Where(h => h.SourceEntityId == player.EntityId && h.AppliedDelta > 0)
            .Select(h => h.TargetEntityId).Distinct(), Is.EqualTo(new[] { twins.FirstM!.EntityId }), runtime.PlayerAiStatus);
        Assert.That(runtime.RoomPlayerModel, Is.SameAs(model));
        Assert.That(model.Faulted, Is.False, model.Failure);
    }

    [Test]
    public void AnActualKillingBlowKeepsItsOwnerAndConfirmsOnlyTheHpAboveTheFloor()
    {
        using var session = new Session(health: 10, opening: TopControlDuty.StackChasesFire);
        var runtime = session.Runtime;
        var game = session.Game;
        var model = runtime.RoomPlayerModel!;
        var id = session.Run.Boss!.EntityId;
        runtime.ConfigurePlayerAi(true);
        // A despawned native slot can be reused for a twin. Read the first
        // phase's receipts before the new enemies start receiving attacks.
        for (var frame = 0; frame < 120 && !session.Run.InTwins; ++frame) session.Frames(1);
        Assert.That(session.Run.InTwins, Is.True);
        var hit = runtime.Results.Single(r => r.TargetEntityId == id && r.AppliedDelta > 0);
        Assert.That(hit.AppliedDelta, Is.EqualTo(9));
        Assert.That(hit.HealthAfter, Is.EqualTo(1));
        session.Frames(120);
        Assert.That(runtime.RoomPlayerModel, Is.SameAs(model));
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(runtime.Capture().jobModels.Where(m => !string.IsNullOrEmpty(m.failure)), Is.Empty);
        Assert.That(game.World.Party.AllMembers().All(m => m.IsAlive()), Is.True);
    }

    [Test]
    public void DelegatedCastersUseTheirOwnWeaponsAgainstTheAvailableTarget()
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopControlDuty.HelloWorld,
            delegatePlayer: false);
        var world = session.Game.World;
        var boss = session.Run.Boss!;
        session.Frames(115);
        var autos = session.Runtime.Results.Where(r => r.ActionId == 7 && r.AppliedDelta > 0).ToArray();
        foreach (var caster in world.Party.AllMembers().OfType<SimPartyNpc>().Where(m => m.ClassJob is 24 or 28 or 25))
        {
            var swings = autos.Where(r => r.SourceEntityId == caster.EntityId).ToArray();
            Assert.That(swings, Is.Not.Empty, $"job {caster.ClassJob}");
            Assert.That(swings.All(r => r.TargetEntityId == boss.EntityId), Is.True);
        }
        Assert.That(autos.Any(r => r.SourceEntityId == session.Game.Player!.EntityId), Is.False);
        Assert.That(session.Runtime.Capture().jobModels.Where(m => !string.IsNullOrEmpty(m.failure)), Is.Empty);
    }

    [TestCase(22, 31, 42, 16459, 25748, 25749, 25750, 7384)]
    [TestCase(32, 16, 3632)]
    [TestCase(37, 16, 16139)]
    public void EquippedTankAttacksRollDamageAndKeepOneAttachedHealPerRelease(int job, int seconds, params int[] skills)
    {
        using var session = new Session(job: (byte)job, health: TopRun.BeetleHealth, opening: TopControlDuty.HelloWorld, countdown: true);
        var actions = skills.Select(id => (uint)id).ToArray();
        var captured = new Dictionary<Guid, CombatResolutionResult>();
        // The runtime only retains the latest 64 results across all eight jobs.
        for (var second = 0; second < seconds; ++second)
        {
            session.Frames(20);
            foreach (var hit in session.Runtime.Results.Where(r => actions.Contains(r.ActionId)))
                captured.TryAdd(hit.ExecutionId, hit);
        }
        Assert.That(session.Runtime.Capture().jobModels.Where(m => !string.IsNullOrEmpty(m.failure)), Is.Empty);
        var results = captured.Values;
        var boss = session.Run.Boss!.EntityId;
        foreach (var action in actions)
        {
            var hit = results.FirstOrDefault(r => r.ActionId == action && r.TargetEntityId == boss && r.AppliedDelta > 0);
            Assert.That(hit, Is.Not.Null, $"Missing tank attack {action}");
            if (job != 22) Assert.That(hit!.SourceEntityId, Is.EqualTo(session.Game.Player!.EntityId));
            Assert.That(hit!.FormulaRevision, Is.EqualTo(CombatHitSettlement.Revision), $"Attack {action}");
            Assert.That(hit.CalculationSteps!.Keys, Is.SupersetOf(new[] { "critical", "direct", "medicineMainStatBonus" }));
            Assert.That(hit.HealthBefore - hit.HealthAfter, Is.EqualTo(hit.AppliedDelta));
            var heals = results.Where(r => r.ActionId == action && r.SourceEntityId == hit.SourceEntityId &&
                r.TargetEntityId == hit.SourceEntityId && r.GlobalSequence == hit.GlobalSequence).ToArray();
            Assert.That(heals, Has.Length.EqualTo(1), $"Attack {action}");
            Assert.That(heals[0].NominalAmount, Is.Positive);
            CheckBonus(hit, 2, false);
            CheckBonus(heals[0], 15, true);
        }
    }

    [Test]
    public void NumericalPullUsesCurrentPartyAndKeepsOneModelThroughHandover()
    {
        using var session = new Session();
        var (runtime, game) = (session.Runtime, session.Game);
        var player = game.Player!;
        var boss = session.Run.Boss!;
        var gear = session.Duty.PracticeEquipment(22)!;
        var model = runtime.RoomPlayerModel!;
        Assert.That(gear.Sync, Is.EqualTo(CombatJobSync.Level90Item635V1));
        Assert.That(runtime.OwnsJobState, Is.True);
        Assert.That(gear.ConfiguredPartyJobs, Has.Count.EqualTo(8));
        Assert.That(model.BaseNumericProfile, Is.EqualTo(gear.Attributes.Numeric));
        Assert.That(player.MaxHealth, Is.EqualTo(gear.Practice.MaxHealth));
        Assert.That(model.Snapshot.GetProperty("level").GetInt32(), Is.EqualTo(90));
        Assert.That(runtime.Capture().profileScope, Does.Contain("635").And.Not.Contain("605"));
        Assert.That(runtime.Capture().weaponDamage, Is.EqualTo(126));
        Assert.That(runtime.Capture().jobModels, Has.Length.EqualTo(8));
        foreach (var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>())
            Assert.That(bot.MaxHealth, Is.EqualTo(CombatGear635.For(bot.ClassJob, gear.ConfiguredPartyJobs!).Practice.MaxHealth));

        var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 75, boss.GameObjectId.Id, SourceSequence: 1);
        Assert.That(runtime.OwnsAction(press), Is.True);
        runtime.ObserveAccepted(press);
        var prepared = runtime.Prepare(press)!;
        Assert.That(prepared.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned), model.Failure);
        Assert.That(prepared.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        session.Frames(22);
        var hit = runtime.Results.Single(h => h.SourceEntityId == player.EntityId && h.ActionId == 75 && h.AppliedDelta > 0);
        Assert.That(hit.TargetEntityId, Is.EqualTo(boss.EntityId));
        Assert.That(hit.HealthBefore - hit.HealthAfter, Is.EqualTo(hit.AppliedDelta));
        Assert.That(model.Faulted, Is.False, model.Failure);
        var remaining = CombatJobActionPolicy.GcdRemaining(model);
        Assert.That(remaining, Is.Positive);
        runtime.ConfigurePlayerAi(true);
        Assert.That(CombatJobActionPolicy.GcdRemaining(model), Is.EqualTo(remaining));
        session.Frames(92);
        runtime.ConfigurePlayerAi(false);
        Assert.That(runtime.RoomPlayerModel, Is.SameAs(model));
        Assert.That(model.SettledDirectHits, Is.GreaterThan(1), runtime.PlayerAiStatus + model.Failure);
        Assert.That(runtime.Results.Any(h => h.TargetEntityId == boss.EntityId && h.SourceEntityId != player.EntityId &&
            h.AppliedDelta > 0), Is.True, "No party member attacked the active boss.");

        session.Start();
        Assert.That(session.Run.Boss, Is.Not.SameAs(boss));
        Assert.That(boss.IsActive, Is.False);
        Assert.That(runtime.RoomPlayerModel, Is.Not.SameAs(model));
        Assert.That(runtime.RoomPlayerModel!.SettledDirectHits, Is.Zero);
        Assert.That(runtime.Results.Any(h => h.TargetEntityId == boss.EntityId), Is.False);
        game.Leave();
        session.Frames(3);
        Assert.That(runtime.OwnsJobState, Is.False);
        Assert.That(game.World.PrepareEnemyDamageAbsorption, Is.Null);
        Assert.That(session.Fake.BattleCharas.Player.MaxHealth, Is.EqualTo(150000));
        Assert.That(session.Fake.BattleCharas.Player.Level, Is.EqualTo(90));
    }

    [Test]
    public void UntargetableAndUnrelatedActorsCannotReceiveManualDamage()
    {
        using var session = new Session();
        var (game, runtime) = (session.Game, session.Runtime);
        var boss = session.Run.Boss!;
        var other = game.World.SpawnEnemy(new(TopConstants.BNpcBaseId.OmegaBeetle, TopConstants.BNpcNameId.OmegaBeetle,
            Level: 90, Targetable: true, MaxHealth: FixtureHp))!;
        var encounter = (ICombatEncounter90)session.Run;
        Assert.That(encounter.QuoteDamage(game.Player!, other).State, Is.EqualTo(CombatDamageAdmissionState.Denied));
        Assert.That(ClientCombatRuntime.ManualEnemies(game.World, game.Player!), Is.EqualTo(new[] { boss }));
        boss.SetTargetable(false);
        Assert.That(encounter.PreferredTarget(game.Player!), Is.Null);
        Assert.That(ClientCombatRuntime.ManualEnemies(game.World, game.Player!), Is.Empty);
        var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 75, other.GameObjectId.Id, SourceSequence: 7);
        runtime.ObserveAccepted(press);
        runtime.Prepare(press)!.Commit();
        runtime.ConfigurePlayerAi(true);
        session.Frames(64);
        Assert.That(other.Health, Is.EqualTo(FixtureHp));
        Assert.That(runtime.RoomPlayerModel!.SettledDirectHits, Is.Zero);
        Assert.That(runtime.RoomPlayerModel.Faulted, Is.False);
        boss.SetTargetable(true);
        session.Frames(64);
        Assert.That(runtime.RoomPlayerModel.SettledDirectHits, Is.Positive);
        Assert.That(other.Health, Is.EqualTo(FixtureHp));
    }

    [Test]
    public void MechanicsOnlyRunDoesNotClaimEvenAMatchingLevel()
    {
        using var session = new Session(22, null);
        Assert.That(session.Runtime.OwnsJobState, Is.False);
        Assert.That(session.Duty.PracticeEquipment(22), Is.Null);
        Assert.That(session.Fake.BattleCharas.Player.MaxHealth, Is.EqualTo(150000));
        Assert.That(session.Game.World.PrepareEnemyDamageAbsorption, Is.Null);
        Assert.That(session.Runtime.Results, Is.Empty);
    }

    [Test]
    public void RestartAfterAnInPlaceTransitionRestoresTheSelectedRouteAndReplacesTheOldPartyClock()
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopControlDuty.FireChasesStack);
        var game = session.Game;
        var run = session.Run;
        var model = session.Runtime.RoomPlayerModel;
        run.Boss!.ApplyDamage(uint.MaxValue, 75, source: game.World.Party.Get(PartyRole.MainTank));
        session.Frames(83);
        Assert.That(session.Duty.CurrentPhaseId, Is.EqualTo(TopControlDuty.Twins));
        var (oldM, oldF) = (run.Twins!.FirstM!, run.Twins.FirstF!);
        Assert.That(oldM.Targetable && oldF.Targetable, Is.True);
        session.Duty.Restart(772, result => Assert.That(result.Succeeded, Is.True, result.Message));
        session.Frames(6);
        Assert.That(session.Duty.CurrentPhaseId, Is.EqualTo(TopControlDuty.FireChasesStack));
        Assert.That(session.Run, Is.Not.SameAs(run));
        Assert.That(session.Run.Route, Is.EqualTo(run.Route));
        Assert.That(session.Run.StartsAtPantokrator || session.Run.InTwins, Is.False);
        Assert.That(session.Run.Boss!.Health, Is.EqualTo(TopRun.BeetleHealth));
        Assert.That(run.Twins, Is.Null);
        Assert.That(oldM.IsActive || oldF.IsActive, Is.False);
        Assert.That(session.Runtime.RoomPlayerModel, Is.Not.SameAs(model));
        Assert.That(game.World.Party.LimitBreak.CurrentUnits, Is.Zero);
        Assert.That(game.World.SimEvents.Meter.Capture(game.Events.Elapsed).rows.Sum(r => r.damage), Is.Zero);
    }

    [Test]
    public void RestartAndLeaveDiscardTheFinalPhaseBuffsClockAndGauge()
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopControlDuty.P6);
        var game = session.Game;
        var original = session.Run;
        var oldModel = session.Runtime.RoomPlayerModel;
        var boss = original.Boss!;
        session.Runtime.ConfigurePlayerAi(true);
        session.Frames(300);
        Assert.That(original.P6!.Breaks.Count, Is.EqualTo(1));
        Assert.That(game.Player!.HasStatus(TopConstants.StatusId.BrilliantDynamis), Is.True);
        Assert.That(game.World.Party.LimitBreak.FilledBars, Is.LessThan(3));
        session.Start(TopControlDuty.P6);
        Assert.That(session.Run, Is.Not.SameAs(original));
        Assert.That(session.Runtime.RoomPlayerModel, Is.Not.SameAs(oldModel));
        Assert.That(original.P6, Is.Null);
        Assert.That(boss.IsActive, Is.False);
        Assert.That(session.Run.P6!.Breaks, Is.Empty);
        Assert.That(game.World.Party.LimitBreak.FilledBars, Is.EqualTo(3));
        foreach (var member in game.World.Party.AllMembers())
        {
            Assert.That(member.HasStatus(TopConstants.StatusId.BrilliantDynamis), Is.False);
            Assert.That(member.FindStatus(TopConstants.StatusId.QuickeningDynamis)?.Stacks, Is.EqualTo(3));
        }
        session.Frames(70);
        Assert.That(session.Run.P6.Breaks, Is.Empty);
        Assert.That(session.Run.Boss!.IsAlive(), Is.True);
        game.Leave();
        session.Frames(3);
        Assert.That(session.Runtime.OwnsJobState, Is.False);
        Assert.That(game.World.Party.LimitBreakEncounter, Is.Null);
        Assert.That(game.World.Party.LimitBreak.PassiveGenerationEnabled, Is.False);
        Assert.That(session.Fake.BattleCharas.Player.MaxHealth, Is.EqualTo(150000));
    }

    [Test, Explicit("Full model-clock playback for the local i635 party.")]
    public void DefaultPartyCanReachTwinsWithoutInjectedDamage() =>
        Playback(TopControlDuty.StackChasesFire, 635, 135, run => run.InTwins);

    [Test]
    public void DelegatedSecondMeleeReturnsFromTheTowerWithoutInterceptingTheThirdBlaster()
    {
        using var session = new Session(34, TopRun.BeetleHealth, TopControlDuty.StackChasesFire,
            seed: 18902930, countdown: true);
        var game = session.Game;
        var player = game.Player!;
        var model = session.Runtime.RoomPlayerModel!;
        Assert.That(player.Role, Is.EqualTo(PartyRole.MeleeDpsB));
        Assert.That(game.World.Party.IsBotDriven(player), Is.True);
        var run = session.Run;
        var state = run.State!;
        Assert.That(state.Loop.Pair(2).Contains(player.Role), Is.True);
        foreach (var wave in state.Waves)
        {
            for (var frame = 0; frame < 600 && session.CombatTime < wave.BlasterAt - .1f &&
                !game.Paused && game.ActiveScenario == run; ++frame)
                session.Frames(1);
            Assert.That(session.CombatTime, Is.InRange(wave.BlasterAt - .1f, wave.BlasterAt));
            var holders = game.World.Children.OfType<SimTether>()
                .Where(t => t.IsActive && t.TetherId == TopConstants.TetherId.PassableTether)
                .Select(t => ((ISimPartyMember)t.A!).Role).ToArray();
            var pair = state.Loop.Pair(wave.TetherNumber);
            Assert.That(holders, Is.EquivalentTo(new[] { pair.First, pair.Second }), $"Wave {wave.Index + 1}");
            if (wave.Index == 2)
                Assert.That(holders, Is.EquivalentTo(new[] { PartyRole.MainTank, PartyRole.ShieldHealer }));
        }
        session.Frames(32);
        Assert.That(game.World.Party.AllMembers().All(m => m.IsAlive()), Is.True);
        Assert.That(model.SettledDirectHits, Is.Positive);
        Assert.That(model.Faulted, Is.False, model.Failure);
    }

    [TestCase(TopControlDuty.PantokratorStack, 6)]
    [TestCase(TopControlDuty.PantokratorFire, 6)]
    [TestCase(TopControlDuty.HelloWorld, 4)]
    [TestCase(TopControlDuty.P4, 4)]
    public void DirectStartBringsTheDelegatedMeleeIntoRangeBeforeTheFirstAssignments(string opening, int south)
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: opening, countdown: true);
        var player = session.Game.Player!;
        session.Frames(80);
        Assert.That(System.Numerics.Vector3.Distance(player.Position, new(0, 0, south)), Is.LessThan(.6f));
        Assert.That(CombatAttackTarget.InRange(player, session.Run.Boss!, 3), Is.True);
        Assert.That(session.Runtime.Results.Any(hit => hit.SourceEntityId == player.EntityId &&
            hit.TargetEntityId == session.Run.Boss!.EntityId && hit.AppliedDelta > 0), Is.True, session.Runtime.PlayerAiStatus);
    }

    [TestCase(TopControlDuty.PantokratorStack)]
    [TestCase(TopControlDuty.PantokratorFire)]
    [TestCase(TopControlDuty.HelloWorld)]
    [TestCase(TopControlDuty.P4)]
    [TestCase(TopControlDuty.Monitors)]
    public void DirectStartLeavesAPlayerWhoDeclinedDelegationInControl(string opening)
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: opening, countdown: true, delegatePlayer: false);
        var player = session.Game.Player!;
        session.Frames(80);
        Assert.That(session.Game.World.Party.IsBotDriven(player), Is.False);
        Assert.That(player.Position, Is.EqualTo(session.PullPosition));
        Assert.That(player.MoveDestination, Is.Null);
        Assert.That(player.HoldingAiFacing, Is.False);
        Assert.That(((ICombatEncounter90)session.Run).HoldsPosition(player), Is.False);
        var hits = session.Runtime.Results.Where(h => h.TargetEntityId == session.Run.Boss!.EntityId && h.AppliedDelta > 0);
        Assert.That(hits, Is.Not.Empty);
        Assert.That(hits.Any(h => h.SourceEntityId == player.EntityId), Is.False);
    }

    [TestCase(TopControlDuty.Monitors)]
    [TestCase(TopControlDuty.P4)]
    public void DelayedSpawnKeepsTheOpeningHealthAndReservesLimitBreak(string opening)
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: opening,
            countdown: true, spawnDelay: 4);
        session.Frames(100);
        var run = session.Run;
        var start = opening == TopControlDuty.Monitors ? TopRun.MonitorHealth : TopRun.P4Health;
        Assert.That(run.Boss!.Health, Is.InRange(2u, start - 1));
        Assert.That(session.Game.World.Party.LimitBreak.FilledBars, Is.EqualTo(3));
        foreach (var member in session.Game.World.Party.ActiveMembers())
            Assert.That(session.Game.World.Party.LimitBreakEncounter!.AssignedLimitBreak(member), Is.Null);
    }

    [Test]
    public void HelloWorldAllowsAStationaryDiveButProtectsAnOutsideTowerAndTheNextDeparture()
    {
        using var session = new Session(22, TopRun.BeetleHealth, TopControlDuty.HelloWorld, countdown: true);
        var player = session.Game.Player!;
        var target = session.Run.Boss!;
        ICombatEncounter90 encounter = session.Run;
        session.Frames(190);
        var now = session.Game.World.Events.Elapsed;
        var contact = target.HitboxRadius + player.HitboxRadius;
        bool Blocked(uint id, float? departure = null) =>
            CombatNavigationActions.BlocksTargetedGapCloser(id, true, player.Position, player.HitboxRadius,
                target.Position, target.HitboxRadius, null, encounter.HoldsPosition(player, target), departure, now);
        var direction = System.Numerics.Vector3.UnitX;
        player.SetPosition(target.Position + direction * (contact - .1f));
        Assert.That(encounter.HoldsPosition(player), Is.True);
        Assert.That(Blocked(16480), Is.False);
        Assert.That(Blocked(96), Is.False);
        Assert.That(Blocked(16480, now + 1.5f), Is.True);
        player.SetPosition(target.Position + direction * (contact + .5f));
        Assert.That(Blocked(16480), Is.True);
        Assert.That(Blocked(96), Is.True);
    }

    [Test]
    public void DelegatedPlayerReceivesTheOpeningMonitorOrderBeforeTheFirstAttack()
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopControlDuty.Monitors, countdown: true);
        var player = session.Game.Player!;
        var monitors = session.Run.Monitors!;
        var planned = TopMonitorsAi.Fixed(monitors.State)[player.Role];
        ICombatEncounter90 encounter = session.Run;
        session.Frames(6);
        // The first order keeps melee on the inner approach until the
        // final spread at 6.35 s. Check that second destination below.
        var approach = planned.Point.Length() > 14 ? System.Numerics.Vector2.Normalize(planned.Point) * 14 : planned.Point;
        Assert.That(player.MoveDestination, Is.EqualTo(new System.Numerics.Vector3(approach.X, 0, approach.Y)));
        session.Frames(188);
        foreach (var (role, spot) in TopMonitorsAi.Fixed(monitors.State))
        {
            var member = session.Game.World.Party.Get(role)!;
            Assert.That(encounter.HoldsPosition(member), Is.True, role.ToString());
            Assert.That(encounter.HoldsPosition(member, session.Run.Boss!), Is.True, role.ToString());
            Assert.That(System.Numerics.Vector2.Distance(new(member.Position.X, member.Position.Z), spot.Point),
                Is.LessThan(.1f), role.ToString());
            if (spot.Facing is { } facing)
                Assert.That(MathF.IEEERemainder(member.Rotation - facing, MathF.Tau), Is.Zero.Within(.02f), role.ToString());
        }
        session.Frames(22);
        Assert.That(monitors.Targets, Is.EquivalentTo(Enum.GetValues<PartyRole>()));
        Assert.That(session.Game.World.Party.AllMembers().Any(encounter.HoldsPosition), Is.False);
        Assert.That(session.Game.World.Party.AllMembers().All(m => m.IsAlive()), Is.True);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void MonitorSnapshotRespectsControlAfterALastFrameTurnTowardTheBoss(bool delegated)
    {
        // MT, BRD and RPR have right monitors. The second holder must face west.
        using var session = new Session(39, TopRun.BeetleHealth, TopControlDuty.Monitors, 975, countdown: true);
        var player = session.Game.Player!;
        var monitors = session.Run.Monitors!;
        Assert.That(player.Role, Is.EqualTo(PartyRole.MeleeDpsB));
        Assert.That(monitors.State.Loading.Keys, Is.EqualTo(new[] { PartyRole.MainTank, PartyRole.PhysRangedDps, player.Role }));
        Assert.That(monitors.State.Loading.Values, Is.All.EqualTo(TopConstants.StatusId.PlayerMonitorRight));
        session.Frames(195);
        Assert.That(monitors.Elapsed, Is.InRange(9.7f, TopMonitors.FireAt - .05f));
        Assert.That(player.Rotation, Is.EqualTo(-MathF.PI / 2).Within(.02f));
        if (!delegated) session.Runtime.ConfigurePlayerAi(false);
        var toBoss = session.Run.Boss!.Position - player.Position;
        var facing = MathF.Atan2(toBoss.X, toBoss.Z);
        for (var frame = 0; frame < 10 && monitors.Targets.Count == 0; ++frame)
        {
            session.Fake.BattleCharas.Player.Rotation = facing;
            session.Frames(1);
        }
        Assert.That(monitors.Targets, Has.Count.EqualTo(8));
        if (delegated)
        {
            Assert.That(monitors.Targets, Is.EquivalentTo(Enum.GetValues<PartyRole>()));
            Assert.That(monitors.Targets.TakeLast(2), Is.EquivalentTo(new[] { PartyRole.MainTank, PartyRole.RegenHealer }));
        }
        else
        {
            Assert.That(player.Rotation, Is.EqualTo(facing).Within(.02f));
            Assert.That(monitors.Targets.Distinct().Count(), Is.LessThan(8));
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void OnlyADelegatedScholarPreparesTheFirstWaveCannonShieldDuringReboot(bool delegated)
    {
        using var session = new Session(28, TopRun.BeetleHealth, TopControlDuty.Monitors,
            countdown: true, delegatePlayer: delegated);
        var scholar = session.Game.Player!;
        var party = session.Game.World.Party;
        var effects = session.Fake.BattleCharas.ActionEffects;
        var first = effects.Count;
        session.Run.Boss!.ApplyDamage(uint.MaxValue, 75, source: party.Get(PartyRole.MainTank));
        session.Frames(138);
        Assert.That(session.Run.Phase, Is.SameAs(TopZone.P4));
        Assert.That(session.Run.Boss.Targetable, Is.False);
        Assert.That(effects.Skip(first).Count(e => e.Source == scholar.EntityId && e.Effect.ActionId == 186),
            Is.EqualTo(delegated ? 1 : 0));
        Assert.That(party.ActiveMembers().Count(m => m.FindStatus(297, scholar.GameObjectId) is { RemainingTime: > 16 }),
            Is.EqualTo(delegated ? 8 : 0));
    }

    [Test, Explicit("The isolated Program Loop exercise ends with the fourth round.")]
    public void DefaultPartyCanFinishLoopWithoutInjectedDamage()
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopControlDuty.Opening,
            seed: 635, countdown: true);
        session.Frames(20 * 65);
        Assert.That(session.Run.Boss, Is.Not.Null);
        Assert.That(session.Run.Boss!.Targetable, Is.False);
        Assert.That(session.Game.Status, Is.EqualTo(SessionStatus.Succeeded),
            $"Last event due at {session.Game.Events.LastDue:F2}");
        Assert.That(session.Game.World.Party.AllMembers().All(m => m.IsAlive()), Is.True);
        session.Frames(40);
        foreach (var member in session.Game.World.Party.AllMembers())
        {
            Assert.That(member.HasStatus(TopConstants.StatusId.HPPenalty), Is.False);
            Assert.That(member.MaxHealth, Is.GreaterThan(50000));
        }
    }

    [Test, Explicit("Start at Pantokrator with the first route and fresh job clocks.")]
    public void DefaultPartyCanStartAtPantokratorStackWithoutInjectedDamage() =>
        Playback(TopControlDuty.PantokratorStack, 635, 70, run => run.InTwins);

    [Test, Explicit("Start at Pantokrator with the other route and fresh job clocks.")]
    public void DefaultPartyCanStartAtPantokratorFireWithoutInjectedDamage() =>
        Playback(TopControlDuty.PantokratorFire, 635, 70, run => run.InTwins);

    [Test, Explicit("Independent twin opening with fresh level-90 job states.")]
    public void DefaultPartyCanReachIntermissionFromTwinsWithoutInjectedDamage() =>
        Playback(TopControlDuty.Twins, 635, 155, run => run.Phase == TopZone.P3, checkP2Effects: true);

    [Test, Explicit("Carry the twin and intermission cooldowns through all four Hello World rounds.")]
    public void DefaultPartyCanCarryTwinsIntoMonitorsWithoutInjectedDamage() =>
        Playback(TopControlDuty.Twins, 635, 330, run => run.Monitors != null || run.Phase == TopZone.P4);

    [TestCase(TopControlDuty.Twins, 635)]
    [TestCase(TopControlDuty.StackChasesFire, 635)]
    [TestCase(TopControlDuty.FireChasesStack, 71)]
    [Explicit("Carry real job recasts and the earned LB gauge through both P3 burst windows.")]
    public void DefaultPartyReopensTwiceAndReservesLimitBreakUnlessTheTwinsNeedIt(string opening, int seed) =>
        Playback(opening, seed, 470, run => run.Phase == TopZone.P4, checkP2Effects: true, checkReopeners: true);

    [Test, Explicit("One party, no target or job state resets between phases.")]
    public void DefaultPartyCanReachIntermissionWithoutInjectedDamage() =>
        Playback(TopControlDuty.StackChasesFire, 635, 285, run => run.Phase == TopZone.P3);

    [Test, Explicit("One level-90 party from Hello World through the damage floor.")]
    public void DefaultPartyCanReachRebootWithoutInjectedDamage() =>
        Playback(TopControlDuty.HelloWorld, 635, 165, run => run.Phase == TopZone.P4);

    [Test, Explicit("The intermission start must preserve the original party through Hello World and monitors.")]
    public void DefaultPartyCanStartAtIntermissionWithoutInjectedDamage() =>
        Playback(TopControlDuty.Intermission, 635, 205, run => run.Phase == TopZone.P4);

    [Test, Explicit("The fixed monitor opening uses the observed remaining HP and a fresh party.")]
    public void DefaultPartyCanStartAtMonitorsWithoutInjectedDamage() =>
        Playback(TopControlDuty.Monitors, 635, 30, run => run.Phase == TopZone.P4);

    [Test, Explicit("Blue Screen must resolve with damage from the selected lineup.")]
    public void DefaultPartyCanPassBlueScreenWithoutInjectedDamage() =>
        Playback(TopControlDuty.P4, 635, 65, run => run.Phase == TopZone.P5);

    [Test, Explicit("Keep the real P4 cooldowns through the first Run hit and recovery in Delta.")]
    public void DefaultPartyCanCarryBlueScreenIntoDeltaWithoutInjectedDamage() =>
        Playback(TopControlDuty.P4, 635, 110,
            run => run.P5 is { Active: TopP5DeltaScenario, SegmentElapsed: >= 13 });

    [Test, Explicit("Carry P4 cooldowns and the actual LB gauge through all three Run hits and Blind Faith.")]
    public void DefaultPartyCanCarryBlueScreenIntoBlindFaithWithoutInjectedDamage() =>
        Playback(TopControlDuty.P4, 635, 365, run => run.P5?.Passed == true);

    [Test, Explicit("Carry the real gauge and Dynamis through the first Alpha Omega tank limit break.")]
    public void DefaultPartyCanCarryBlueScreenIntoCosmoMemoryWithoutInjectedDamage() =>
        Playback(TopControlDuty.P4, 635, 435, run => run.P6 is { Opened: true, Elapsed: >= 15, Breaks.Count: 1 });

    [Test, Explicit("Keep the four Solar Ray assignments and real tank cooldowns through both Wild Charges.")]
    public void DefaultPartyCanCarryBlueScreenThroughBothWildChargesWithoutInjectedDamage() =>
        Playback(TopControlDuty.P4, 635, 555, run => run.P6 is { Opened: true, Elapsed: >= 128 });

    [Test, Explicit("Keep the P4 party, healing and tank cooldowns through the final Alpha Omega damage check.")]
    public void DefaultPartyCanCarryBlueScreenToFinalEnrageWithoutInjectedDamage() =>
        Playback(TopControlDuty.P4, 635, 695, run => run.P6?.Cleared == true);

    [Test, Explicit("Keep the monitor opening's actual gauge, party and recasts through all three P4 stacks.")]
    public void DefaultPartyCanCarryMonitorsIntoBlueScreenWithoutInjectedDamage() =>
        Playback(TopControlDuty.Monitors, 635, 95, run => run.Phase == TopZone.P5);

    [Test, Explicit("Carry healer cooldowns, MP, shields and incoming damage from Hello World through Blue Screen.")]
    public void DefaultPartyCanCrossRebootWithoutInjectedDamage() =>
        Playback(TopControlDuty.HelloWorld, 635, 230, run => run.Phase == TopZone.P5);

    [Test, Explicit("Four pairs of Solar Rays and all four transfers on the original job clocks.")]
    public void DefaultPartyCanPassBlindFaithWithoutInjectedDamage() =>
        Playback(TopControlDuty.P5, 635, 290, run => run.P5?.Passed == true);

    [Test, Explicit("Carry the MLM strategy across all three Runs on the same party and job clocks.")]
    public void DefaultPartyCanPassMlmBlindFaithWithoutInjectedDamage() =>
        Playback(TopControlDuty.P5, 635, 290, run => run.P5?.Passed == true, mlm: true);

    [Test, Explicit("Carry the four MLM transfers, party cooldowns and limit gauge into the final kill.")]
    public void DefaultPartyCanFinishFromMlmDynamisWithoutInjectedDamage() =>
        Playback(TopControlDuty.P5, 635, 620, run => run.P6?.Cleared == true, mlm: true);

    [Test, Explicit("Carry the selected healing bonus and all four MLM transfers from Dynamis into P6.")]
    public void ConfiguredPartyCanFinishFromMlmDynamisWithoutInjectedDamage() =>
        Playback(TopControlDuty.P5, 635, 620, run => run.P6?.Cleared == true, mlm: true,
            bonuses: new() { damagePercent = 2, healingPercent = 30 });

    [Test, Explicit("Check the same configured bonuses and job clocks through all six phases with MLM.")]
    public void ConfiguredPartyCanFinishFromMlmOpeningWithoutInjectedDamage() =>
        Playback(TopControlDuty.StackChasesFire, 635, 1200, run => run.P6?.Cleared == true, mlm: true,
            bonuses: new() { damagePercent = 3, healingPercent = 30 });

    [Test, Explicit("Alpha Omega, including eight meteors and both Magic Numbers, on the original job clocks.")]
    public void DefaultPartyCanDefeatAlphaOmegaWithoutInjectedDamage() =>
        Playback(TopControlDuty.P6, 635, 275, run => run.P6?.Cleared == true);

    [Test, Explicit("One i635 party, gauge and job clocks from the first pull to Alpha Omega's defeat.")]
    public void DefaultPartyCanFinishFromOpeningWithoutInjectedDamage() =>
        Playback(TopControlDuty.StackChasesFire, 635, 1200, run => run.P6?.Cleared == true);

    [Test, Explicit("The alternate Pantokrator route must also reach the final kill without a phase reset.")]
    public void DefaultPartyCanFinishFromReverseOpeningWithoutInjectedDamage() =>
        Playback(TopControlDuty.FireChasesStack, 635, 1200, run => run.P6?.Cleared == true);

    private static void TraceVitals(Session session, HashSet<(uint Source, uint Action, uint Sequence)>? paired = null)
    {
        if (Environment.GetEnvironmentVariable("MONIQI_TOP_SUPPORT_TRACE") != "1") return;
        var game = session.Game;
        var run = session.Run;
        var members = game.World.Party.FilledSlots().Select(slot =>
            $"{(int)slot.role}={slot.member.Health}+{slot.member.ConfirmedShieldHp}" +
            $"[{string.Join(',', slot.member.ActiveStatusSnapshot.Select(s => s.StatusId).Where(id => id is 74 or 77 or 82 or 87 or 89 or 409 or 1191 or 1218 or 1362 or 1457 or 1873 or 1934 or 2674 or 2675 or 2678 or 2679 or 2708 or 2711 or 299 or 297 or 1917 or 3401))}]");
        TestContext.Progress.WriteLine($"Vitals {game.Events.Elapsed:F1} {run.Phase.Name} " +
            $"{string.Join(',', run.Boss?.ActiveStatusSnapshot.Select(s => s.StatusId) ?? [])} {string.Join(' ', members)}");
        if (Environment.GetEnvironmentVariable("MONIQI_TOP_RESOURCE_TRACE") is { Length: > 0 } selected)
        {
            var effects = game.World.Party.FilledSlots().Select(slot =>
                $"{(int)slot.role}=" + string.Join(',', slot.member.ActiveStatusSnapshot
                    .Where(s => s.StatusId is 141 or 786 or 2216 or 2217 or 2218 or 2964)
                    .Select(s => s.StatusId == 2964 ? $"{s.StatusId}x{s.Stacks}" : $"{s.StatusId}")));
            TestContext.Progress.WriteLine($"Buffs {game.Events.Elapsed:F1} {run.Phase.Name} {string.Join(' ', effects)}");
            if (run.Boss is { Targetable: true } boss)
                TestContext.Progress.WriteLine($"Window {game.Events.Elapsed:F1} {run.Phase.Name} {boss.Health} " +
                    $"{((ICombatEncounter90)run).TargetWindowRemaining(boss):F2} " +
                    $"{boss.EstimatedTargetableSeconds(game.World.DamageContext, game.Events.Elapsed):F2}");
            foreach (var job in session.Runtime.Capture().jobModels)
                if (selected.Split(',').Contains(job.job))
                    TestContext.Progress.WriteLine($"Gauge {game.Events.Elapsed:F1} {job.job} {job.resources} / {job.cooldowns}");
        }
        if (run.Twins is { Elapsed: >= 48 and < 70 } synergy)
            TestContext.Progress.WriteLine($"Regroup {synergy.Elapsed:F1} " + string.Join(' ',
                game.World.Party.FilledSlots().Select(s =>
                    $"{(int)s.role}={s.member.Position.X:F1},{s.member.Position.Z:F1}")));
        if (run.P5 is { Elapsed: >= 72 and < 79 or >= 166 and < 174 or >= 250 and < 258 } phase)
            TestContext.Progress.WriteLine($"Return {phase.Elapsed:F1} " + string.Join(' ',
                game.World.Party.FilledSlots().Where(s => s.member.Proxy?.ClassJob is 19 or 21 or 22 or 34).Select(s =>
                    $"{(int)s.role}={s.member.Position.X:F1},{s.member.Position.Z:F1}/{s.member.NeedsCastTravel}")));
        if (paired != null && run.Twins is { Elapsed: >= 84.1f and < 91.1f } twins)
        {
            paired.UnionWith(TwinHits(session, twins));
            TestContext.Progress.WriteLine($"Twin hits {twins.Elapsed:F1} " +
                string.Join(' ', paired.Select(hit => $"{hit.Action}/{hit.Sequence}")));
        }
        if (run.Twins != null || run.HelloWorld != null || run.P4 != null || run.P5 != null || run.P6 != null)
            TestContext.Progress.WriteLine($"Healers {game.Events.Elapsed:F1} {run.P5?.Elapsed ?? run.HelloWorld?.Elapsed:F2} " + string.Join(' ',
                game.World.Party.FilledSlots().Where(s => s.member.Proxy?.ClassJob is 24 or 28).Select(s =>
                    $"{s.member.Proxy!.ClassJob}={s.member.Proxy.Mana}mp/{s.member.Proxy.CastActionId}@{s.member.Position.X:F1},{s.member.Position.Z:F1}")));
    }

    private static void Playback(string opening, int seed, int seconds, Func<TopRun, bool> reached,
        bool checkP2Effects = false, bool mlm = false, AiBonusSettings? bonuses = null, bool checkReopeners = false)
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: opening, seed: seed, countdown: true,
            configureParty: _ =>
            {
                Plugin.Config.TopP5Mlm = mlm;
                if (bonuses != null) Plugin.Config.SaveAiBonuses(bonuses);
            });
        var game = session.Game;
        var run = session.Run;
        Assert.That(run.P5Strategy, Is.EqualTo(mlm ? TopP5Strategy.Mlm : TopP5Strategy.Standard));
        var model = session.Runtime.RoomPlayerModel!;
        var party = game.World.Party;
        var issues = new List<string>();
        var phases = new List<string> { run.Phase.Name };
        Dictionary<SimCharacter, SimStatus?>? transfers = null;
        uint? blueHp = null, blindHp = null;
        var carried = false;
        var traceSupport = Environment.GetEnvironmentVariable("MONIQI_TOP_SUPPORT_TRACE") == "1";
        var traceDamage = Environment.GetEnvironmentVariable("MONIQI_TOP_DAMAGE_TRACE") == "1";
        var tracedHits = new HashSet<Guid>();
        var paired = new HashSet<(uint Source, uint Action, uint Sequence)>();
        var damageSeats = party.FilledSlots().ToDictionary(s => s.member.EntityId, s => (int)s.role);
        var reopeners = checkReopeners ? new ReopenerChecks() : null;
        if (traceSupport)
            game.World.EnemyDamageConfirmed += confirmations =>
            {
                foreach (var hit in confirmations)
                    if (damageSeats.TryGetValue(hit.Target.EntityId, out var seat))
                        TestContext.Progress.WriteLine($"Taken {hit.WorldTime:F2} {run.Phase.Name} {seat} {hit.ActionId} " +
                            $"{hit.BeforeMitigation} {hit.BeforePartyDefense} {hit.ShieldAbsorbed} " +
                            $"{hit.HealthBefore} {hit.HealthAfter}");
            };
        TestContext.Progress.WriteLine($"Opening {opening}, seed {seed}, P5 {run.P5Strategy}, " +
            $"AI damage +{Plugin.Config.AiDamageBonusPercent}%, healing +{Plugin.Config.AiHealingBonusPercent}%");
        game.PartyMemberKilled += (role, cause, _, _) => issues.Add($"{game.Events.Elapsed:F2} {role} {cause}");
        game.MechanicFailed += issue => issues.Add($"{game.Events.Elapsed:F2} {issue}");
        for (var second = 1; second <= seconds && !reached(run) && !game.Paused && issues.Count == 0; ++second)
        {
            for (var frame = 0; frame < 20; ++frame)
            {
                session.Frames(1);
                reopeners?.Observe(session);
                if (frame == 0) TraceVitals(session, paired);
                if (run.P6?.Cleared == true || game.Paused || issues.Count != 0) break;
            }
            var transitioned = phases[^1] != run.Phase.Name;
            if (traceSupport)
            {
                var hits = session.Runtime.Results.Where(h => h.HealthAfter < h.HealthBefore &&
                    damageSeats.ContainsKey(h.SourceEntityId) && tracedHits.Add(h.ExecutionId)).ToArray();
                TestContext.Progress.WriteLine($"Hits {game.Events.Elapsed:F1} {run.Phase.Name} " +
                    string.Join(" ", hits.Select(h =>
                        $"{damageSeats[h.SourceEntityId]}/{h.ActionId}/{h.AppliedDelta}")));
                if (traceDamage)
                    foreach (var hit in hits)
                        if (hit.CalculationSteps is { } steps)
                            TestContext.Progress.WriteLine($"Roll {game.Events.Elapsed:F1} {run.Phase.Name} " +
                                $"{damageSeats[hit.SourceEntityId]} {hit.ActionId} {hit.NominalAmount} " +
                                string.Join(" ", steps.Where(p => p.Key.StartsWith("factor:") ||
                                    p.Key is "effectivePotency" or "baseAmount" or "criticalChance" or "directChance" or
                                        "critical" or "direct" or "medicineMainStatBonus" or "snapshotTime" or "falloff" or
                                        "applicationTime" or "criticalRateConversion" or "directRateConversion")
                                    .Select(p => $"{p.Key}={p.Value:0.####}")));
            }
            if (transitioned)
            {
                phases.Add(run.Phase.Name);
                Assert.That(session.Runtime.RoomPlayerModel, Is.SameAs(model));
                Assert.That(game.ActiveScenario, Is.SameAs(run));
            }
            if (run.P4?.Passed == true && blueHp == null)
            {
                blueHp = run.Boss!.Health;
                Assert.That(5UL * blueHp.Value, Is.LessThan(TopRun.P4Health));
                TestContext.Progress.WriteLine($"Blue Screen passed at {blueHp} HP");
            }
            if (run.P5?.Passed == true && transfers == null)
            {
                blindHp = run.Boss!.Health;
                Assert.That(5UL * blindHp.Value, Is.LessThan(TopP5.Health));
                Assert.That(TopDynamis.Read(party, 4), Is.Not.Null);
                transfers = party.AllMembers().ToDictionary(m => m, m => m.FindStatus(TopConstants.StatusId.QuickeningDynamis));
                TestContext.Progress.WriteLine($"Blind Faith passed at {blindHp} HP with {party.LimitBreak.CurrentUnits} units");
            }
            if (run.P6 is { Opened: true } && transfers != null && !carried)
            {
                Assert.That(party.AllMembers(), Is.EquivalentTo(transfers.Keys));
                foreach (var (member, status) in transfers)
                    Assert.That(member.FindStatus(TopConstants.StatusId.QuickeningDynamis), Is.SameAs(status));
                TestContext.Progress.WriteLine($"Alpha Omega opened with {party.LimitBreak.CurrentUnits} units");
                Assert.That(party.LimitBreak.FilledBars, Is.EqualTo(3));
                carried = true;
            }
            if (transitioned || second % 15 == 0 || reached(run) || game.Paused || issues.Count != 0)
                TestContext.Progress.WriteLine($"{game.Events.Elapsed:F1}s {run.Phase.Name} HP {run.Boss?.Health} " +
                    $"{run.Twins?.FirstM?.Health}/{run.Twins?.FirstF?.Health} LB={party.LimitBreak.CurrentUnits}×{run.P6?.Breaks.Count}");
            if (run.Twins is { FirstM: { } female, FirstF.Targetable: false, EnrageIn: < 15 } twins)
                TestContext.Progress.WriteLine($"Laser Shower in {twins.EnrageIn:F2}s, F {female.Health} HP, " +
                    $"estimate {female.EstimatedTargetableSeconds(game.World.DamageContext, game.Events.Elapsed):F2}s, " +
                    $"LB {party.LimitBreak.CurrentUnits}, casting {party.AllMembers().Any(party.IsUsingLimitBreak)}");
        }
        var models = session.Runtime.Capture().jobModels;
        var meter = game.World.SimEvents.Meter;
        var rows = meter.Capture(game.Events.Elapsed).rows;
        if (checkP2Effects && issues.Count == 0 && reached(run))
            CheckTwinEffects(session);
        if (traceSupport)
            foreach (var (role, member) in party.FilledSlots())
            {
                var releases = session.Fake.BattleCharas.ActionEffects.Where(e => e.Source == member.EntityId)
                    .GroupBy(e => e.Effect.ActionId).OrderBy(g => g.Key);
                TestContext.Progress.WriteLine($"Actions {role} " + string.Join(" ", releases.Select(g =>
                    $"{g.Key}×{g.Count()}/{g.Count(e => e.Effect.Targets?.Count >= 2)}")));
            }
        foreach (var role in new[] { PartyRole.RegenHealer, PartyRole.ShieldHealer })
        {
            var healer = party.Get(role)!;
            var releases = session.Fake.BattleCharas.ActionEffects.Where(hit => hit.Source == healer.EntityId)
                .GroupBy(hit => hit.Effect.ActionId).OrderBy(group => group.Key);
            TestContext.Progress.WriteLine($"{role} action effects " + string.Join(" ", releases.Select(g => $"{g.Key}×{g.Count()}")));
        }
        if (traceSupport || issues.Count != 0 || !reached(run))
        {
            var roles = party.FilledSlots().ToDictionary(slot => slot.member.EntityId, slot => slot.role);
            foreach (var actor in session.Runtime.RotationTrace.GroupBy(a => a.Job))
            {
                var actions = actor.Where(a => traceSupport || a.At >= game.Events.Elapsed - 270).ToArray();
                if (traceSupport)
                {
                    TestContext.Progress.WriteLine($"GCD {actor.Key} " +
                        string.Join(" ", actions.Where(a => a.Gcd).Select(a => $"{a.At:F1}/{a.ActionId}")));
                    TestContext.Progress.WriteLine($"Abilities {actor.Key} " +
                        string.Join(" ", actions.Where(a => !a.Gcd).Select(a => $"{a.At:F1}/{a.ActionId}")));
                }
                TestContext.Progress.WriteLine($"Job {actor.Key} GCDs {actions.Count(a => a.Gcd)} " +
                    string.Join(" ", actions.GroupBy(a => a.Key).Select(g => $"{g.Key}×{g.Count()}")));
                if (actor.Key is 24 or 28)
                    TestContext.Progress.WriteLine($"Job {actor.Key} support " +
                        string.Join(" ", actions.Where(a => a.Healing).Select(a => $"{a.At:F1}/{a.ActionId}")));
            }
            TestContext.Progress.WriteLine("Party HP " + string.Join(" ", party.FilledSlots().Select(slot =>
                $"{slot.role}={slot.member.Health}/{slot.member.MaxHealth}+{slot.member.ConfirmedShieldHp}")));
            TestContext.Progress.WriteLine("Recent healer actions " + string.Join(" ", session.Fake.BattleCharas.ActionEffects
                .Where(hit => roles.TryGetValue(hit.Source, out var seat) &&
                    seat is PartyRole.RegenHealer or PartyRole.ShieldHealer)
                .TakeLast(35).Select(hit => $"{roles[hit.Source]}/{hit.Effect.ActionId}")));
            TestContext.Progress.WriteLine("Recent recovery " + string.Join(" ", session.Runtime.Results
                .Where(hit => hit.HealthAfter > hit.HealthBefore && roles.ContainsKey(hit.TargetEntityId))
                .TakeLast(16).Select(hit =>
                    $"{roles.GetValueOrDefault(hit.SourceEntityId)}/{hit.ActionId}->{roles[hit.TargetEntityId]}+{hit.AppliedDelta}")));
        }
        TestContext.Progress.WriteLine(string.Join("  ", rows.Select(r => $"{r.role}/{r.job} {r.damage}")));
        if (run.P6 is { Opened: true } p6)
            TestContext.Progress.WriteLine($"P6 clock {p6.Elapsed:F2}s, releases " +
                string.Join(" ", p6.Breaks.Select(b => $"{b.At:F2}/{b.Action}")));
        Assert.That(issues, Is.Empty);
        Assert.That(reached(run), Is.True, session.Runtime.PlayerAiStatus);
        Assert.That(session.Runtime.RoomPlayerModel, Is.SameAs(model));
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(models, Has.Length.EqualTo(8));
        Assert.That(models.Where(m => !string.IsNullOrEmpty(m.failure)), Is.Empty);
        Assert.That(party.AllMembers().All(m => m.IsAlive()), Is.True);
        reopeners?.Verify(session);
        if (run.P6 is not { Cleared: true } final) return;
        Assert.That(run.Boss is { Dead: true, Health: 0 }, Is.True);
        Assert.That(final.Elapsed, Is.LessThan(TopP6.EnrageAt));
        Assert.That(final.Expired, Is.False);
        Assert.That(final.MeteorsCleared, Is.True);
        Assert.That(final.Breaks, Has.Count.EqualTo(10));
        Assert.That(final.Breaks.Skip(1).Take(8).Select(b => b.User).Distinct().Count(), Is.EqualTo(8));
        Assert.That(meter.Finished, Is.True);
        Assert.That(rows.Select(r => r.role), Is.EquivalentTo(Enumerable.Range(0, 9)));
        Assert.That(rows.Single(r => r.role == 8).damage, Is.Positive);
        long expected = TopP6.Health + 2 * TopP6.MeteorHealth + 6 * TopP6.CometHealth;
        if (opening != TopControlDuty.P6)
        {
            Assert.That(phases, Is.EqualTo(opening switch
            {
                TopControlDuty.P5 => new[] { "P5", "P6" },
                TopControlDuty.P4 => new[] { "P4", "P5", "P6" },
                _ => new[] { "P1", "P2", "P3", "P4", "P5", "P6" }
            }));
            Assert.That(carried, Is.True);
            Assert.That(blindHp, Is.Not.Null);
            expected += TopP5.Health - blindHp!.Value;
            // P1, both P2 actors and P3 retire at one HP. P4 and P5
            // retire at their actual check values. The final kill has no floor.
            if (opening != TopControlDuty.P5)
            {
                Assert.That(blueHp, Is.Not.Null);
                expected += TopRun.P4Health - blueHp!.Value;
            }
            if (opening is not (TopControlDuty.P4 or TopControlDuty.P5))
                expected += TopRun.BeetleHealth - 1 + 2 * (TopP2Twins.TwinHealth - 1) + TopRun.FinalHealth - 1;
        }
        Assert.That(rows.Sum(r => r.damage), Is.EqualTo(expected));
        var owner = game.LastRun;
        var killAt = game.Events.Elapsed;
        // The ordinary defeat animation schedules a fade and a despawn.
        // Completion also requires a quiet second after the last callback.
        var settleBy = killAt + SimEnemy.DefaultCorpseFadeDelay + SimEnemy.CorpseFadeDuration + 2;
        while (game.Status == SessionStatus.Running && game.Events.Elapsed < settleBy && !game.Paused)
            session.Frames(1);
        Assert.That(game.LastRun, Is.SameAs(owner));
        Assert.That(game.Status, Is.EqualTo(SessionStatus.Succeeded),
            $"After the last hit at {killAt:F2}, last scheduled event at {game.Events.LastDue:F2}");
        Assert.That(GameRuntimeControlAdapter.DutyComplete(game.ActiveScenario, game.LastRun?.Status), Is.True);
        var completed = game.CaptureLastRun();
        Assert.That(completed?.outcome, Is.EqualTo("clear"));
        Assert.That(completed?.phase, Is.EqualTo(TopZone.P6.Name));
        Assert.That(completed?.startPhase, Is.EqualTo(phases[0]));
        Assert.That(completed!.rows.Select(r => (r.role, r.job, r.damage)),
            Is.EquivalentTo(rows.Where(r => r.role != 8).Select(r => (r.role, r.job, r.damage))));
        Assert.That(meter.Capture(game.Events.Elapsed).rows.Select(r => (r.role, r.job, r.damage)),
            Is.EquivalentTo(rows.Select(r => (r.role, r.job, r.damage))));
        Assert.That(issues, Is.Empty);
    }
}
