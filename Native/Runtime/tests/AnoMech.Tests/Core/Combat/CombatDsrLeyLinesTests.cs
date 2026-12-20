using System.Numerics;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed partial class CombatDsrLeyLinesTests
{
    private sealed class GroundInput(ILocalPlayerInput inner) : ILocalPlayerInput, IPlayerGroundActionReadback
    {
        internal ushort Sequence = 51;
        internal uint AcceptedAction = 3573;
        internal Vector3 Point;
        public bool TryGetGroundAction(ushort sequence, uint action, out Vector3 position)
        { position = Point; return Sequence == sequence && AcceptedAction == action; }
        public event Action<ActionType, uint, ulong>? ActionExecuted { add => inner.ActionExecuted += value; remove => inner.ActionExecuted -= value; }
        public bool MovementInputActive => inner.MovementInputActive;
        public bool IsJumping => inner.IsJumping;
        public bool IsAutoAttacking => inner.IsAutoAttacking;
        public bool PollActionUsed() => inner.PollActionUsed();
        public bool PollCancelCast() => inner.PollCancelCast();
        public IReadOnlyCollection<(uint ActionId, ActionType Type)> RecentActions => inner.RecentActions;
        public void Steer(Vector2? direction, float speed) => inner.Steer(direction, speed);
        public void SteerTo(Vector3 destination, float speed, float tolerance) => inner.SteerTo(destination, speed, tolerance);
        public void Dispose() { }
    }
    private FakeGame fake = null!;
    private Game game = null!;
    private EmbeddedJobEngine engine = null!;
    private OwnedWorldCombatTransport owned = null!;
    private CombatJobNativeData data = null!;
    private SimCharacter caster = null!;
    private CombatActorToken source = null!;
    private GroundInput ground = null!;
    private readonly List<CombatJobModelBridge> models = [];

    [SetUp] public void Start()
    {
        fake = FakeGame.Install(); game = new() { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); fake.Frame(.1f, game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new LocalPartyProvider(), null, 0, 7));
        fake.Frame(.1f, game.Tick);
        foreach (var member in game.World.Party.AllMembers())
        { if (member is SimPartyNpc npc) npc.AiEnabled = false; member.SetPosition(Vector3.Zero); }
        owned = new(game.World, Guid.NewGuid(), () => 1, () => true, () => true);
        engine = new(); data = CombatJobNativeData.LoadEmbedded();
        ground = new(fake.PlayerInput); Natives.PlayerInput = ground;
    }
    [TearDown] public void Stop()
    { foreach (var model in models) model.Dispose(); models.Clear(); engine.Dispose(); game.Dispose(); }
    private CombatJobModelBridge Model(string? selection = CombatDsrLeyLinesRules.Profile90, int level = 90,
        string job = "BLM", bool numeric = true, bool local = false, string? rotation = null)
    {
        caster = local ? game.Player! : (SimPartyNpc)game.World.Party.Get(0)!;
        var identity = CombatJobCatalog.Jobs.Single(j => j.Key == job);
        fake.BattleCharas.Find(caster.EntityId)!.ClassJob = (byte)identity.JobId;
        fake.BattleCharas.Find(caster.EntityId)!.Level = (byte)level;
        Assert.That(owned.TryBind(caster, out var token), Is.True); source = token!;
        ground.Point = caster.Proxy!.Position;
        NpcCombatPresets.TryGet(identity.JobId, out var preset);
        var attributes = new CombatHitAttributes(2000, 1500, preset!.Profile.Determination,
            level == 100 ? Math.Max(420, preset.SkillSpeed) : preset.SkillSpeed, preset.SpellSpeed);
        var id = "dsr-ley-" + models.Count;
        var model = new CombatJobModelBridge(engine.Dispatch, owned, data.Action, _ => { }, id, job, source,
            selection == CombatDsrLeyLinesRules.Profile100 ? preset.Profile with
                { Level = 100, BaseMain = 440, BaseSub = 420, LevelDiv = 2780, AttackPowerCoefficient = 237, Tenacity = 420 } :
                preset.Profile with { Level = level }, preset.Action.Formula,
            new { criticalHit = attributes.CriticalHit, directHit = attributes.DirectHit, determination = attributes.Determination,
                skillSpeed = attributes.SkillSpeed, spellSpeed = attributes.SpellSpeed, procMode = "Never" }, data, localPlayer: local,
            hitSettlement: numeric && level is 90 or 100 ? new(level == 90 ? CombatHitSettlement.Level90 : CombatHitSettlement.Level100, attributes, () => new(.999m, .999m, 1)) : null,
            sourceRevision: () => engine.SessionRevision(id), dsrLeyLinesProfile: selection, jobRotationProfile: rotation);
        model.SetFriendlyParty([source]); models.Add(model); return model;
    }
    private void Press(CombatJobModelBridge model, string sequence = "one", bool complete = true, ushort native = 0)
    {
        Assert.That(model.Press("LEY_LINES", sequence, [source], true, true, [source], nativeSequence: native,
            groundPosition: caster.Proxy!.Position), Is.True, model.Failure);
        if (complete) Assert.That(model.CompleteInput(sequence), Is.True, model.Failure);
    }
    private void Step(CombatJobModelBridge model, double seconds, bool singleFrame = false)
    {
        for (var elapsed = 0d; elapsed < seconds - 1e-7;)
        {
            var dt = Math.Min(singleFrame ? seconds : .05, seconds - elapsed); elapsed += dt;
            fake.Frame((float)dt, d => { game.Events.Advance(d); game.World.Tick(d); }); model.Advance(dt);
        }
    }
    private bool Has(ushort id) => caster.FindStatus(id, caster.GameObjectId) is { IsActive: true, RemainingTime: > 0 };
    private static JsonElement Field(CombatJobModelBridge model) => model.Snapshot.GetProperty("dsrLeyLines");
    private static JsonElement Resource(CombatJobModelBridge model) => model.Snapshot.GetProperty("resources").EnumerateArray().Single(r => r.GetProperty("key").GetString() == "LEY_LINES");
    private static CombatJobModelAction Fire(CombatJobModelBridge model) => model.Actions().Single(a => a.Key == "FIRE");
    private int Releases => fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 3573u);
    private void AssertInactive(CombatJobModelBridge model)
    { Assert.That(Has(737), Is.False); Assert.That(Has(738), Is.False); Assert.That(Field(model).GetProperty("enabled").GetBoolean(), Is.False); }

    [TestCase(false)] [TestCase(true)]
    public void OriginalGroundInputAndReceiptPrecedeOriginalDelayedApplication(bool local)
    {
        var model = Model(local: local); var point = caster.Proxy!.Position; var hp = caster.Health;
        Press(model, native: local ? (ushort)51 : (ushort)0);
        Assert.That(Releases, Is.EqualTo(1)); AssertInactive(model);
        var effect = fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == 3573u).Effect;
        Assert.That(effect.Position, Is.EqualTo(point)); Assert.That(effect.SourceSequence, Is.EqualTo(local ? 51 : 0));
        Step(model, .48); AssertInactive(model); Step(model, .02);
        Assert.That(Has(737), Is.True); Assert.That(Has(738), Is.True); Assert.That(caster.Health, Is.EqualTo(hp));
        Assert.That(Field(model).GetProperty("applicationTime").GetDouble(), Is.EqualTo(.49).Within(.00001));
        Assert.That(caster.FindStatus(737, caster.GameObjectId)!.RemainingTime, Is.EqualTo(19.99).Within(.03));
        Assert.That(Field(model).GetProperty("receipt").GetUInt32(), Is.GreaterThan(0));
        Assert.That(model.CompleteInput("one"), Is.True); Assert.That(Releases, Is.EqualTo(1));
        Assert.That(data.Action(3573u)!.CanTargetSelf, Is.False);
    }
    [TestCase(90)] [TestCase(100)]
    public void LocalHasteFollowsOnlyThePlayersOwnCircleOfPower(int level)
    {
        var model = Model(level == 90 ? CombatDsrLeyLinesRules.Profile90 : CombatDsrLeyLinesRules.Profile100, level, local: true);
        byte Haste() => AnoMech.Core.UserActions.UserActions.OwnedPersonalHaste(game.Player!, 25);
        Press(model, native: 51);
        Assert.That(Haste(), Is.EqualTo(100));
        Step(model, 1);
        Assert.That(Haste(), Is.EqualTo(85));
        caster.SetPosition(new Vector3(3.01f, 0, 0)); _ = Fire(model);
        Assert.That(Has(737), Is.True);
        Assert.That(Haste(), Is.EqualTo(100));
        caster.SetPosition(Vector3.Zero); _ = Fire(model);
        Assert.That(Haste(), Is.EqualTo(85));
        Step(model, 20, singleFrame: true);
        Assert.That(Haste(), Is.EqualTo(100));
    }

    [Test] public void SourceApplicationWithoutReceiptDoesNotGrantOrHasteAndLateReceiptDoesNotRestartTimer()
    {
        var model = Model(); var baseline = Fire(model); Press(model, complete: false); Step(model, 1);
        Assert.That(Releases, Is.Zero); AssertInactive(model); Assert.That(Resource(model).GetProperty("value").GetInt32(), Is.EqualTo(1));
        Assert.That(Fire(model).CastSeconds, Is.EqualTo(baseline.CastSeconds));
        Assert.That(model.CompleteInput("one"), Is.True); Assert.That(Has(737), Is.True); Assert.That(Has(738), Is.True);
        Assert.That(caster.FindStatus(737, caster.GameObjectId)!.RemainingTime, Is.EqualTo(19.49).Within(.03));
    }
    [Test] public void MoveOutAndBackChangesOriginalHasteWithoutMovingOrRefreshingTheField()
    {
        var model = Model(); var bare = Fire(model); Press(model); Step(model, 1);
        var faster = Fire(model); Assert.That(faster.CastSeconds, Is.LessThan(bare.CastSeconds));
        Assert.That(faster.RecastSeconds, Is.LessThan(bare.RecastSeconds));
        var expiry = Field(model).GetProperty("remaining").GetDouble(); var cooldown = model.Snapshot.GetProperty("cooldowns").GetRawText();
        caster.SetPosition(new Vector3(3.01f, 0, 0)); var outside = Fire(model);
        Assert.That(Has(737), Is.True); Assert.That(Has(738), Is.False);
        Assert.That(outside.CastSeconds, Is.EqualTo(bare.CastSeconds)); Assert.That(outside.RecastSeconds, Is.EqualTo(bare.RecastSeconds));
        Assert.That(model.Snapshot.GetProperty("cooldowns").GetRawText(), Is.EqualTo(cooldown));
        caster.SetPosition(new Vector3(2.99f, 0, 0)); var back = Fire(model);
        Assert.That(back.CastSeconds, Is.EqualTo(faster.CastSeconds)); Assert.That(back.RecastSeconds, Is.EqualTo(faster.RecastSeconds));
        Assert.That(Has(738), Is.True); Assert.That(Field(model).GetProperty("remaining").GetDouble(), Is.EqualTo(expiry));
        Assert.That(Releases, Is.EqualTo(1));
    }
    [TestCase(false)] [TestCase(true)]
    public void RetraceMovesOnlyTheConfirmedFieldUntilItsOriginalExpiry(bool local)
    {
        var model = Model(CombatDsrLeyLinesRules.Profile100, 100, local: local);
        var bare = Fire(model).CastSeconds;
        Press(model, native: local ? (ushort)51 : (ushort)0);
        Step(model, 1.2);
        var original = Field(model);
        caster.SetPosition(new Vector3(8, 0, 0));
        Assert.That(Fire(model).CastSeconds, Is.EqualTo(bare));
        ground.Point = caster.Proxy!.Position;
        ground.Sequence = 52;
        ground.AcceptedAction = 36988;
        bool Move() => model.Press("RETRACE", "move", [source], true, true, [source],
            nativeSequence: local ? (ushort)52 : (ushort)0, groundPosition: ground.Point);
        Assert.That(Move(), Is.True);
        Assert.That(Fire(model).CastSeconds, Is.EqualTo(bare));
        Assert.That(Field(model).GetProperty("remaining").GetDouble(), Is.EqualTo(original.GetProperty("remaining").GetDouble()));
        Assert.That(model.CompleteInput("move"), Is.True);
        Assert.That(Fire(model).CastSeconds, Is.LessThan(bare));
        Assert.That(Field(model).GetProperty("instance").GetString(), Is.EqualTo(original.GetProperty("instance").GetString()));
        Assert.That(Move() && model.CompleteInput("move"), Is.True);
        ground.Point += Vector3.UnitX;
        Assert.Throws<InvalidOperationException>(() => Move());
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 36988), Is.EqualTo(1));
        Assert.That(model.SecondsToNextCharge("cd_RETRACE"), Is.EqualTo(40).Within(.001));
        caster.SetPosition(Vector3.Zero);
        Assert.That(Fire(model).CastSeconds, Is.EqualTo(bare));
        Step(model, 19.4, singleFrame: true);
        AssertInactive(model);
    }

    [TestCase(false)] [TestCase(true)]
    public void CancelledOrExpiredRetraceCannotMoveOrReviveAField(bool expire)
    {
        var model = Model(CombatDsrLeyLinesRules.Profile100, 100);
        Press(model); Step(model, 1);
        caster.SetPosition(new Vector3(8, 0, 0));
        Assert.That(model.Press("RETRACE", "move", [source], true, true, [source], groundPosition: caster.Proxy!.Position), Is.True);
        if (expire) Step(model, 20, singleFrame: true);
        else Assert.That(model.CancelInput("move"), Is.True);
        model.CompleteInput("move");
        _ = Fire(model);
        Assert.That(Has(738), Is.False);
        caster.SetPosition(Vector3.Zero); _ = Fire(model);
        Assert.That(Has(737), Is.EqualTo(!expire));
        Assert.That(Has(738), Is.EqualTo(!expire));
    }

    [Test] public void MoveBeforeApplicationAndLateReleaseUseFrozenOriginalGroundPoint()
    {
        var model = Model(); var point = caster.Proxy!.Position; Press(model, complete: false);
        caster.SetPosition(new Vector3(5, 0, 0)); Step(model, 1); AssertInactive(model);
        Assert.That(model.CompleteInput("one"), Is.True); Assert.That(Has(737), Is.True); Assert.That(Has(738), Is.False);
        Assert.That(fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == 3573u).Effect.Position, Is.EqualTo(point));
        caster.SetPosition(Vector3.Zero); _ = Fire(model); Assert.That(Has(738), Is.True);
    }
    [Test] public void FilteredAndFullQueriesReflectActualGeometryWithoutExtraMutationWhenUnchanged()
    {
        var model = Model(); Press(model); Step(model, 1);
        foreach (var distance in new[] { 0f, 3.01f, 3f, 2.99f, 4f, 0f })
        {
            caster.SetPosition(new Vector3(distance, 0, 0));
            var filtered = model.ActionsForPriority(CombatJobModelBridge.PriorityQuery90, ["FIRE", "LEY_LINES"]).Single(a => a.Key == "FIRE");
            var full = Fire(model);
            Assert.That(filtered.Key, Is.EqualTo(full.Key)); Assert.That(filtered.Ready, Is.EqualTo(full.Ready));
            Assert.That(filtered.CastSeconds, Is.EqualTo(full.CastSeconds)); Assert.That(filtered.RecastSeconds, Is.EqualTo(full.RecastSeconds));
            Assert.That(filtered.ManaCost, Is.EqualTo(full.ManaCost)); Assert.That(filtered.Availability.GetRawText(), Is.EqualTo(full.Availability.GetRawText()));
            var state = model.Snapshot.GetRawText(); var provider = caster.FindStatus(737, caster.GameObjectId)!.Revision;
            _ = Fire(model); _ = model.ActionsForPriority(CombatJobModelBridge.PriorityQuery90, ["FIRE", "LEY_LINES"]);
            Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(state)); Assert.That(caster.FindStatus(737, caster.GameObjectId)!.Revision, Is.EqualTo(provider));
        }
    }
    [Test] public void OriginalExpiryAndTwoChargesCannotBeRefreshedByReentry()
    {
        var model = Model(); Press(model); Step(model, 20.51); AssertInactive(model);
        Assert.That(model.Actions(3573u).Single(a => a.Key == "LEY_LINES").Ready, Is.True);
        Press(model, "two"); Step(model, 20.51); AssertInactive(model);
        Assert.That(model.Actions(3573u).Single(a => a.Key == "LEY_LINES").Ready, Is.False);
        Assert.That(Releases, Is.EqualTo(2));
        Step(model, 30); Step(model, 30); Step(model, 19.05);
        Assert.That(model.Actions(3573u).Single(a => a.Key == "LEY_LINES").Ready, Is.True);
    }
    [TestCase(false)] [TestCase(true)] public void UnconfirmedCancellationKeepsOriginalSpentCooldownAndCannotReplay(bool afterApplication)
    {
        var model = Model(); Press(model, complete: false); if (afterApplication) Step(model, 1);
        var cooldowns = model.Snapshot.GetProperty("cooldowns").GetRawText(); Assert.That(model.CancelInput("one"), Is.True);
        Assert.That(model.Snapshot.GetProperty("cooldowns").GetRawText(), Is.EqualTo(cooldowns));
        Assert.That(model.CompleteInput("one"), Is.False); Step(model, 1); AssertInactive(model); Assert.That(Releases, Is.Zero);
        Assert.That(Field(model).GetProperty("retired").GetBoolean(), Is.True);
        Assert.That(Resource(model).GetProperty("value").GetInt32(), Is.EqualTo(1));
    }
    [Test] public void LongFrameworkStepAllowsNaturalHasteExpiryWithoutRetiringLiveOriginalField()
    {
        var model = Model(); Press(model); Step(model, 1); Step(model, 6, singleFrame: true);
        Assert.That(Has(737), Is.True); Assert.That(Has(738), Is.True); Assert.That(Field(model).GetProperty("enabled").GetBoolean(), Is.True);
        Assert.That(Field(model).GetProperty("remaining").GetDouble(), Is.EqualTo(13.49).Within(.01));
    }
    [TestCase("dispose")] [TestCase("phase")] [TestCase("death")]
    public void LifecycleRetiresOnlyTheCurrentGroundInstance(string kind)
    {
        var model = Model(); Press(model); Step(model, 1);
        if (kind == "dispose") model.Dispose();
        else if (kind == "phase") { game.World.SetDamageContext("after-P1"); _ = Fire(model); }
        else
        {
            var actor = fake.BattleCharas.Find(caster.EntityId)!; var hp = actor.Health; actor.Health = 0;
            Step(model, .1); actor.Health = hp; Step(model, .1);
        }
        Assert.That(Has(737), Is.False); Assert.That(Has(738), Is.False); Assert.That(Releases, Is.EqualTo(1));
        if (kind != "dispose") Assert.That(Field(model).GetProperty("enabled").GetBoolean(), Is.False);
    }
    [TestCase((ushort)737)] [TestCase((ushort)738)]
    public void ExternallyRevisedStatusIsNeitherAdoptedNorRemoved(ushort id)
    {
        var model = Model(); Press(model); Step(model, 1); var status = caster.FindStatus(id, caster.GameObjectId)!;
        status.Reapply(30, 0); var revision = status.Revision; _ = Fire(model);
        Assert.That(Field(model).GetProperty("enabled").GetBoolean(), Is.False); Assert.That(status.IsActive, Is.True);
        Assert.That(caster.FindStatus(id, caster.GameObjectId), Is.SameAs(status)); Assert.That(status.Revision, Is.EqualTo(revision));
        model.Dispose(); Assert.That(status.IsActive, Is.True);
    }
    [Test] public void NativeAcknowledgementFailureFaultsWithoutStatusGrantOrReplay()
    {
        var model = Model(); fake.BattleCharas.Find(caster.EntityId)!.EffectResultReceipt = (_, _, _) => throw new InvalidOperationException("Injected LL receipt failure");
        Press(model, complete: false); Assert.That(model.CompleteInput("one"), Is.False); Assert.That(model.Faulted, Is.True);
        Assert.That(model.Failure, Does.Contain("Injected LL receipt failure")); AssertInactive(model); Assert.That(Releases, Is.EqualTo(1));
        Assert.Throws<InvalidOperationException>(() => model.Advance(1)); Assert.That(Releases, Is.EqualTo(1));
    }
    [TestCase((ushort)737)] [TestCase((ushort)738)]
    public void ForeignNativeStatusCannotBeReplacedByTheOwnedField(ushort status)
    {
        var model = Model(); Press(model, complete: false); Step(model, 1);
        var native = fake.BattleCharas.Find(caster.EntityId)!;
        native.Statuses[(status, source.EntityId)] = new(status, 1, 30, source.EntityId);
        Assert.Throws<InvalidOperationException>(() => model.CompleteInput("one"));
        Assert.That(model.Faulted, Is.True); Assert.That(Field(model).GetProperty("enabled").GetBoolean(), Is.False);
        Assert.That(native.Statuses[(status, source.EntityId)].RemainingTime, Is.EqualTo(30));
        model.Dispose(); Assert.That(native.Statuses.ContainsKey((status, source.EntityId)), Is.True);
    }
    [TestCase("missing")] [TestCase("sequence")] [TestCase("action")] [TestCase("position")]
    public void LocalGroundReadbackCannotBeSubstitutedBySelfTargetOrAnotherRequest(string change)
    {
        var model = Model(local: true);
        if (change == "missing") Natives.PlayerInput = fake.PlayerInput;
        if (change == "sequence") ground.Sequence = 52;
        if (change == "action") ground.AcceptedAction = 3572;
        if (change == "position") ground.Point += Vector3.UnitX;
        Assert.Throws<InvalidOperationException>(() => model.Press("LEY_LINES", "bad", [source], true, true, [source], nativeSequence: 51, groundPosition: caster.Proxy!.Position));
        Assert.That(Releases, Is.Zero); Assert.That(model.Resource("LEY_LINES"), Is.Zero);
    }
    [TestCase("missing")] [TestCase("nonfinite")] [TestCase("remote")]
    public void InvalidOriginalGroundLocationIsRejectedBeforeSpending(string location)
    {
        var model = Model(); Vector3? point = location == "missing" ? null : location == "nonfinite" ? new(float.NaN, 0, 0) : caster.Proxy!.Position + Vector3.UnitX;
        var cooldown = model.Snapshot.GetProperty("cooldowns").GetRawText();
        Assert.Throws<InvalidOperationException>(() => model.Press("LEY_LINES", "bad", [source], true, true, [source], groundPosition: point));
        Assert.That(model.Snapshot.GetProperty("cooldowns").GetRawText(), Is.EqualTo(cooldown)); Assert.That(Releases, Is.Zero);
    }

    [Test]
    public void GroundReadbackAloneCannotAuthorizeAnOffCentreFirstPress()
    {
        var model = Model(local: true);
        ground.Point += Vector3.UnitX;
        var cooldown = model.Snapshot.GetProperty("cooldowns").GetRawText();
        Assert.Throws<InvalidOperationException>(() => model.Press("LEY_LINES", "bad", [source], true, true,
            [source], nativeSequence: ground.Sequence, groundPosition: ground.Point));
        Assert.That(model.Snapshot.GetProperty("cooldowns").GetRawText(), Is.EqualTo(cooldown));
        Assert.That(Releases, Is.Zero);
    }

    [TestCase(70)] [TestCase(80)] [TestCase(100)] public void SelectedContractRejectsOtherLevels(int level)
        => Assert.Throws<InvalidOperationException>(() => Model(level: level));
    [Test] public void SelectedContractRejectsWrongJobProfileAndMissingNumericSource()
    {
        Assert.Throws<InvalidOperationException>(() => Model(job: "WHM"));
        Assert.Throws<InvalidOperationException>(() => Model(selection: "another-version"));
        Assert.Throws<InvalidOperationException>(() => Model(numeric: false));
    }
    [TestCase(70)] [TestCase(80)] [TestCase(90)] [TestCase(100)]
    public void UnselectedOriginalBehaviorIsUnchangedByMovement(int level)
    {
        var model = Model(selection: null, level: level, numeric: false); Press(model); Step(model, 1); var cast = Fire(model);
        Assert.That(model.DsrLeyLinesProfile, Is.Null); Assert.That(model.Snapshot.TryGetProperty("dsrLeyLines", out _), Is.False);
        caster.SetPosition(new Vector3(12, 0, 0)); var outside = Fire(model);
        Assert.That(outside.CastSeconds, Is.EqualTo(cast.CastSeconds)); Assert.That(outside.RecastSeconds, Is.EqualTo(cast.RecastSeconds));
        Assert.That(Resource(model).GetProperty("enabled").GetBoolean(), Is.True); Assert.That(Releases, Is.EqualTo(1));
    }
    [Test] public void SelectedSourceMatchesUntouchedOriginalMathChargesAndTimerBeforeDuringAndAfterField()
    {
        foreach (var selected in new[] { false, true })
            engine.Dispatch(new { op = "create", id = selected ? "selected" : "original", job = "BLM", level = 90,
                numericProfile = CombatHitSettlement.Level90, ruleProfile = "cn-2026.10.06-shell7.5-additions-v1",
                dsrLeyLinesProfile = selected ? CombatDsrLeyLinesRules.Profile90 : null });
        JsonElement Actions(string id) => engine.Dispatch(new { op = "actions", id }).GetProperty("actions");
        JsonElement FireRow(string id) => Actions(id).EnumerateArray().Single(a => a.GetProperty("key").GetString() == "FIRE");
        void EqualOriginal() => Assert.That(Actions("selected").GetRawText(), Is.EqualTo(Actions("original").GetRawText()));
        JsonElement State(string id) => engine.Dispatch(new { op = "snapshot", id });
        void EqualTimers() => Assert.That(State("selected").GetProperty("cooldowns").GetRawText(), Is.EqualTo(State("original").GetProperty("cooldowns").GetRawText()));
        EqualOriginal(); var bare = FireRow("original").GetRawText();
        foreach (var id in new[] { "original", "selected" })
            Assert.That(engine.Dispatch(new { op = "press", id, action = "LEY_LINES", sequence = "one", targets = new[] { 1 },
                dsrLeyLines = id == "selected" ? new { instance = "ground", inside = true } : null }).GetProperty("accepted").GetBoolean(), Is.True);
        engine.Dispatch(new { op = "confirmDsrLeyLines", id = "selected", origin = "one", instance = "ground", receipt = 1 });
        foreach (var id in new[] { "original", "selected" }) engine.Dispatch(new { op = "advance", id, seconds = 1 });
        EqualOriginal(); EqualTimers();
        engine.Dispatch(new { op = "geometryDsrLeyLines", id = "selected", origin = "one", instance = "ground", inside = false });
        var outside = FireRow("selected"); var before = JsonSerializer.Deserialize<JsonElement>(bare);
        Assert.That(outside.GetProperty("availability").GetProperty("castTime").GetDouble(), Is.EqualTo(before.GetProperty("availability").GetProperty("castTime").GetDouble()));
        EqualTimers();
        engine.Dispatch(new { op = "geometryDsrLeyLines", id = "selected", origin = "one", instance = "ground", inside = true });
        EqualOriginal(); EqualTimers();
        foreach (var id in new[] { "original", "selected" }) engine.Dispatch(new { op = "advance", id, seconds = 20 });
        EqualOriginal(); EqualTimers();
    }
}
