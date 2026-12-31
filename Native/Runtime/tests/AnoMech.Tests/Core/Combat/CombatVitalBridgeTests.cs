using System.Numerics;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
namespace AnoMech.Tests;

public sealed class CombatVitalBridgeTests
{
    private FakeGame fake = null!; private Game game = null!; private OwnedWorldCombatTransport owned = null!; private EmbeddedJobEngine engine = null!; private CombatJobNativeData data = null!; private readonly List<CombatJobModelBridge> models = []; private readonly List<CombatResolutionResult> results = []; private readonly List<CombatActorToken> party = [];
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
        foreach (var actor in game.World.Party.AllMembers())
        {
            if (actor is SimPartyNpc npc)
                npc.AiEnabled = false;
            actor.SetPosition(Vector3.Zero);
            var n = fake.BattleCharas.Find(actor.EntityId)!;
            n.MaxHealth = 100000;
            n.Health = 40000;
            n.Mana = 10000;
        }
        owned = new(game.World, Guid.NewGuid(), () => 1, () => true, () => game.LastRun is { Ended: false });
        engine = new();
        data = CombatJobNativeData.LoadEmbedded();
        foreach (var actor in game.World.Party.AllMembers())
        {
            owned.TryBind(actor, out var token);
            party.Add(token!);
        }
    }
    [TearDown]
    public void Stop()
    {
        foreach (var model in models)
            model.Dispose();
        game?.Dispose();
        if (fake != null)
        for (var i = 0; i < 22; i++)
            fake.Frame(.016f, _ => Natives.Tick(.016f));
        engine?.Dispose();
        models.Clear();
        results.Clear();
        party.Clear();
    }
    private CombatActorToken Token(SimCharacter actor) => party.Single(t => t.EntityId == actor.EntityId);
    private SimPartyNpc Actor(int job) => game.World.Party.AllMembers().OfType<SimPartyNpc>().First(a => a.ClassJob == job);
    private FakeCharacter Native(CombatActorToken token) => fake.BattleCharas.Find(token.EntityId)!;
    private CombatJobModelBridge Model(int job, SimCharacter? actor = null, int level = 90)
    {
        actor ??= Actor(job);
        NpcCombatPresets.TryGet((uint)job, out var preset);
        var source = Token(actor);
        var model = new CombatJobModelBridge(engine.Dispatch, owned, data.Action, results.Add, "life" + models.Count, CombatJobCatalog.Find((uint)job)!.Key, source, preset!.Profile with
        {
            Level = level
        }, preset.Action.Formula, localPlayer: actor is SimPlayer, nativeData: data);
        model.SetFriendlyParty(party);
        models.Add(model);
        return model;
    }
    private string Shields() => JsonSerializer.Serialize(owned.CaptureExactShields().Select(v => JsonSerializer.SerializeToElement(v).EnumerateObject().Where(p => p.Name != "NativeHud").ToDictionary(p => p.Name, p => p.Value.Clone())));
    private void Step(double seconds)
    {
        for (var time = 0d; time < seconds - 1e-6; time += .1)
        {
            var dt = Math.Min(.1, seconds - time);
            fake.Frame((float)dt, game.World.Tick);
            foreach (var model in models)
                model.Advance(dt);
        }
        fake.Frame(0, game.World.Tick);
    }
    private void Press(CombatJobModelBridge model, string action, string seq, CombatActorToken target, ushort native = 0)
    {
        Assert.That(model.Press(action, seq, [target], true, true, [target], nativeSequence: native), Is.True, model.Failure);
        Assert.That(model.CompleteInput(seq), Is.True, model.Failure);
    }
    [Test]
    public void ThrillOriginalApplicationRaisesHpAndMaximumOnceThenClampsOnExpiryWithoutResizingExactShield()
    {
        var model = Model(21);
        var token = Token(Actor(21));
        Assert.That(owned.RegisterExactShield(token, token, 1457, 6000, 30, "Explicit synthetic absolute shield preservation fixture", out var reason), Is.True, reason);
        var ledger = Shields();
        Press(model, "THRILL_OF_BATTLE", "thrill", token);
        Step(.5);
        Assert.That(Native(token).MaxHealth, Is.EqualTo(100000));
        Step(.3);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(Native(token).MaxHealth, Is.EqualTo(120000));
        Assert.That(Native(token).Health, Is.EqualTo(60000));
        Assert.That(Native(token).ShieldPercent, Is.EqualTo(5));
        Assert.That(Shields(), Is.EqualTo(ledger));
        Assert.That(Native(token).Statuses.Keys.Any(k => k.StatusId == 87 && k.Source == token.EntityId), Is.True);
        model.CompleteInput("thrill");
        Native(token).Health = 115000;
        Step(10);
        Assert.That(Native(token).MaxHealth, Is.EqualTo(100000));
        Assert.That(Native(token).Health, Is.EqualTo(100000));
        Assert.That(Native(token).ShieldPercent, Is.EqualTo(6));
        Assert.That(Native(token).VitalLease.Active, Is.False);
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 40), Is.EqualTo(1));
    }
    [Test]
    public void SelectedProtractionChangesActualPartyRecipientAndDoesNotLeakCasterHealingModifier()
    {
        var sch = Model(28);
        var source = Token(Actor(28));
        var target = Token(Actor(21));
        Press(sch, "PHYSICK", "baseline", source);
        Step(3);
        var baseline = results.Last(r => r.ActionId == 190).NominalAmount;
        Press(sch, "PROTRACTION", "protract", target);
        Step(1);
        Assert.That(Native(target).MaxHealth, Is.EqualTo(110000));
        Assert.That(Native(target).Health, Is.EqualTo(50000));
        Assert.That(Native(source).MaxHealth, Is.EqualTo(100000));
        Assert.That(Native(target).Statuses.Keys.Any(k => k.StatusId == 2710 && k.Source == source.EntityId), Is.True);
        Assert.That(Native(source).Statuses.Keys.Any(k => k.StatusId == 2710), Is.False);
        Press(sch, "PHYSICK", "caster", source);
        Step(3);
        Assert.That(results.Last(r => r.ActionId == 190).NominalAmount, Is.EqualTo(baseline));
        Press(sch, "PHYSICK", "recipient", target);
        Step(3);
        Assert.That(results.Last(r => r.ActionId == 190).NominalAmount, Is.EqualTo((uint)(baseline * 1.1m)).Within(1));
        Assert.That(sch.Faulted, Is.False, sch.Failure);
    }
    // Aquaveil reached the Warrior 14ms before Protraction's vital write, still unsent to native: the census
    // mismatch faulted the SCH model for the rest of the fight (game run 2026-11-14 11:04:00).
    [Test]
    public void ProtractionBesideAnotherHealersStatusAddedThisFrameDoesNotFaultTheSource()
    {
        var sch = Model(28);
        var target = Token(Actor(21));
        Assert.That(sch.Press("PROTRACTION", "race", [target], true, true, [target]), Is.True, sch.Failure);
        Assert.That(sch.CompleteInput("race"), Is.True, sch.Failure);
        Actor(21).AddStatus(1191, 8f, 1, true, Actor(28).GameObjectId);
        Assert.That(Native(target).Statuses.Keys.Any(k => k.StatusId == 1191), Is.False, "fixture: the other status is still unsent");
        sch.Advance(1);
        Assert.That(sch.Faulted, Is.False, sch.Failure);
        Assert.That(Native(target).MaxHealth, Is.EqualTo(110000));
        Assert.That(Native(target).Statuses.Keys.Any(k => k.StatusId == 1191), Is.True);
    }
    [Test]
    public void OverlapAndLatestSourceRefreshUseTheExplicitReferenceWhileOldInstanceCannotReturn()
    {
        fake.BattleCharas.Player.ClassJob = 28;
        var war = Model(21);
        var sch = Model(28);
        var actor = game.Player ?? throw new AssertionException("The local healer must still be present.");
        var player = Model(28, actor);
        var target = Token(Actor(21));
        Press(war, "THRILL_OF_BATTLE", "thrill", target);
        Step(1);
        Press(sch, "PROTRACTION", "first", target);
        Step(1);
        Assert.That(Native(target).MaxHealth, Is.EqualTo(132000));
        Assert.That(Native(target).Health, Is.EqualTo(72000));
        Press(player, "PROTRACTION", "replacement", target, 7);
        Step(1);
        Assert.That(Native(target).MaxHealth, Is.EqualTo(132000));
        Assert.That(Native(target).Health, Is.EqualTo(85200));
        Assert.That(Native(target).Statuses.Keys.Count(k => k.StatusId == 2710), Is.EqualTo(1));
        Assert.That(Native(target).Statuses.Keys.Single(k => k.StatusId == 2710).Source, Is.EqualTo(actor.EntityId));
        Step(10);
        Assert.That(Native(target).MaxHealth, Is.EqualTo(100000));
        Assert.That(Native(target).VitalLease.Active, Is.False);
        Assert.That(models.All(m => !m.Faulted), Is.True, string.Join(";", models.Select(m => m.Failure)));
    }
    [Test]
    public void DeathAndWholeWorldLeaveRetireTheOriginalLeaseBeforeNativeContextEnds()
    {
        var war = Model(21);
        var sch = Model(28);
        var target = Token(Actor(21));
        Press(war, "THRILL_OF_BATTLE", "dying", target);
        Step(1);
        Actor(21).OnKilled(false);
        Assert.That(Native(target).MaxHealth, Is.EqualTo(100000));
        Assert.That(Native(target).Health, Is.Zero);
        Assert.That(Native(target).VitalLease.Active, Is.False);
        var player = Token(game.Player!);
        Press(sch, "PROTRACTION", "leaving", player);
        Step(1);
        Assert.That(Native(player).VitalLease.Active, Is.True);
        game.Leave();
        fake.Frame(.1f, game.Tick);
        Assert.That(game.Zone, Is.Null);
        Assert.That(Native(player).MaxHealth, Is.EqualTo(100000));
        Assert.That(Native(player).VitalLease.Active, Is.False);
    }
    [Test]
    public void CancelledInputNeverWritesVitalsOrRefundsTheOriginalCooldown()
    {
        var war = Model(21);
        var target = Token(Actor(21));
        Assert.That(war.Press("THRILL_OF_BATTLE", "cancel", [target], true, true, [target]), Is.True);
        war.CancelInput("cancel");
        war.CompleteInput("cancel");
        Step(1);
        Assert.That(Native(target).MaxHealth, Is.EqualTo(100000));
        Assert.That(Native(target).VitalLease.Active, Is.False);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == 40), Is.False);
    }
    [Test]
    public void UnknownNativeMaximumDriftFaultsWithoutCorrectingIt()
    {
        var war = Model(21);
        var target = Token(Actor(21));
        Press(war, "THRILL_OF_BATTLE", "active", target);
        Step(1);
        Native(target).MaxHealth = 130000;
        Assert.Throws<InvalidOperationException>(() => war.Advance(.1));
        Assert.That(Native(target).MaxHealth, Is.EqualTo(130000));
        Assert.That(war.Faulted, Is.True);
        Assert.That(Native(target).VitalLease.Active, Is.True);
        Native(target).MaxHealth = 120000;
    }
    [TestCase("WAR", "THRILL_OF_BATTLE", 90, 40u)]
    [TestCase("SCH", "PROTRACTION", 90, 25867u)]
    [TestCase("GNB", "GREAT_NEBULA", 100, 36935u)]
    public void OriginalSourceActionsOwnTheirTimersAndTheNumericPlanIsVersioned(string job, string key, int level, uint action)
    {
        var id = "raw" + job;
        engine.Dispatch(new
        {
            op = "create",
            id,
            job,
            level,
            ownedVitals = true
        });
        var a = engine.Dispatch(new
        {
            op = "actions",
            id
        }).GetProperty("actions").EnumerateArray().Single(a => a.GetProperty("key").GetString() == key);
        Assert.That(a.GetProperty("vitalState").GetBoolean(), Is.True);
        Assert.That(a.GetProperty("id").GetUInt32(), Is.EqualTo(action));
        Assert.That(engine.Dispatch(new
        {
            op = "press",
            id,
            action = key,
            sequence = "input",
            vitalTarget = "actual-recipient",
            targets = new[] { 1 }
        }).GetProperty("accepted").GetBoolean(), Is.True);
        var state = engine.Dispatch(new
        {
            op = "advance",
            id,
            seconds = 1
        });
        Assert.That(state.GetProperty("events").EnumerateArray().Count(e => e.GetProperty("kind").GetString() == "vitalApplication"), Is.EqualTo(1));
        Assert.That(state.GetProperty("vitals").EnumerateArray().Single().GetProperty("remaining").GetDouble(), Is.GreaterThan(0));
    }
    [Test]
    public void GreatNebulaIsNotAnOwnedLevel90VitalOrExecutableReplacement()
    {
        engine.Dispatch(new
        {
            op = "create",
            id = "gnb90",
            job = "GNB",
            level = 90,
            ownedVitals = true
        });
        var a = engine.Dispatch(new
        {
            op = "actions",
            id = "gnb90"
        }).GetProperty("actions").EnumerateArray().Single(a => a.GetProperty("key").GetString() == "GREAT_NEBULA");
        Assert.That(a.GetProperty("vitalState").GetBoolean(), Is.False);
        Assert.That(engine.Dispatch(new
        {
            op = "press",
            id = "gnb90",
            action = "GREAT_NEBULA",
            sequence = "forbidden",
            targets = new[] { 1 }
        }).GetProperty("accepted").GetBoolean(), Is.False);
    }
}
