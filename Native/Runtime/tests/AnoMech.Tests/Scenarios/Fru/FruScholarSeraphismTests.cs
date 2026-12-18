using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruScholarSeraphismTests
{
    private FakeGame fake = null!;
    private Game game = null!;
    private EmbeddedJobEngine? engine;
    private CombatJobModelBridge? model;
    private CombatActorToken source = null!;
    private CombatActorToken enemy = null!;
    private readonly List<(float Time, CombatResolutionResult Hit)> ticks = [];
    private SimCharacter Scholar => game.World.Party.Get(PartyRole.ShieldHealer)!;
    private SimCharacter Tank => game.World.Party.Get(PartyRole.MainTank)!;

    [SetUp]
    public void Start()
    {
        fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 35;
        fake.BattleCharas.Player.Level = 100;
        Assert.That(CombatGear100.TryStats(35, out var stats), Is.True);
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = stats.Hp;
        game = new();
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        ticks.Clear();
    }

    [TearDown]
    public void Stop()
    {
        model?.Dispose();
        model = null;
        engine?.Dispose();
        engine = null;
        game.Dispose();
    }

    private void Observe(CombatResolutionResult hit)
    {
        if (hit.ActionId == 37014) ticks.Add((game.Events.Elapsed, hit));
    }

    private void Advance(int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            model?.Advance(.04);
            fake.Frame(.04f, game.Tick);
        }
    }

    private sealed class Room : IScenario
    {
        public string Name => "Eden Seraphism verification";
        public IPhase Phase => FruZone.P2;
        public bool CanComplete => false;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        public SimEnemy Boss = null!;
        public void Run(SimWorld world, int? selectedAi) => Boss = world.SpawnEnemy(new((uint)EdenActor.Fatebreaker,
            NameId: 9707, Level: 100, Targetable: true, MaxHealth: FruEncounterRules.Maximum(EdenActor.Fatebreaker)))!;
    }

    private void StartRoom()
    {
        var room = new Room();
        game.StartScenario(new(room, FruRecordedParty.Create(), null, 0, 1079));
        Advance(2);
        engine = new();
        var transport = new OwnedWorldCombatTransport(game.World, Guid.NewGuid(), () => 1, () => true, () => true)
            { JobSync = CombatJobSync.Level100Item735V1 };
        CombatActorToken Bind(SimCharacter member)
        {
            Assert.That(transport.TryBind(member, out var token), Is.True);
            return token!;
        }
        source = Bind(Scholar);
        enemy = Bind(room.Boss);
        room.Boss.SetPosition(Scholar.Position);
        Assert.That(CombatGear100.TryStats(28, out var stats), Is.True);
        var data = CombatJobNativeData.LoadEmbedded();
        var attributes = new CombatHitAttributes(stats.CriticalHit, stats.DirectHit, stats.Determination, stats.SkillSpeed, stats.SpellSpeed);
        var settlement = new CombatHitSettlementContext(CombatHitSettlement.Level100, attributes, () => new(.99m, .99m, 1m),
            HealingProfileId: CombatHealingSettlement.Level100, HealingRoll: () => new(.99m, 1m),
            PeriodicProfileId: CombatPeriodicSettlement.Level100, PeriodicDamageRoll: () => new(.99m, .99m, 1m),
            PeriodicHealingRoll: () => new(.99m, 1m));
        model = new(engine.Dispatch, transport, data.Action, Observe, "seraphism", "SCH", source, CombatGear100.Numeric(stats),
            DirectFormula.CasterDamage, new { skillSpeed = stats.SkillSpeed, spellSpeed = stats.SpellSpeed,
                determination = stats.Determination, criticalHit = stats.CriticalHit, directHit = stats.DirectHit, piety = stats.Piety },
            nativeData: data, hitSettlement: settlement, encounterPartyDefenseProfile: CombatEncounterPartyDefense.PartyDefense100);
        model.SetFriendlyParty(game.World.Party.AllMembers().Select(Bind).ToArray());
        Assert.That(model.SeraphismEnabled100, Is.True);
    }

    private void Cast(string key, CombatActorToken? hostile = null)
    {
        Assert.That(model!.Press(key, key, [hostile ?? source], healing: hostile == null, deferNative: true), Is.True, key);
        Assert.That(model.CompleteInput(key), Is.True, model.Failure);
        Advance(90);
    }

    private void SummonAndEngage()
    {
        Cast("SUMMON_EOS");
        Assert.That(fake.BattleCharas.ReadOwnedPets(Scholar.EntityId)!.Count, Is.EqualTo(1));
        Cast("BROIL_IV", enemy);
        Assert.That(model!.Resource("IN_COMBAT"), Is.Positive);
    }

    [Test]
    public void RequiresCombatAndRegisteredFairyAndRejectsDissipation()
    {
        StartRoom();
        Cast("BROIL_IV", enemy);
        Assert.That(model!.Resource("IN_COMBAT"), Is.Positive);
        Assert.That(model.Press("SERAPHISM", "without-fairy", [source], true, true), Is.False);
        Cast("SUMMON_EOS");
        Cast("DISSIPATION");
        Assert.That(model.Resource("DISSIPATION"), Is.Positive);
        Assert.That(model.Press("SERAPHISM", "dissipating", [source], true, true), Is.False);
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 37014), Is.Zero);
        Assert.That(game.World.Party.AllMembers().Any(m => m.HasStatus(3885)), Is.False);
    }

    [Test]
    public void OnlyReleasedSelfInputCanStartThePartyRegen()
    {
        StartRoom();
        SummonAndEngage();
        Assert.That(model!.Press("SERAPHISM", "withdrawn", [source], true, true), Is.True);
        Assert.That(model.CancelInput("withdrawn"), Is.True);
        Assert.That(model.CompleteInput("withdrawn"), Is.False);
        Advance(185);
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 37014), Is.Zero);
        Assert.That(game.World.Party.AllMembers().Any(m => m.HasStatus(3884) || m.HasStatus(3885)), Is.False);
        Assert.That(ticks, Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RangeRefreshExpiryAndReentryGateOriginalHundredPotencyTicks(bool useSeraph)
    {
        StartRoom();
        Cast("SUMMON_EOS");
        Assert.That(model!.Press("SERAPHISM", "before-combat", [source], true, true), Is.False);
        Cast("BROIL_IV", enemy);
        if (useSeraph) Cast("SUMMON_SERAPH");
        // The Eden arena is only 40 yalms across. Give this range test room to cross 50 while both actors live.
        game.World.EnforceArenaBoundary(60);
        Scholar.SetPosition(Vector3.Zero);
        void PlaceTank(float distance)
        {
            var position = Scholar.Position + Vector3.UnitX * distance;
            Assert.That(game.World.IsOutsideArena(position), Is.False, $"The {distance}-yalm probe must stay inside the test arena.");
            Tank.SetPosition(position);
        }
        PlaceTank(50.1f);
        Tank.ApplyDamage(Tank.MaxHealth / 2, 40176);
        var wounded = Tank.Health;
        Assert.That(model.Press("SERAPHISM", "cast", [source], true, true), Is.True);
        Assert.That(model.CompleteInput("cast"), Is.True, model.Failure);
        Assert.That(model.CompleteInput("cast"), Is.True);
        Assert.That(Scholar.FindStatus(3884, Scholar.GameObjectId), Is.Not.Null);
        Assert.That(Scholar.HasStatus(3885), Is.False);
        Advance(155);
        Assert.That(Scholar.FindStatus(3885, Scholar.GameObjectId), Is.Not.Null);
        Assert.That(Tank.HasStatus(3885), Is.False);
        Assert.That(Tank.Health, Is.EqualTo(wounded));
        PlaceTank(50);
        Advance(95);
        Assert.That(Tank.FindStatus(3885, Scholar.GameObjectId), Is.Not.Null);
        PlaceTank(51);
        Advance(130);
        Assert.That(Tank.HasStatus(3885), Is.False);
        Assert.That(Tank.Health, Is.GreaterThan(wounded));
        var outside = Tank.Health;
        Advance(25);
        Assert.That(Tank.Health, Is.EqualTo(outside));
        PlaceTank(0);
        Advance(90);
        Assert.That(Tank.FindStatus(3885, Scholar.GameObjectId), Is.Not.Null);
        Advance(210);
        Assert.That(game.World.Party.AllMembers().Any(m => m.HasStatus(3884) || m.HasStatus(3885)), Is.False);
        Assert.That(model.Press("SERAPHISM", "on-cooldown", [source], true, true), Is.False);
        var releases = fake.BattleCharas.ActionEffects.Where(e => e.Effect.ActionId == 37014).ToArray();
        Assert.That(releases, Has.Length.EqualTo(1));
        Assert.That(releases[0].Effect.AnimationTarget?.Id, Is.EqualTo(Scholar.GameObjectId.Id));
        var applied = ticks.Where(r => r.Hit.TargetEntityId == Tank.EntityId).ToArray();
        Assert.That(applied.Length, Is.GreaterThanOrEqualTo(2));
        foreach (var (_, hit) in applied)
        {
            Assert.That(hit.FormulaRevision, Is.EqualTo(CombatPeriodicSettlement.HealingRevision));
            Assert.That(hit.CalculationSteps!["effectivePotency"], Is.EqualTo(100m));
            Assert.That(hit.HealthAfter - hit.HealthBefore, Is.EqualTo(hit.AppliedDelta).And.Positive);
        }
        Assert.That(Tank.Health - wounded, Is.EqualTo(applied.Sum(r => (long)r.Hit.AppliedDelta)));
        foreach (var group in ticks.GroupBy(r => r.Hit.TargetEntityId))
            Assert.That(group.Zip(group.Skip(1), (a, b) => b.Time - a.Time).All(dt => dt >= 2.95f), Is.True);
    }

    [Test]
    public void RecordedOpeningReleasesSeraphismOnceAndHealsPartyMembers()
    {
        var saved = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            var scenario = new FruEncounterScenario();
            game.StartScenario(scenario.CreateRun(1079));
            Advance(1);
            var party = FruPartyCombat.Of(game)!;
            party.ObserveSettlement = Observe;
            ushort request = 0;
            party.RequestPlayerInput = (action, player, target, cast) =>
            {
                var input = new PlayerAction(cast > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
                    FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, action, target.GameObjectId.Id, cast, ++request);
                party.AcceptPlayer(input);
                void Finish() => party.ReleasePlayer(input with { Step = PlayerActionStep.Resolved });
                if (cast > 0) game.Events.AddUnowned(cast, Finish); else Finish();
                return true;
            };
            float? channel = null, regen = null;
            for (int frame = 0; frame < 115 * 25; frame++)
            {
                Advance(1);
                if (Scholar.FindStatus(3884, Scholar.GameObjectId) != null) channel ??= game.Events.Elapsed;
                if (Tank.FindStatus(3885, Scholar.GameObjectId) != null) regen ??= game.Events.Elapsed;
            }
            Assert.That(channel, Is.InRange(104f, 108f), "15 s preparation followed by the recorded +90.170 input");
            Assert.That(regen - channel, Is.InRange(2.95f, 6.1f));
            Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Source == Scholar.EntityId && e.Effect.ActionId == 37014 &&
                e.Effect.AnimationTarget?.Id == Scholar.GameObjectId.Id), Is.EqualTo(1));
            Assert.That(ticks.Where(r => r.Hit.SourceEntityId == Scholar.EntityId && r.Hit.TargetEntityId != Scholar.EntityId &&
                r.Hit.FormulaRevision == CombatPeriodicSettlement.HealingRevision && r.Hit.AppliedDelta > 0 &&
                r.Hit.HealthAfter == r.Hit.HealthBefore + r.Hit.AppliedDelta).Select(r => r.Hit.TargetEntityId).Distinct().Count(),
                Is.GreaterThanOrEqualTo(2));
        }
        finally { DebugBotControl.Enabled = saved; }
    }

}
