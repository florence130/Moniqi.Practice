using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class CombatRescueRecoveryTests
{
    private FakeGame fake = null!;
    private Game game = null!;
    private EmbeddedJobEngine engine = null!;
    private OwnedWorldCombatTransport transport = null!;
    private CombatJobModelBridge healer = null!;
    private CombatActorToken source = null!, target = null!;
    private SimEnemy ally = null!, enemy = null!;
    private CombatEncounterRecoveryGrant? grant;
    private readonly List<CombatResolutionResult> results = [];

    [SetUp] public void Start()
    {
        fake = FakeGame.Install(); game = new() { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); fake.Frame(.1f, game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new LocalPartyProvider(), null, 0, 7));
        fake.Frame(.1f, game.Tick);
        foreach (var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>()) { bot.AiEnabled = false; bot.SetPosition(Vector3.Zero); }
        var caster = game.World.Party.AllMembers().OfType<SimPartyNpc>().First(b => b.ClassJob == 24);
        ally = game.World.SpawnEnemy(new EnemySpawnConfig(13117, Level: 90, Targetable: true, IsHostile: false,
            MaxHealth: 103800, InitialHealth: 1000, Placement: new(Vector3.Zero, 0)))!;
        enemy = game.World.SpawnEnemy(new EnemySpawnConfig(12645, Placement: new(Vector3.Zero, 0)))!;
        transport = new(game.World, Guid.NewGuid(), () => 1, () => true, () => true);
        transport.TryBind(caster, out var bound); source = bound!;
        transport.TryBind(ally, out bound); target = bound!;
        transport.EncounterRecoveryPolicy = recipient => ReferenceEquals(recipient, ally) ? grant : null;
        engine = new(); healer = Create("baseline");
    }

    private CombatJobModelBridge Create(string name)
    {
        NpcCombatPresets.TryGet(24, out var preset);
        var data = CombatJobNativeData.LoadEmbedded();
        var model = new CombatJobModelBridge(engine.Dispatch, transport, data.Action, results.Add, name, "WHM", source,
            preset!.Profile, preset.Action.Formula, nativeData: data);
        model.SetFriendlyParty([source]);
        return model;
    }

    private void Recovery(ushort status)
    {
        var effect = ally.AddStatus(status, 60f, 1, true)!;
        grant = new(game.World, ActionActorSnapshot.Capture(enemy)!, ActionActorSnapshot.Capture(ally)!, effect);
    }

    private uint Heal(string key, string sequence)
    {
        fake.BattleCharas.ActorAt(ally.Proxy!.Slot)!.Health = 1000;
        Assert.That(healer.Press(key, sequence, [target], true, true), Is.True, healer.Failure);
        Assert.That(healer.CompleteInput(sequence), Is.True, healer.Failure);
        healer.Advance(3);
        Assert.That(healer.Faulted, Is.False, healer.Failure);
        return ally.Health - 1000;
    }

    [TestCase("CURE")] [TestCase("TETRAGRAMMATON")]
    public void ConfirmedRecoveryDownReducesOriginalAllySpellAndAbilityHealing(string key)
    {
        var baseline = Heal(key, "base");
        Assert.That(baseline, Is.GreaterThan(0));
        healer.Dispose(); healer = Create("reduced"); Recovery(2977);
        var reduced = Heal(key, "reduced");
        Assert.That(reduced, Is.EqualTo(baseline * .8).Within(2));
        Assert.That(transport.ReadReceivedHealingEffects(target).Single().StatusId, Is.EqualTo(2977));
    }

    [Test] public void RecoveryDown100StopsOrdinaryHealingWithoutInventingHp()
    {
        Recovery(2978);
        Assert.That(Heal("CURE", "blocked"), Is.Zero);
        Assert.That(healer.Faulted, Is.False, healer.Failure);
    }

    [Test] public void BenedictionStillRestoresAll103800HpUnderTheObserved20PercentRecoveryDown()
    {
        Recovery(2977);
        Assert.That(Heal("BENEDICTION", "absolute"), Is.EqualTo(102800));
        Assert.That(ally.Health, Is.EqualTo(103800));
        Assert.That(results.Single().GlobalSequence, Is.GreaterThan(0));
    }

    [TestCase("no-policy")] [TestCase("new-life")] [TestCase("new-context")]
    public void ForeignOrStaleRecoveryDownDoesNotBecomeAnOwnedHealingModifier(string operation)
    {
        Recovery(2977);
        if (operation == "no-policy") transport.EncounterRecoveryPolicy = null;
        if (operation == "new-life") { ally.Defeat(); ally.ClearRunState(); }
        if (operation == "new-context") game.World.SetDamageContext("replacement");
        Assert.That(transport.ReadReceivedHealingEffects(target), Is.Empty);
    }

    [TearDown] public void Stop() { healer.Dispose(); engine.Dispose(); game.Dispose(); grant = null; results.Clear(); }
}
