using System.Numerics;
using System.Reflection;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P2SanctityMeteors;
using Dalamud.Game;
using Dalamud.Plugin.Services;
using Lumina;
using Lumina.Data;
using Lumina.Excel;

namespace AnoMech.Tests;

[Category("InstalledClientIntegration")]
public sealed partial class DragonsongSourcePlannedActionsTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    internal sealed class InstalledActionSheet(GameData data) : IDataManager
    {
        public ClientLanguage Language => ClientLanguage.ChineseSimplified;
        public GameData GameData => data;
        public ExcelModule Excel => data.Excel;
        public bool HasModifiedGameDataFiles => false;
        public ExcelSheet<T> GetExcelSheet<T>(ClientLanguage? language = null, string? name = null) where T : struct, IExcelRow<T>
            => data.GetExcelSheet<T>() ?? throw new InvalidOperationException("Installed CN sheet unavailable.");
        public SubrowExcelSheet<T> GetSubrowExcelSheet<T>(ClientLanguage? language = null, string? name = null) where T : struct, IExcelSubrow<T> => throw new NotSupportedException();
        public FileResource? GetFile(string path) => throw new NotSupportedException();
        public T? GetFile<T>(string path) where T : FileResource => throw new NotSupportedException();
        public Task<T> GetFileAsync<T>(string path, CancellationToken token) where T : FileResource => throw new NotSupportedException();
        public bool FileExists(string path) => throw new NotSupportedException();
    }

    private sealed class RuntimeResolver(ClientCombatRuntime runtime) : IPartyCombatResolver
    {
        public bool OwnsRequiredActions => true;
        public int Released;
        public bool SupportEnabled;
        public bool OffenseEnabled;
        public Action<PartyCastPlan>? OnRelease;
        public readonly List<PartySupportPlan> SupportPlans = [];
        public bool TryPrepareSupport(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, out PartySupportPlan? plan)
        {
            plan = null;
            if (!SupportEnabled) return false;
            object?[] args = [source, preset, null];
            var accepted = (bool)typeof(ClientCombatRuntime).GetMethod("TryPrepareModelSupport", Private)!.Invoke(runtime, args)!;
            plan = (PartySupportPlan?)args[2];
            if (accepted) SupportPlans.Add(plan!);
            return accepted;
        }
        public bool TryPrepare(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, out PartyCastPlan? plan)
        {
            plan = null;
            return OffenseEnabled && runtime.TryPrepareModel(source, target, preset, out plan);
        }
        public bool Resolve(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId)
            => throw new InvalidOperationException();
        public bool TryPrepareRequiredAction(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, PartyActionIntent intent,
            out PartyCastPlan? plan)
        {
            object?[] args = [source, preset, intent, null];
            var accepted = (bool)typeof(ClientCombatRuntime).GetMethod("TryPrepareRequiredModel", Private)!.Invoke(runtime, args)!;
            plan = (PartyCastPlan?)args[3];
            return accepted;
        }
        public bool BeginPrepared(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, PartyCastPlan plan)
            => (bool)typeof(ClientCombatRuntime).GetMethod("BeginModel", Private)!.Invoke(runtime, [source, plan])!;
        public void CancelPrepared(SimPartyNpc source, PartyCastPlan plan) => runtime.CancelPrepared(source, plan);
        public bool ResolvePrepared(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId, PartyCastPlan plan)
            => Release(source, target, plan);
        public bool ResolveSupportPrepared(SimWorld world, SimPartyNpc source, SimCharacter target, NpcCombatPreset preset, Guid executionId, PartyCastPlan plan)
            => Release(source, target, plan);
        private bool Release(SimPartyNpc source, SimCharacter target, PartyCastPlan plan)
        {
            var accepted = (bool)typeof(ClientCombatRuntime).GetMethod("ResolveModel", Private)!.Invoke(runtime, [source, target, plan])!;
            if (accepted) { Released++; OnRelease?.Invoke(plan); }
            return accepted;
        }
    }

    private FakeGame fake = null!;
    private Game game = null!;
    private GameData? installed;
    private bool sheetInstalled;
    private object? originalManager;
    private ClientCombatRuntime runtime = null!;
    private EmbeddedJobEngine engine = null!;
    private CombatJobModelBridge bridge = null!;
    private OwnedWorldCombatTransport owned = null!;
    private SimPartyNpc source = null!;
    private SimCharacter recipient = null!;
    private SimEnemy boss = null!;
    private CombatActorToken actor = null!;
    private RuntimeResolver resolver = null!;
    private DragonsongPartyCombat combat = null!;

    [TestCase(6f, true)]
    [TestCase(40f, false)]
    public void P7GigaflareBellUsesTheArenaCenterWithinOriginalRange(float distance, bool inRange)
    {
        Start("WHM", sourceRole: PartyRole.RegenHealer);
        game.World.Numbers = DragonsongNumbers.For("P7");
        var fight = DragonsongFight.Of(game.World)!;
        fight.SourceOwnsActions = true;
        typeof(DragonsongFight).GetField("finalRaidWindows", Private)!.SetValue(fight, new float[] { 0, 120 });
        source.SetPosition(new Vector3(distance, 0, 0));
        fake.Frame(.05f, game.Tick);
        NpcCombatPresets.TryGet(24, out var preset);
        var prepared = resolver.TryPrepareRequiredAction(game.World, source, preset!, new(25862, source, "LiturgyOfTheBell"), out var cast);
        Assert.That(prepared, Is.EqualTo(inRange));
        if (!inRange) return;
        Assert.That(resolver.BeginPrepared(game.World, source, preset!, cast!), Is.True);
        Assert.That(resolver.ResolveSupportPrepared(game.World, source, source, preset!, Guid.NewGuid(), cast!), Is.True);
        var effect = fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == 25862).Effect;
        Assert.That(effect.Position, Is.EqualTo(game.World.Coordinates.ToGlobal(Vector3.Zero)));
        Assert.That(bridge.Resource("LITURGY_OF_THE_BELL"), Is.EqualTo(5));
    }

    private void Start(string job, uint mana = 10000, bool enemyArea = false, bool resistance = false, IScenario? scenarioOverride = null,
        PartyRole sourceRole = PartyRole.MainTank, bool numericalBarriers = false, byte? playerJob = null)
    {
        var sqpack = Environment.GetEnvironmentVariable("MONIQI_INSTALLED_CN_SQPACK");
        if (string.IsNullOrWhiteSpace(sqpack) || !Directory.Exists(sqpack))
            Assert.Ignore("Set MONIQI_INSTALLED_CN_SQPACK for the installed-CN Action-sheet/model integration tests.");
        fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = playerJob ?? 22;
        game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        var probe = new DragonsongPlannedActionsTests.Probe(DragonsongZone.Thordan);
        game.ZoneIn(probe.Phase.Zone, SessionMode.Local);
        fake.Frame(.05f, game.Tick);
        var localParty = new LocalPartyProvider
        {
            RoleOverride = playerJob.HasValue ? PartyPresets.SkipRoleForJob(playerJob.Value) :
                sourceRole == PartyRole.MeleeDpsA ? PartyRole.MeleeDpsB : PartyRole.MeleeDpsA,
        };
        game.StartScenario(new(scenarioOverride ?? probe, localParty, null, 0, 7));
        fake.Frame(.05f, game.Tick);
        var id = CombatJobCatalog.Jobs.Single(j => j.Key == job).JobId;
        var roster = localParty.Roster(fake.BattleCharas.Player.ClassJob).ToArray();
        roster[(int)sourceRole] = new BotSlot(AllJobPartyPresets.All.First(p => p.Member.ClassJob == id).Member);
        game.World.SeatParty(roster);
        fake.Frame(.05f, game.Tick);
        foreach (var member in game.World.Party.AllMembers())
        {
            member.SetPosition(Vector3.Zero);
            if (member is SimPartyNpc bot) bot.AiEnabled = false;
        }
        source = (SimPartyNpc)game.World.Party.Get(sourceRole)!;
        source.AiEnabled = true;
        recipient = game.World.Party.Get(PartyRole.OffTank)!;
        boss = scenarioOverride == null ? probe.Boss : game.World.Children.OfType<SimEnemy>().First(e => e.SpawnConfig.IsHostile);
        var proxy = fake.BattleCharas.Find(source.EntityId)!;
        proxy.MaxMana = 10000;
        proxy.Mana = mana;
        owned = new(game.World, Guid.NewGuid(), () => 1, () => true, () => game.LastRun is { Ended: false }) { JobSync = numericalBarriers ? CombatJobSync.Level90Item605V1 : CombatJobSync.Standalone };
        Assert.That(owned.TryBind(source, out var token), Is.True);
        actor = token!;
        runtime = new(game);
        typeof(ClientCombatRuntime).GetField("transport", Private)!.SetValue(runtime, owned);
        InstallActionSheet(sqpack!);
        engine = new();
        var data = CombatJobNativeData.LoadEmbedded();
        NpcCombatPresets.TryGet(id, out var preset);
        var metadata = typeof(ClientCombatRuntime).GetMethod("NpcModelActionMetadata", Private)!;
        bridge = new(engine.Dispatch, owned, action => (CombatJobActionMetadata?)metadata.Invoke(runtime, [source, action]), _ => { },
            "planned", job, actor, preset!.Profile, preset.Action.Formula,
            new { procMode = "Never" }, data,
            enemyAreaMitigationProfile: enemyArea ? CombatEnemyAreaMitigation.Profile90 : null, roleResistanceProfile: resistance ? CombatRoleResistance.Profile90 : null);
        bridge.SetFriendlyParty(game.World.Party.AllMembers().Select(m => { owned.TryBind(m, out var t); return t!; }).ToArray());
        Models().Add(source, bridge);
        resolver = new(runtime);
        combat = new(resolver);
    }

    private void ResistanceStep(double seconds)
    {
        while (seconds > 1e-8)
        {
            var dt = Math.Min(.05, seconds);
            var native = fake.BattleCharas.ActorAt(source.Proxy!.Slot)!;
            foreach (var key in native.Statuses.Keys.Where(k => k.StatusId is 1209 or 160).ToArray())
                native.Statuses[key] = native.Statuses[key] with { RemainingTime = Math.Max(0, native.Statuses[key].RemainingTime - (float)dt) };
            Step(dt);
            fake.Frame(0, game.World.Tick);
            seconds -= dt;
        }
    }

    [TestCase("PLD")][TestCase("WAR")][TestCase("DRK")][TestCase("GNB")]
    [TestCase("MNK")][TestCase("DRG")][TestCase("NIN")][TestCase("SAM")][TestCase("RPR")][TestCase("VPR")]
    [TestCase("BRD")][TestCase("MCH")][TestCase("DNC")]
    [TestCase("WHM")][TestCase("SCH")][TestCase("AST")][TestCase("SGE")]
    [TestCase("BLM")][TestCase("SMN")][TestCase("RDM")][TestCase("PCT")]
    public void PlannedRoleResistanceUsesEachJobsRealActionAndCooldown(string job)
    {
        Start(job, resistance: true);
        var rule = CombatRoleResistance.For(job, 90)!;
        Queue(DragonsongFight.Move.KnockbackResistance);
        ResistanceStep(1);
        Assert.That(resolver.Released, Is.EqualTo(1));
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
        Assert.That(source.HasConfirmedKnockbackImmunity, Is.True);
        Assert.That(source.FindStatus(rule.StatusId, source.GameObjectId), Is.Not.Null);
        Assert.That(bridge.Actions().Single(a => a.ActionId == rule.ActionId).Ready, Is.False);
        Queue(DragonsongFight.Move.KnockbackResistance);
        ResistanceStep(2.5);
        Assert.That(resolver.Released, Is.EqualTo(1));
        var response = fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == rule.ActionId).Effect;
        Assert.That(response.AnimationTarget, Is.EqualTo(source.GameObjectId));
        Assert.That(response.Targets!.Select(t => t.Id), Is.EqualTo(new[] { source.GameObjectId }));
        Assert.That(recipient.HasConfirmedKnockbackImmunity, Is.False);
    }

    [TestCase("WAR", .62)][TestCase("WHM", 0)]
    public void RoleResistanceUsesOriginalApplicationCallbackAndSixSecondWindow(string job, double delay)
    {
        Start(job, resistance: true);
        var rule = CombatRoleResistance.For(job, 90)!;
        Assert.That(bridge.Press(rule.Resource, "role-window", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("role-window"), Is.True);
        if (delay > 0)
        {
            ResistanceStep(delay - .01);
            Assert.That(source.HasConfirmedKnockbackImmunity, Is.False);
            ResistanceStep(.02);
        }
        else ResistanceStep(.01);
        Assert.That(source.HasConfirmedKnockbackImmunity, Is.True);
        Assert.That(bridge.ConfirmedGrants().Single(g => g.SourceKey == rule.Resource).Remaining, Is.EqualTo(5.99).Within(.001));
        ResistanceStep(5.98);
        Assert.That(source.HasConfirmedKnockbackImmunity, Is.True);
        ResistanceStep(.02);
        Assert.That(source.HasConfirmedKnockbackImmunity, Is.False);
        Assert.That(source.FindStatus(rule.StatusId, source.GameObjectId), Is.Null);
    }

    [TestCase("WAR")][TestCase("WHM")]
    public void PendingOrCancelledRoleInputCannotCreateImmunity(string job)
    {
        Start(job, resistance: true);
        var rule = CombatRoleResistance.For(job, 90)!;
        Assert.That(bridge.Press(rule.Resource, "pending-role", [actor], true, true), Is.True);
        ResistanceStep(1);
        Assert.That(source.HasConfirmedKnockbackImmunity, Is.False);
        Assert.That(source.FindStatus(rule.StatusId, source.GameObjectId), Is.Null);
        Assert.That(bridge.CancelInput("pending-role"), Is.True);
        ResistanceStep(1);
        Assert.That(source.HasConfirmedKnockbackImmunity, Is.False);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == rule.ActionId), Is.False);
        Assert.That(bridge.Actions().Single(a => a.ActionId == rule.ActionId).Ready, Is.False);
    }

    [TestCase("PLD")][TestCase("WHM")]
    public void RoleResistanceKeepsConfirmedOwnershipAcrossNativeCountdownSkew(string job)
    {
        Start(job,resistance:true);Queue(DragonsongFight.Move.KnockbackResistance);ResistanceStep(1);
        var rule=CombatRoleResistance.For(job,90)!;
        var native=fake.BattleCharas.ActorAt(source.Proxy!.Slot)!;
        var key=native.Statuses.Keys.Single(k=>k.StatusId==rule.StatusId);
        native.Statuses[key]=native.Statuses[key] with{RemainingTime=native.Statuses[key].RemainingTime-.35f};
        Assert.That(source.HasConfirmedKnockbackImmunity,Is.True,"Both independent deadlines remain active despite a delayed frame.");
        native.Statuses[key]=native.Statuses[key] with{RemainingTime=0};
        Assert.That(source.HasConfirmedKnockbackImmunity,Is.False,"Native expiry is still authoritative.");
    }

    [Test]
    public void RoleResistanceCannotOutliveItsWorldDeadlineWhenStatusTicksAreDelayed()
    {
        Start("WAR", resistance: true);
        Queue(DragonsongFight.Move.KnockbackResistance);
        ResistanceStep(1);
        Assert.That(source.HasConfirmedKnockbackImmunity, Is.True);
        game.World.Events.Tick(6.1f);
        Assert.That(source.HasConfirmedKnockbackImmunity, Is.False);
    }

    [TestCase("remove")][TestCase("replace")][TestCase("native")][TestCase("dispose")]
    public void ChangedRoleGrantCannotKeepOrRecreateImmunity(string mode)
    {
        Start("WHM", resistance: true);
        Queue(DragonsongFight.Move.KnockbackResistance);
        ResistanceStep(1);
        Assert.That(source.HasConfirmedKnockbackImmunity, Is.True);
        if (mode is "remove" or "replace") source.RemoveStatus(160, source.GameObjectId);
        if (mode == "replace") source.AddStatus(160, 5, sourceObject: source.GameObjectId);
        if (mode == "dispose") bridge.Dispose();
        fake.Frame(0, game.World.Tick);
        if (mode == "native")
        {
            var native = fake.BattleCharas.ActorAt(source.Proxy!.Slot)!;
            var key = native.Statuses.Keys.Single(k => k.StatusId == 160);
            native.Statuses[key] = native.Statuses[key] with { SourceEntityId = 123456 };
        }
        Assert.That(source.HasConfirmedKnockbackImmunity, Is.False);
        if (mode is "remove" or "replace")
        {
            ResistanceStep(.1);
            Assert.That(source.HasConfirmedKnockbackImmunity, Is.False);
        }
    }

    private void ObserveSanctityTowers(bool assign)
    {
        var state = new DragonsongP2SanctityMeteorsState(new Rng(7));
        var strategy = new DragonsongP2SanctityMeteorsMoguAi();
        strategy.Run(state, game.World);
        ResistanceStep(19.75);
        if (!assign) return;
        foreach (var role in new[] { PartyRole.MeleeDpsA, PartyRole.MeleeDpsB })
            game.World.Party.Get(role)!.AddStatus(DragonsongConstants.StatusId.Prey, 100);
        var towers = new[] { 0, 90, 180, 240, 270 }.Select(angle => DragonsongConstants.Bearing(angle, 18))
            .Concat(new[] { 45, 135, 315 }.Select(angle => DragonsongConstants.Bearing(angle, 6)))
            .Select(position => game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.Helper,
                Level: 90, Placement: new Placement(position, 0)))!).ToArray();
        fake.Frame(0, game.World.Tick);
        foreach (var tower in towers)
            tower.Cast(new EnemyAction(DragonsongConstants.ActionId.ConvictionMeteorAoe) { Cast = new() { CastSecondsOverride = 12 } });
        fake.Frame(.01f, game.World.Tick);
        strategy.Tick(state, game.World, .01f);
        var plan = DragonsongFight.Of(game.World)!.RoomPlan(game.World);
        Assert.That(plan.ShouldResist(PartyRole.MeleeDpsB), Is.True);
        Assert.That(plan.ShouldResist(PartyRole.MainTank), Is.False);
    }

    [TestCase(false, true, PartyRole.MeleeDpsB)]
    [TestCase(true, false, PartyRole.MeleeDpsB)]
    [TestCase(true, true, PartyRole.MainTank)]
    public void SourceOwnedSanctityCannotGrantAnonymousImmunityWithoutAnActiveOuterSeat(bool enabled, bool assigned, PartyRole seat)
    {
        Start("WAR", resistance: true, sourceRole: seat);
        source.AiEnabled = enabled;
        ObserveSanctityTowers(assigned);
        BeginObservedFaith(3.7f);
        ResistanceStep(4.5);
        Assert.That(DragonsongFight.Of(game.World)!.SourceOwnsActions, Is.True);
        Assert.That(resolver.Released, Is.Zero);
        Assert.That(source.HasConfirmedKnockbackImmunity, Is.False);
        Assert.That(source.FindStatus(1209), Is.Null);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == 7548), Is.False);
    }

    [TestCase("WAR")][TestCase("WHM")]
    public void SourceOwnedSanctityPressesTheActualRoleActionForItsKnockback(string job)
    {
        Start(job, resistance: true, sourceRole: PartyRole.MeleeDpsB);
        ObserveSanctityTowers(true);
        BeginObservedFaith(3.7f);
        ResistanceStep(4.1);
        var rule = CombatRoleResistance.For(job, 90)!;
        Assert.That(resolver.Released, Is.EqualTo(1));
        Assert.That(source.HasConfirmedKnockbackImmunity, Is.True);
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == rule.ActionId), Is.EqualTo(1));
        Assert.That(bridge.Actions().Single(a => a.ActionId == rule.ActionId).Ready, Is.False);
    }

    [Test]
    public void RoleResistanceContractCannotChangeLegacyLevelsOrUnownedSessions()
    {
        Start("WHM", resistance: true);
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        foreach (var level in new[] { 70, 80, 100 })
            Assert.Throws<InvalidOperationException>(() => new CombatJobModelBridge(engine.Dispatch, owned,
                bridge.NativeMetadata, _ => { }, "unsupported-role", "WHM", actor, preset!.Profile with { Level = level },
                preset.Action.Formula, roleResistanceProfile: CombatRoleResistance.Profile90));
        engine.Dispatch(new { op = "create", id = "original-role", job = "WHM", level = 100 });
        engine.Dispatch(new { op = "press", id = "original-role", action = "SURECAST", sequence = "original-role" });
        var state = engine.Dispatch(new { op = "advance", id = "original-role", seconds = 1 });
        var original = state.GetProperty("resources").EnumerateArray().Single(r => r.GetProperty("key").GetString() == "SURECAST");
        Assert.That(original.GetProperty("remaining").GetDouble(), Is.EqualTo(5.5).Within(.001));
    }

    private Dictionary<SimPartyNpc, CombatJobModelBridge> Models()
        => (Dictionary<SimPartyNpc, CombatJobModelBridge>)typeof(ClientCombatRuntime).GetField("liveJobModels", Private)!.GetValue(runtime)!;

    // Share only the read-only CN sheets. Each case still registers and restores
    // its own data manager and owns its world, party, engine and combat models.
    private void InstallActionSheet(string sqpack)
    {
        installed ??= new(sqpack, new LuminaOptions { DefaultExcelLanguage = Language.ChineseSimplified });
        originalManager = typeof(Plugin).GetProperty(nameof(Plugin.DataManager), BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null);
        DalamudServices.Install(nameof(Plugin.DataManager), new InstalledActionSheet(installed));
        sheetInstalled = true;
    }

    [OneTimeTearDown]
    public void DisposeActionSheet()
    {
        installed?.Dispose();
        installed = null;
    }

    [TearDown]
    public void Stop()
    {
        bridge?.Dispose();
        if (runtime != null) { Models().Clear(); runtime.Dispose(); }
        engine?.Dispose();
        game?.Dispose();
        if (sheetInstalled)
        {
            typeof(Plugin).GetProperty(nameof(Plugin.DataManager), BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, originalManager);
            sheetInstalled = false;
        }
    }
    private void Step(double seconds)
    {
        while (seconds > 1e-8)
        {
            var dt = Math.Min(.05, seconds);
            fake.Frame((float)dt, game.Tick);
            bridge.Advance(dt);
            combat.Update(game.World);
            seconds -= dt;
        }
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
    }
    private void Queue(DragonsongFight.Move move, PartyRole? on = null)
    {
        DragonsongFight.Plan(game.World, 0, PartyRole.MainTank, move, () => boss, on);
        game.Events.Tick(0);
        combat.Update(game.World);
    }

    private readonly List<CombatConfirmedIncomingDamage> encounterReceipts = [];
    private void EnableEncounterFeedback()
    {
        game.GodMode = false;
        encounterReceipts.Clear();
        owned.IncomingDamageConfirmed += encounterReceipts.Add;
        typeof(ClientCombatRuntime).GetField("previousModelTime", Private)!.SetValue(runtime, game.World.Events.Elapsed);
        typeof(ClientCombatRuntime).GetMethod("ConfigureIncomingFeedback", Private)!.Invoke(runtime, [owned]);
    }
    private void FeedbackFrames(double seconds)
    {
        while (seconds > 1e-8)
        {
            var dt = Math.Min(.05, seconds);
            fake.Frame((float)dt, game.Tick);
            typeof(ClientCombatRuntime).GetMethod("TickModels", Private)!.Invoke(runtime, [game.World.Events.Elapsed]);
            seconds -= dt;
        }
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
        Assert.That(typeof(ClientCombatRuntime).GetField("incomingFeedbackFailure", Private)!.GetValue(runtime), Is.Null);
    }
    private sealed class ExactIncomingHealth(uint amount) : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext context, IReadOnlyList<SimCharacter> hits)
        {
            foreach (var target in hits)
            {
                context.ShowDamage(target, amount, DamageKind.Magic);
                context.TakeHealth(target, amount, DamageKind.Magic);
            }
        }
    }
    private void EncounterHit(uint amount, float delay = 0, params SimCharacter[] targets)
    {
        if (targets.Length == 0) targets = [recipient];
        Assert.That(boss.TryResolveAndReleaseNow(new EnemyAction(26377)
        {
            Area = new() { AdjustTargets = (_, _) => targets },
            Timing = new() { DamageDelay = delay },
            Effects = [new ExactIncomingHealth(amount)]
        }, boss), Is.True);
    }

    [Test]
    public void EncounterHpConfirmationTriggersOriginalExcogBeforeTheNextSameFrameHit()
    {
        Start("SCH");
        owned.TryBind(recipient, out var target);
        Assert.That(bridge.Press("RECITATION", "incoming-recitation", [actor], true, true), Is.True);
        bridge.CompleteInput("incoming-recitation");
        Step(1);
        Assert.That(bridge.Press("EXCOGITATION", "incoming-excog", [target!], true, true), Is.True);
        bridge.CompleteInput("incoming-excog");
        Step(1.2);
        Assert.That(recipient.FindStatus(1220, source.GameObjectId), Is.Not.Null);
        fake.BattleCharas.Find(recipient.EntityId)!.Health = 51000;
        EnableEncounterFeedback();
        EncounterHit(2000);
        Assert.That(encounterReceipts, Has.Count.EqualTo(1));
        Assert.That(encounterReceipts[0].HealthBefore, Is.EqualTo(51000));
        Assert.That(encounterReceipts[0].HealthAfter, Is.EqualTo(49000));
        Assert.That(recipient.Health, Is.GreaterThan(50000));
        Assert.That(recipient.FindStatus(1220, source.GameObjectId), Is.Null);
        var afterHeal = recipient.Health;
        EncounterHit(50000);
        Assert.That(recipient.Dead, Is.False);
        Assert.That(recipient.Health, Is.EqualTo(afterHeal - 50000));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 7434), Is.EqualTo(1));
        FeedbackFrames(.2);
    }

    [Test]
    public void EncounterFeedbackKeepsCorundumCompanionsAndDoesNotAdvanceTheSourceTwice()
    {
        Start("GNB");
        owned.TryBind(recipient, out var target);
        Assert.That(bridge.Press("HEART_OF_CORUNDUM", "incoming-corundum", [target!], true, true), Is.True);
        bridge.CompleteInput("incoming-corundum");
        Step(1);
        fake.BattleCharas.Find(recipient.EntityId)!.Health = 51000;
        EnableEncounterFeedback();
        var sourceBefore = bridge.Snapshot.GetProperty("time").GetDouble();
        fake.Frame(.035f, game.Tick);
        EncounterHit(2000);
        Assert.That(recipient.Health, Is.GreaterThan(49000));
        Assert.That(recipient.FindStatus(2685, source.GameObjectId), Is.Null);
        Assert.That(recipient.FindStatus(2683, source.GameObjectId), Is.Not.Null);
        Assert.That(recipient.FindStatus(2684, source.GameObjectId), Is.Not.Null);
        FeedbackFrames(.2);
        Assert.That(bridge.Snapshot.GetProperty("time").GetDouble() - sourceBefore, Is.EqualTo(.235).Within(.000001));
    }

    [Test]
    public void DelayedEncounterDamageWaitsForHpConfirmationAndPreservesOriginalPacketIndices()
    {
        Start("WAR");
        EnableEncounterFeedback();
        var player = game.World.Party.Player!;
        var untouched = game.World.Party.Get(PartyRole.RegenHealer)!;
        var before = recipient.Health;
        EncounterHit(1000, .2f, source, player, recipient);
        Assert.That(encounterReceipts, Is.Empty);
        Assert.That(recipient.Health, Is.EqualTo(before));
        FeedbackFrames(.25);
        Assert.That(encounterReceipts, Has.Count.EqualTo(3));
        Assert.That(encounterReceipts.Select(r => r.TargetIndex), Is.EqualTo(new byte[] { 0, 1, 2 }));
        var packet = fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == 26377).Effect;
        foreach (var receipt in encounterReceipts)
        {
            Assert.That(receipt.GlobalSequence, Is.Positive);
            Assert.That(packet.Targets![receipt.TargetIndex].Id.Id, Is.EqualTo(receipt.Target.GameObjectId));
            Assert.That(receipt.HealthDamage, Is.EqualTo(1000));
            Assert.That(receipt.ShieldAbsorbedKnown, Is.False);
            Assert.That(receipt.DamageBasis, Is.EqualTo(OwnedWorldCombatTransport.EncounterHealthDamageBasis));
            Assert.That(receipt.DamageType, Is.EqualTo(IncomingDamageType.Magical));
        }
        Assert.That(untouched.Health, Is.EqualTo(untouched.MaxHealth));
    }

    [Test]
    public void PureVisualDamageCannotInventIncomingHpFeedback()
    {
        Start("WAR");
        EnableEncounterFeedback();
        Assert.That(boss.TryResolveAndReleaseNow(new EnemyAction(26377)
        {
            Area = new() { AdjustTargets = (_, _) => [recipient] },
            Timing = new() { DamageDelay = 0 },
            Effects = [new VisualIncomingDamage()]
        }, boss), Is.True);
        Assert.That(encounterReceipts, Is.Empty);
        Assert.That(recipient.Health, Is.EqualTo(recipient.MaxHealth));
    }
    private sealed class VisualIncomingDamage : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext context, IReadOnlyList<SimCharacter> hits)
        { foreach (var target in hits) context.ShowDamage(target, 40000, DamageKind.Magic); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void UnknownNativeEnemyResponseCannotPublishOrReplayIncomingFeedback(bool throws)
    {
        Start("WAR");
        EnableEncounterFeedback();
        fake.BattleCharas.Find(boss.EntityId)!.ActionEffectReceipt = (_, _) =>
            throws ? throw new InvalidOperationException("Unknown enemy response.") : 0u;
        if (throws) Assert.Throws<InvalidOperationException>(() => EncounterHit(1000));
        else EncounterHit(1000);
        Assert.That(encounterReceipts, Is.Empty);
        fake.BattleCharas.Find(boss.EntityId)!.ActionEffectReceipt = null;
        FeedbackFrames(.3);
        Assert.That(encounterReceipts, Is.Empty);
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 26377), Is.EqualTo(1));
    }

    [Test]
    public void IncomingFeedbackIsDetachedWithItsRuntimeOwner()
    {
        Start("WAR");
        EnableEncounterFeedback();
        typeof(ClientCombatRuntime).GetMethod("ConfigureIncomingFeedback", Private)!.Invoke(runtime, [null]);
        EncounterHit(1000);
        Assert.That(recipient.Health, Is.EqualTo(recipient.MaxHealth - 1000));
        Assert.That(encounterReceipts, Is.Empty);
    }

    [Test]
    public void OriginalNumericRaidwideFeedsBackTheActualResolvedHpDelta()
    {
        Start("WAR");
        DragonsongZone.Nidhogg.Run(game.World);
        EnableEncounterFeedback();
        var before = recipient.Health;
        Assert.That(boss.TryResolveAndReleaseNow(new EnemyAction(26377)
        {
            Area = new() { AdjustTargets = (_, _) => [recipient] },
            Timing = new() { DamageDelay = 0 },
            Effects = [EnemyActionEffects.Damage()]
        }, boss), Is.True);
        var receipt = encounterReceipts.Single();
        Assert.That(receipt.HealthDamage, Is.Positive);
        Assert.That(receipt.HealthBefore, Is.EqualTo(before));
        Assert.That(receipt.HealthAfter, Is.EqualTo(recipient.Health));
        Assert.That(receipt.HealthDamage, Is.EqualTo(before - recipient.Health));
        Assert.That(receipt.NominalHealthDamage, Is.EqualTo(receipt.HealthDamage));
    }

    [Test]
    public void APhaseGenerationChangeCannotReclassifyAnOldPendingHitAsCurrentFeedback()
    {
        Start("WAR");
        EnableEncounterFeedback();
        EncounterHit(1000, .2f);
        game.World.SetDamageContext("changed-before-impact");
        FeedbackFrames(.25);
        Assert.That(encounterReceipts, Is.Empty);
    }

    [Test]
    public void ReusingTheSameTargetWithTheSameHpCannotReuseAnEarlierLifeConfirmation()
    {
        Start("WAR");
        EnableEncounterFeedback();
        fake.BattleCharas.Find(boss.EntityId)!.ActionEffectReceipt = (_, sequence) =>
        {
            var health = recipient.Health;
            Assert.That(recipient.Die(1), Is.True);
            recipient.ClearRunState();
            fake.BattleCharas.Find(recipient.EntityId)!.Health = health;
            return sequence;
        };
        EncounterHit(1000);
        Assert.That(encounterReceipts, Is.Empty);
        FeedbackFrames(.2);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void FailedOrChangedNativeHpConfirmationCannotPublishIncomingFeedback(bool throws)
    {
        Start("WAR");
        EnableEncounterFeedback();
        var native = fake.BattleCharas.Find(recipient.EntityId)!;
        native.EffectResultReceipt = (_, _, _) =>
        {
            if (throws) throw new InvalidOperationException("Unknown target HP confirmation.");
            native.Health++;
        };
        if (throws) Assert.Throws<InvalidOperationException>(() => EncounterHit(1000));
        else EncounterHit(1000);
        native.EffectResultReceipt = null;
        FeedbackFrames(.2);
        Assert.That(encounterReceipts, Is.Empty);
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 26377), Is.EqualTo(1));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void UnknownOrMixedHealthDamageCannotBorrowItsTypeFromTheLargestVisualEntry(bool mixed)
    {
        Start("WAR");
        EnableEncounterFeedback();
        Assert.That(boss.TryResolveAndReleaseNow(new EnemyAction(26377)
        {
            Area = new() { AdjustTargets = (_, _) => [recipient] },
            Timing = new() { DamageDelay = 0 },
            Effects = [new UnclassifiedIncomingHealth(mixed)]
        }, boss), Is.True);
        Assert.That(encounterReceipts.Single().DamageType, Is.Null);
        Assert.That(encounterReceipts.Single().HealthDamage, Is.EqualTo(2000));
    }
    private sealed class UnclassifiedIncomingHealth(bool mixed) : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext context, IReadOnlyList<SimCharacter> hits)
        {
            foreach (var target in hits)
            {
                context.ShowDamage(target, 90000, DamageKind.Physical);
                if (mixed)
                {
                    context.TakeHealth(target, 1000, DamageKind.Physical);
                    context.TakeHealth(target, 1000, DamageKind.Magic);
                }
                else context.TakeHealth(target, 2000);
            }
        }
    }

    [TestCase("WHM", "DIVINE_BENISON", 7432u, DragonsongFight.Move.TankShield)]
    [TestCase("AST", "CELESTIAL_INTERSECTION", 16556u, DragonsongFight.Move.TankShield)]
    [TestCase("DRK", "OBLATION", 25754u, DragonsongFight.Move.TankCover)]
    public void OrdinaryAndPlannedUseSpendTheSameTwoCharges(string job, string key, uint actionId, DragonsongFight.Move move)
    {
        Start(job);
        owned.TryBind(recipient, out var target);
        Assert.That(bridge.Press(key, "ordinary", [target!], true, true), Is.True);
        Assert.That(bridge.CompleteInput("ordinary"), Is.True);
        Step(1);
        Queue(move, PartyRole.OffTank);
        Step(1.5);
        Assert.That(resolver.Released, Is.EqualTo(1));
        Assert.That(bridge.Actions().Single(a => a.ActionId == actionId).Ready, Is.False);
        Queue(move, PartyRole.OffTank);
        Step(2.5);
        Assert.That(resolver.Released, Is.EqualTo(1), "An exhausted action cannot use an independent planner charge.");
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Source == source.GameObjectId.ObjectId && e.Effect.ActionId == actionId), Is.EqualTo(2));
    }

    [Test]
    public void BlackestNightCannotBypassItsManaCost()
    {
        Start("DRK");
        owned.TryBind(boss, out var enemy);
        for (var i = 0; i < 3; i++)
        {
            Assert.That(bridge.Press("EDGE_OF_SHADOW", "edge-" + i, [enemy!], false, true), Is.True,
                bridge.Actions().Single(a => a.Key == "EDGE_OF_SHADOW").Availability.GetRawText());
            Assert.That(bridge.CompleteInput("edge-" + i), Is.True);
            Step(1.1);
        }
        Assert.That(bridge.Resource("MANA"), Is.LessThan(3000));
        Queue(DragonsongFight.Move.Short);
        Step(2.5);
        Assert.That(resolver.Released, Is.Zero);
        Assert.That(source.FindStatus(1178), Is.Null);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == 7393), Is.False);
    }

    [Test]
    public void HolySheltronCannotUseASyntheticTwentyFiveSecondGauge()
    {
        Start("PLD");
        Queue(DragonsongFight.Move.Short);
        Step(5.5);
        Queue(DragonsongFight.Move.Short);
        Step(5.5);
        Assert.That(resolver.Released, Is.EqualTo(2));
        Assert.That(bridge.Resource("OATH_GAUGE"), Is.Zero);
        Queue(DragonsongFight.Move.Short);
        Step(2.5);
        Assert.That(resolver.Released, Is.EqualTo(2));
    }

    [Test]
    public void NaturalPhaseChangeKeepsTheActualJobSessionAndItsCooldown()
    {
        Start("WAR");
        Queue(DragonsongFight.Move.Rampart);
        Step(1.5);
        Assert.That(resolver.Released, Is.EqualTo(1));
        Assert.That(source.FindStatus(1191, source.GameObjectId), Is.Not.Null);
        DragonsongZone.Nidhogg.Run(game.World);
        Queue(DragonsongFight.Move.Rampart);
        Step(2.5);
        Assert.That(Models()[source], Is.SameAs(bridge));
        Assert.That(resolver.Released, Is.EqualTo(1));
    }

    [Test]
    public void ObservedPureOfHeartReservesTheLastSoilStackUntilTheCastIsCancelled()
    {
        Start("SCH");
        game.World.Numbers = DragonsongNumbers.For("P4.5");
        owned.TryBind(boss, out var enemy);
        Assert.That(bridge.Press("RUIN_II", "combat", [enemy!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("combat"), Is.True);
        Step(2.5);
        Assert.That(bridge.Press("CHAIN_STRATAGEM", "chain", [enemy!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("chain"), Is.True);
        Step(1);
        Assert.That(bridge.Press("AETHERFLOW", "flow", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("flow"), Is.True);
        Step(1);
        for (var i = 0; i < 2; i++)
        {
            Assert.That(bridge.Press("ENERGY_DRAIN", "drain" + i, [enemy!], false, true), Is.True);
            Assert.That(bridge.CompleteInput("drain" + i), Is.True);
            Step(1.2);
        }
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        CombatJobModelAction? Select() => (CombatJobModelAction?)typeof(ClientCombatRuntime)
            .GetMethod("SelectNpcOffense", Private)!.Invoke(runtime, [source, preset!, bridge, enemy!, false]);
        Assert.That(bridge.Resource("AETHERFLOW"), Is.EqualTo(1));
        // A ready GCD takes precedence. Test Drain inside a real weave window.
        Assert.That(Select()?.Key, Is.EqualTo("BIOLYSIS"));
        Assert.That(bridge.Press("BIOLYSIS", "dot", [enemy!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("dot"), Is.True);
        Step(.8);
        Assert.That(Select()?.Key, Is.EqualTo("ENERGY_DRAIN"));
        boss.Cast(DragonsongActions.PureOfHeart);
        Assert.That(Select()?.Key, Is.Not.EqualTo("ENERGY_DRAIN"));
        Assert.That(bridge.Resource("AETHERFLOW"), Is.EqualTo(1));
        boss.CancelCast(CastCancelReason.Interrupted);
        Assert.That(Select()?.Key, Is.EqualTo("ENERGY_DRAIN"));
    }

    [Test]
    [TestCase(.6, 190u)]
    [TestCase(.2, 7434u)]
    [TestCase(.2, 190u, true)]
    public void ScholarKeepsThePlannedSoilStackForRoutineHealingButCanSpendItForAnEmergency(double health, uint expected, bool ultimateEnd = false)
    {
        Start("SCH");
        game.World.Numbers = DragonsongNumbers.For("P4.5");
        PrepareP6Eos();
        owned.TryBind(boss, out var enemy);
        Assert.That(bridge.Press("RUIN_II", "combat", [enemy!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("combat"), Is.True);
        Step(2.5);
        Assert.That(bridge.Press("CHAIN_STRATAGEM", "chain", [enemy!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("chain"), Is.True);
        Step(1);
        Assert.That(bridge.Press("AETHERFLOW", "flow", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("flow"), Is.True);
        Step(1);
        for (var i = 0; i < 2; i++)
        {
            Assert.That(bridge.Press("ENERGY_DRAIN", "drain" + i, [enemy!], false, true), Is.True);
            Assert.That(bridge.CompleteInput("drain" + i), Is.True);
            Step(1.2);
        }
        if (ultimateEnd)
        {
            var fight = (DragonsongFight)DragonsongNumbers.For("P2")!;
            game.World.Numbers = fight;
            fight.SourceOwnsActions = true;
            fight.SourceOwnsP1Support = true;
            SetP6Clock(153);
            fight.PlanUltimateEndSupport(game.World, () => boss);
        }
        else boss.Cast(DragonsongActions.PureOfHeart);
        fake.BattleCharas.Find(recipient.EntityId)!.Health = (uint)(recipient.MaxHealth * health);
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        object?[] args = [source, preset!, null];
        Assert.That((bool)typeof(ClientCombatRuntime).GetMethod("TryPrepareModelSupport", Private)!.Invoke(runtime, args)!, Is.True);
        var prepared = (PartySupportPlan)args[2]!;
        Assert.That(prepared.Cast.ActionId, Is.EqualTo(expected));
        Assert.That(bridge.Resource("AETHERFLOW"), Is.EqualTo(1));
        runtime.CancelPrepared(source, prepared.Cast);
    }

    [Test]
    public void AnObservedRaidwideTriggersRecoveryBeforeTheOrdinaryLowHpThreshold()
    {
        Start("WHM", sourceRole: PartyRole.RegenHealer);
        game.World.Numbers = DragonsongNumbers.For("P4.5");
        // Isolate injury-driven recovery from discretionary Rapture for Blood Lily.
        for (var spent = 0; bridge.Resource("LILLIES") > 0 && spent < 4; spent++)
        {
            var input = $"earlier-solace-{spent}";
            Assert.That(bridge.Press("AFFLATUS_SOLACE", input, [actor], true, true), Is.True);
            Assert.That(bridge.CompleteInput(input), Is.True);
            Step(2.6);
        }
        Assert.That(bridge.Resource("LILLIES"), Is.Zero);
        Assert.That(bridge.Press("PRESENCE_OF_MIND", "haste", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("haste"), Is.True);
        Step(1);
        fake.BattleCharas.Find(recipient.EntityId)!.Health = recipient.MaxHealth * 9 / 10;
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        bool Prepare(out PartySupportPlan? plan)
        {
            object?[] args = [source, preset!, null];
            var accepted = (bool)typeof(ClientCombatRuntime).GetMethod("TryPrepareModelSupport", Private)!.Invoke(runtime, args)!;
            plan = (PartySupportPlan?)args[2];
            return accepted;
        }
        Assert.That(Prepare(out var early), Is.False, () => $"Unexpected action {early?.Cast.ActionId} on {early?.Target.EntityId}");
        boss.Casting.NativeCast(25316, FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, 0, 6f, false);
        boss.Casting.BeginActionExecution(Guid.NewGuid());
        Assert.That(P6Fight.ObservesRaidwide(game.World, 8), Is.True);
        Assert.That(Prepare(out var recovery), Is.True);
        Assert.That(recovery!.Target, Is.SameAs(recipient));
        var before = recipient.Health;
        Assert.That(resolver.BeginPrepared(game.World, source, preset!, recovery.Cast), Is.True);
        Assert.That(resolver.ResolveSupportPrepared(game.World, source, recipient, preset!, Guid.NewGuid(), recovery.Cast), Is.True);
        Step(2);
        Assert.That(recipient.Health, Is.GreaterThan(before));
    }

    [Test]
    public void SacredSoilRequiresAndSpendsTheActualAetherflowAtItsAcceptedGroundPoint()
    {
        Start("SCH");
        owned.TryBind(boss, out var enemy);
        Assert.That(bridge.Press("RUIN_II", "combat", [enemy!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("combat"), Is.True);
        Step(2.5);
        Queue(DragonsongFight.Move.HealerField);
        Step(2.5);
        Assert.That(resolver.Released, Is.Zero);
        Assert.That(bridge.Press("AETHERFLOW", "flow", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("flow"), Is.True);
        Step(1);
        var flow = bridge.Resource("AETHERFLOW");
        Queue(DragonsongFight.Move.HealerField);
        Step(1.5);
        Assert.That(resolver.Released, Is.EqualTo(1));
        Assert.That(bridge.Resource("AETHERFLOW"), Is.EqualTo(flow - 1));
        Assert.That(source.FindStatus(299, source.GameObjectId), Is.Not.Null);
        Assert.That(fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == 188).Effect.Position,
            Is.EqualTo(source.Proxy!.Position));
    }

    [Test]
    public void FriendlyRequiredActionDoesNotAuthorizeAHostileOrUnseatedRecipient()
    {
        Start("WHM");
        NpcCombatPresets.TryGet(24, out var preset);
        Assert.That(resolver.TryPrepareRequiredAction(game.World, source, preset!, new(7432, boss, "invalid"), out _), Is.False);
        var stale = recipient;
        game.World.SeatParty(new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsA }.Roster(22));
        Assert.That(resolver.TryPrepareRequiredAction(game.World, source, preset!, new(7432, stale, "stale"), out _), Is.False);
    }

    private void CancelBeforeRelease(DragonsongFight.Move move)
    {
        // Queue runs the combat update and releases an instant inline. Stop
        // between admission and confirmation to exercise an actual reservation.
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        var intent = DragonsongFight.Intent(source, move, boss, null)!;
        Assert.That(resolver.TryPrepareRequiredAction(game.World, source, preset!, intent, out var cast), Is.True);
        Assert.That(resolver.BeginPrepared(game.World, source, preset!, cast!), Is.True);
        source.AiEnabled = false;
        resolver.CancelPrepared(source, cast!);
        Assert.That(resolver.ResolveSupportPrepared(game.World, source, intent.Target, preset!, Guid.NewGuid(), cast!), Is.False);
        Step(1.5);
    }

    [TestCase("wrong-owner")]
    [TestCase("stale-cancel")]
    [TestCase("stale-release")]
    public void OnlyTheStartedInputCanRetireACast(string attempt)
    {
        Start("WAR");
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        var intent = DragonsongFight.Intent(source, DragonsongFight.Move.Rampart, boss, null)!;
        var world = game.World;
        Assert.That(resolver.TryPrepareRequiredAction(world, source, preset!, intent, out var stale), Is.True);
        Assert.That(resolver.TryPrepareRequiredAction(world, source, preset!, intent, out var started), Is.True);
        Assert.That(resolver.BeginPrepared(world, source, preset!, started!), Is.True);
        if (attempt == "wrong-owner")
            resolver.CancelPrepared(world.Party.AllMembers().OfType<SimPartyNpc>().First(bot => bot != source), started!);
        else if (attempt == "stale-cancel")
            resolver.CancelPrepared(source, stale!);
        else
            Assert.That(resolver.ResolveSupportPrepared(world, source, intent.Target, preset!, Guid.NewGuid(), stale!), Is.False);

        Assert.That(resolver.ResolveSupportPrepared(world, source, intent.Target, preset!, Guid.NewGuid(), started!), Is.True);
        Assert.That(resolver.ResolveSupportPrepared(world, source, intent.Target, preset!, Guid.NewGuid(), started!), Is.False);
        Assert.That(resolver.Released, Is.EqualTo(1));
        Assert.That(fake.BattleCharas.ActionEffects.Count(effect => effect.Effect.ActionId == 7531), Is.EqualTo(1));
    }

    [Test]
    public void CancelledReservationDoesNotSpendTheSourceCooldownOrGenerateAStatus()
    {
        Start("WAR");
        CancelBeforeRelease(DragonsongFight.Move.Rampart);
        Assert.That(resolver.Released, Is.Zero);
        Assert.That(bridge.Actions().Single(a => a.ActionId == 7531).Ready, Is.True);
        Assert.That(source.ActiveStatusSnapshot.Any(s => s.StatusId == 1191), Is.False);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == 7531), Is.False);
    }

    private SimEnemy ExtraEnemy(Vector3 position, bool hostile = true, bool targetable = true)
    {
        var enemy = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.KingThordan,
            Level: 90, IsHostile: hostile, Targetable: targetable))!;
        enemy.SetPosition(position);
        return enemy;
    }

    [TestCase("PLD")]
    [TestCase("WAR")]
    [TestCase("DRK")]
    [TestCase("GNB")]
    public void ReprisalUsesOneRealCooldownAndAppliesToActualNearbyEnemies(string job)
    {
        Start(job, enemyArea: true);
        var second = ExtraEnemy(new(0, 0, 4));
        var far = ExtraEnemy(new(30, 0, 0));
        var friendly = ExtraEnemy(new(0, 0, 1), hostile: false);
        var hidden = ExtraEnemy(new(0, 0, 1), targetable: false);
        Queue(DragonsongFight.Move.Reprisal);
        Step(.5);
        Assert.That(boss.FindStatus(1193, source.GameObjectId), Is.Null, "The original source callback has not applied yet.");
        Step(1);
        Assert.That(resolver.Released, Is.EqualTo(1));
        Assert.That(bridge.EnemyAreaMitigationReleases, Has.Count.EqualTo(1));
        foreach (var target in new[] { boss, second })
            Assert.That(target.FindStatus(1193, source.GameObjectId), Is.Not.Null);
        foreach (var target in new SimCharacter[] { source, recipient, far, friendly, hidden })
            Assert.That(target.ActiveStatusSnapshot.Any(s => s.StatusId == 1193), Is.False);
        var packet = fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == 7535).Effect;
        Assert.That(packet.AnimationTarget, Is.EqualTo(source.GameObjectId));
        Assert.That(packet.Targets!.Select(t => t.Id), Is.EquivalentTo(new[] { boss.GameObjectId, second.GameObjectId }));
        Assert.That(boss.FindStatus(1193, source.GameObjectId)!.RemainingTime, Is.InRange(8.5f, 10f));
        Queue(DragonsongFight.Move.Reprisal);
        Step(2.5);
        Assert.That(resolver.Released, Is.EqualTo(1));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 7535), Is.EqualTo(1));
        Assert.That(bridge.Actions().Single(a => a.ActionId == 7535).Ready, Is.False);
    }

    [Test]
    public void ReprisalChecksApplicationRangeAndDoesNotBecomeAnAura()
    {
        Start("WAR", enemyArea: true);
        Queue(DragonsongFight.Move.Reprisal);
        Step(.2);
        boss.SetPosition(new Vector3(30, 0, 0));
        Step(1);
        Assert.That(bridge.EnemyAreaMitigationReleases.Single().Targets, Is.Empty);
        boss.SetPosition(new Vector3(0, 0, 1));
        Step(1);
        Assert.That(boss.FindStatus(1193, source.GameObjectId), Is.Null, "Entering after application cannot acquire the debuff.");
        Assert.That(source.ActiveStatusSnapshot.Any(s => s.StatusId == 1193), Is.False);
    }

    [Test]
    public void ReprisalIncludesTheEnemyHitboxButNotTheCastersHitbox()
    {
        Start("WAR", enemyArea: true);
        var edge = 5 + boss.HitboxRadius;
        boss.SetPosition(new Vector3(edge - .01f, 0, 0));
        var outside = ExtraEnemy(new(30, 0, 0));
        outside.SetPosition(new Vector3(5 + outside.HitboxRadius + .01f, 0, 0));
        Queue(DragonsongFight.Move.Reprisal);
        Step(1.5);
        Assert.That(boss.FindStatus(1193, source.GameObjectId), Is.Not.Null);
        Assert.That(outside.FindStatus(1193, source.GameObjectId), Is.Null);
    }

    [Test]
    public void RemovedOrExpiredReprisalCannotBeRecreatedBySourceStateSynchronization()
    {
        Start("WAR", enemyArea: true);
        var other = ExtraEnemy(new(0, 0, 3));
        Queue(DragonsongFight.Move.Reprisal);
        Step(1.5);
        Assert.That(boss.FindStatus(1193, source.GameObjectId), Is.Not.Null);
        boss.RemoveStatus(1193, source.GameObjectId);
        Step(1);
        Assert.That(boss.FindStatus(1193, source.GameObjectId), Is.Null);
        Assert.That(other.FindStatus(1193, source.GameObjectId), Is.Not.Null);
        Step(10);
        Assert.That(other.FindStatus(1193, source.GameObjectId), Is.Null);
        Assert.That(bridge.EnemyAreaMitigationReleases, Has.Count.EqualTo(1));
    }

    [Test]
    public void CancelledReprisalReservationDoesNotSpendItsActualCooldown()
    {
        Start("WAR", enemyArea: true);
        CancelBeforeRelease(DragonsongFight.Move.Reprisal);
        Assert.That(resolver.Released, Is.Zero);
        Assert.That(bridge.Actions().Single(a => a.ActionId == 7535).Ready, Is.True);
        Assert.That(bridge.EnemyAreaMitigationReleases, Is.Empty);
        Assert.That(boss.FindStatus(1193, source.GameObjectId), Is.Null);
    }

    [TestCase(DragonsongFight.Move.Rampart, 7531u, (ushort)1191)]
    [TestCase(DragonsongFight.Move.Reprisal, 7535u, (ushort)1193)]
    public void StoppingAiAfterAnInstantReleaseCannotRefundIt(DragonsongFight.Move move, uint action, ushort status)
    {
        Start("WAR", enemyArea: true);
        Queue(move);
        Assert.That(resolver.Released, Is.EqualTo(1));
        source.AiEnabled = false;
        Step(1.5);
        Assert.That(bridge.Actions(action).Single(a => a.ActionId == action).Ready, Is.False);
        SimCharacter recipientOfMove = move == DragonsongFight.Move.Rampart ? source : boss;
        Assert.That(recipientOfMove.FindStatus(status, source.GameObjectId), Is.Not.Null);
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == action), Is.EqualTo(1));
    }

    [Test]
    public void CancelledPendingReprisalCannotBeReplayedAfterItsSourceCallback()
    {
        Start("WAR", enemyArea: true);
        Assert.That(bridge.Press("REPRISAL", "cancel-area", [actor], true, true), Is.True);
        Step(1);
        Assert.That(bridge.EnemyAreaMitigationReleases, Is.Empty);
        Assert.That(bridge.CancelInput("cancel-area"), Is.True);
        Step(1);
        Assert.That(bridge.EnemyAreaMitigationReleases, Is.Empty);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == 7535), Is.False);
        Assert.That(boss.FindStatus(1193, source.GameObjectId), Is.Null);
    }

    [Test]
    public void ReprisalStatusSurvivesNaturalPhaseSetupButIsClearedWithItsSession()
    {
        Start("WAR", enemyArea: true);
        Queue(DragonsongFight.Move.Reprisal);
        Step(1.5);
        var original = boss.FindStatus(1193, source.GameObjectId);
        Assert.That(original, Is.Not.Null);
        DragonsongZone.Nidhogg.Run(game.World);
        Step(.5);
        Assert.That(boss.FindStatus(1193, source.GameObjectId), Is.SameAs(original));
        Assert.That(bridge.Actions().Single(a => a.ActionId == 7535).Ready, Is.False);
        bridge.Dispose();
        Assert.That(boss.FindStatus(1193, source.GameObjectId), Is.Null);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void UncertainReprisalResponseCannotGrantOrReplayTheDebuff(bool throws)
    {
        Start("WAR", enemyArea: true);
        fake.BattleCharas.Find(source.EntityId)!.ActionEffectReceipt = (_, _) =>
            throws ? throw new InvalidOperationException("Injected uncertain area response.") : 0u;
        Assert.That(bridge.Press("REPRISAL", "uncertain-area", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("uncertain-area"), Is.True);
        fake.Frame(.7f, game.Tick);
        bridge.Advance(.7);
        Assert.That(bridge.Faulted, Is.True);
        Assert.That(bridge.EnemyAreaMitigationReleases, Is.Empty);
        Assert.That(boss.FindStatus(1193, source.GameObjectId), Is.Null);
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 7535), Is.EqualTo(1));
        Assert.Throws<InvalidOperationException>(() => bridge.CompleteInput("uncertain-area"));
        Assert.Throws<InvalidOperationException>(() => bridge.Advance(1));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 7535), Is.EqualTo(1));
    }

    [Test]
    public void ReprisalRejectsAHostileInputAndCannotBorrowTheLevel90ContractForOtherLevels()
    {
        Start("WAR", enemyArea: true);
        owned.TryBind(boss, out var enemy);
        Assert.Throws<InvalidOperationException>(() => bridge.Press("REPRISAL", "invalid-area", [enemy!], false, true));
        Assert.That(bridge.Actions().Single(a => a.ActionId == 7535).Ready, Is.True);
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        foreach (var level in new[] { 70, 80, 100 })
            Assert.Throws<InvalidOperationException>(() => new CombatJobModelBridge(engine.Dispatch, owned,
                bridge.NativeMetadata, _ => { }, "unsupported-area", "WAR", actor, preset!.Profile with { Level = level },
                preset.Action.Formula, enemyAreaMitigationProfile: CombatEnemyAreaMitigation.Profile90));
    }

    [Test]
    public void ProductionNpcFactoryUsesTheConfiguredPartyStatContract()
    {
        Start("WAR");
        Models().Remove(source);
        bridge.Dispose();
        var preset = NpcCombatFixture.Preset(source.ClassJob);
        bridge = runtime.GetOrCreateNpcModel(source, preset)!;
        var expected = CombatConfiguredPartyAttributes.ComposeNpc(preset!, game.World.Party.AllMembers().Select(member => (uint)member.Proxy!.ClassJob).ToArray());
        var actual = (CombatNumericProfile)typeof(CombatJobModelBridge).GetField("originalProfile", Private)!.GetValue(bridge)!;
        Assert.That(actual, Is.EqualTo(expected.Profile));
        Assert.That(actual.MainStat, Is.GreaterThan(preset!.Profile.MainStat));
    }

    [Test]
    public void ProductionNpcFactoryWaitsForTheActualPlayerJobBeforeComposingPartyStats()
    {
        Start("WAR");
        Models().Remove(source);
        bridge.Dispose();
        var preset = NpcCombatFixture.Preset(source.ClassJob);

        fake.BattleCharas.Player.ClassJob = 0;
        Assert.That(runtime.GetOrCreateNpcModel(source, preset), Is.Null);
        fake.BattleCharas.Player.ClassJob = 22;
        bridge = runtime.GetOrCreateNpcModel(source, preset)!;
        Assert.That(bridge, Is.Not.Null);
    }

    [Test]
    public void ProductionScholarFactoryBroadcastsOnlyItsSelectedConfirmedPartyDefense()
    {
        Start("SCH");
        Models().Remove(source);
        bridge.Dispose();
        var preset = NpcCombatFixture.Preset(source.ClassJob);
        bridge = runtime.GetOrCreateNpcModel(source, preset)!;
        Assert.That(bridge.EncounterPartyDefenseProfile, Is.EqualTo(CombatEncounterPartyDefense.Profile90));
        Queue(DragonsongFight.Move.HealerBig);
        Step(1);
        Assert.That(resolver.Released, Is.EqualTo(1));
        owned.SynchronizePartyEffects(actor, bridge.ConfirmedGrants(), id => (CombatJobActionMetadata?)typeof(ClientCombatRuntime)
            .GetMethod("NpcModelActionMetadata", Private)!.Invoke(runtime, [source, id]));
        Assert.That(recipient.FindStatus(2711, source.GameObjectId), Is.Not.Null);
    }

    [Test]
    public void ProductionDragonsongModelFactoryEnablesTheVersionedEnemyAreaContract()
    {
        Start("WAR");
        Models().Remove(source);
        bridge.Dispose();
        var preset = NpcCombatFixture.Preset(source.ClassJob);
        bridge = runtime.GetOrCreateNpcModel(source, preset)!;
        Assert.That(bridge.EnemyAreaMitigationEnabled, Is.True);
        Assert.That(bridge.RoleResistanceEnabled, Is.True);
        Queue(DragonsongFight.Move.Reprisal);
        Step(1.5);
        Assert.That(boss.FindStatus(1193, source.GameObjectId), Is.Not.Null);
        Queue(DragonsongFight.Move.KnockbackResistance);
        ResistanceStep(1);
        Assert.That(source.HasConfirmedKnockbackImmunity, Is.True);
    }

    [Test]
    public void SourceDeathBeforeReprisalApplicationCannotPublishThePredictedDebuff()
    {
        Start("WAR", enemyArea: true);
        Queue(DragonsongFight.Move.Reprisal);
        Step(.2);
        game.GodMode = false;
        Assert.That(source.Die(0u), Is.True);
        Step(1);
        Assert.That(bridge.EnemyAreaMitigationReleases, Is.Empty);
        Assert.That(boss.FindStatus(1193, source.GameObjectId), Is.Null);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == 7535), Is.False);
    }

    [Test]
    public void SessionCleanupCannotRemoveAnExternallyRevisedStatusInstance()
    {
        Start("WAR", enemyArea: true);
        Queue(DragonsongFight.Move.Reprisal);
        Step(1.5);
        var replacement = boss.AddStatus(1193, 20, sourceObject: source.GameObjectId);
        bridge.Dispose();
        Assert.That(replacement, Is.Not.Null);
        Assert.That(boss.FindStatus(1193, source.GameObjectId), Is.SameAs(replacement));
    }
}
