using AnoMech.Control;
using System.Numerics;
using System.Text.Json;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class CombatDispelBridgeTests
{
    private FakeGame fake = null!;
    private Game game = null!;
    private OwnedWorldCombatTransport owned = null!;
    private EmbeddedJobEngine engine = null!;
    private CombatJobModelBridge model = null!;
    private CombatJobNativeData data = null!;
    private SimPartyNpc caster = null!;
    private SimCharacter target = null!;
    private SimEnemy enemy = null!;
    private CombatActorToken source = null!, receiver = null!, hostile = null!;
    private readonly List<CombatResolutionResult> results = [];
    private readonly List<CombatConfirmedDispel> receipts = [];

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
        foreach (var a in game.World.Party.AllMembers().OfType<SimPartyNpc>())
        {
            a.AiEnabled = false;
            a.SetPosition(Vector3.Zero);
        }

        caster = game.World.Party.AllMembers().OfType<SimPartyNpc>().First(a => a.ClassJob == 24);
        target = game.World.Party.AllMembers().OfType<SimPartyNpc>().First(a => a != caster);
        enemy = game.World.Children.OfType<SimEnemy>().First(e => e.SpawnConfig.IsHostile);
        enemy.SetPosition(Vector3.Zero);
        owned = new(game.World, Guid.NewGuid(), () => 1, () => true, () => true);
        owned.TryBind(caster, out source!);
        owned.TryBind(target, out receiver!);
        owned.TryBind(enemy, out hostile!);
        data = CombatJobNativeData.LoadEmbedded();
        engine = new();
        NpcCombatPresets.TryGet(24, out var preset);
        model = new(engine.Dispatch, owned, data.Action, results.Add, "dispel", "WHM", source, preset!.Profile, preset.Action.Formula, nativeData: data);
        model.SetFriendlyParty([source, receiver]);
        owned.DispelConfirmed += receipts.Add;
    }

    [TearDown]
    public void Stop()
    {
        model?.Dispose();
        game?.Dispose();
        if (fake != null)
            for (var i = 0; i < 22; i++)
                fake.Frame(.016f, _ => Natives.Tick(.016f));
        engine?.Dispose();
        results.Clear();
        receipts.Clear();
    }

    private FakeCharacter Native(CombatActorToken token) => fake.BattleCharas.Find(token.EntityId)!;
    private SimStatus Add(ushort id = 18, float duration = 30, SimCharacter? holder = null)
    {
        var status = (holder ?? target).AddStatus(id, duration, sourceObject: enemy.GameObjectId)!;
        (holder ?? target).FlushPendingStatuses();
        return status;
    }

    private void Step(double seconds)
    {
        for (var time = 0d; time < seconds - 1e-6; time += .1)
        {
            var dt = Math.Min(.1, seconds - time);
            fake.Frame((float)dt, game.World.Tick);
            model.Advance(dt);
        }

        fake.Frame(0f, game.World.Tick);
    }

    private void Press(string sequence = "one")
    {
        Assert.That(model.Press("ESUNA", sequence, [receiver], true, true, [receiver]), Is.True);
        Assert.That(model.CompleteInput(sequence), Is.True);
    }

    [Test]
    public void OneOriginalApplicationRemovesOnlySelectedStatusAndPreservesProviderFeedback()
    {
        Assert.That(owned.RegisterExactShield(source, receiver, 1457, 1234, 30, "Explicit synthetic preservation fixture", out var shieldReason), Is.True, shieldReason);
        var shields = JsonSerializer.Serialize(owned.CaptureExactShields());
        var hud = Native(receiver).ShieldPercent;
        var selected = Add();
        var untouched = Add(holder: caster);
        var hp = Native(receiver).Health;
        var mp = Native(receiver).Mana;
        Press();
        Assert.That(selected.IsActive, Is.True);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == 7568), Is.False);
        Step(1);
        Assert.That(selected.IsActive, Is.True);
        Step(.3);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(selected.IsActive, Is.False);
        Assert.That(selected.LastLossReason, Is.EqualTo(StatusLossReason.Removed));
        Assert.That(untouched.IsActive, Is.True);
        Assert.That(Native(receiver).Statuses.Keys.Any(k => k.StatusId == 18), Is.False);
        Assert.That(Native(receiver).Health, Is.EqualTo(hp));
        Assert.That(Native(receiver).Mana, Is.EqualTo(mp));
        Assert.That(Native(receiver).ShieldPercent, Is.EqualTo(hud));
        Assert.That(JsonSerializer.Serialize(owned.CaptureExactShields()), Is.EqualTo(shields));
        Assert.That(receipts.Single().ProviderGameObjectId, Is.EqualTo(enemy.GameObjectId.Id));
        Assert.That(receipts.Single().Target, Is.EqualTo(receiver));
        Assert.That(results.Single(r => r.ActionId == 7568).GlobalSequence, Is.GreaterThan(0));
        Assert.That(results.Single(r => r.ActionId == 7568).AppliedDelta, Is.Zero);
        Assert.That(model.CompleteInput("one"), Is.True);
        Step(2);
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 7568), Is.EqualTo(1));
        Assert.That(receipts, Has.Count.EqualTo(1));
    }

    [Test]
    public void NonremovableAndCanStatusOffOnlyEffectsArePreserved()
    {
        var a = Add(299);
        var b = Add(2748);
        Press();
        Step(1.3);
        Assert.That(a.IsActive && b.IsActive, Is.True);
        Assert.That(receipts, Is.Empty);
        Assert.That(model.DispelReason, Does.Contain("No reviewed"));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 7568), Is.EqualTo(1));
        Assert.That(model.Faulted, Is.False, model.Failure);
    }

    [TestCase((ushort)18, (ushort)15)]
    [TestCase((ushort)15, (ushort)18)]
    public void MultipleRemovableEffectsRemoveOnlyTheFirstEligibleSlot(ushort firstId, ushort secondId)
    {
        var preserved = Add(299);
        var first = Add(firstId);
        var second = Add(secondId);
        var revision = first.Revision;
        Press();
        Step(1.3);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(first.IsActive, Is.False);
        Assert.That(first.LastLossReason, Is.EqualTo(StatusLossReason.Removed));
        Assert.That(second.IsActive, Is.True);
        Assert.That(preserved.IsActive, Is.True);
        Assert.That(Native(receiver).Statuses.Keys.Any(k => k.StatusId == firstId), Is.False);
        Assert.That(Native(receiver).Statuses.Keys.Any(k => k.StatusId == secondId), Is.True);
        Assert.That(model.AppliedDispels, Is.EqualTo(1));
        Assert.That(receipts, Has.Count.EqualTo(1));
        var receipt = receipts.Single();
        Assert.That(receipt.StatusId, Is.EqualTo(firstId));
        Assert.That(receipt.ProviderGameObjectId, Is.EqualTo(enemy.GameObjectId.Id));
        Assert.That(receipt.OriginalRevision, Is.EqualTo(revision));
        Assert.That(receipt.Target, Is.EqualTo(receiver));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 7568), Is.EqualTo(1));
    }

    [Test]
    public void UnknownNativeOrUnmatchedProviderIsNeverDeleted()
    {
        var a = Add();
        var row = Native(receiver).Statuses.Single().Value;
        Native(receiver).Statuses.Clear();
        Native(receiver).Statuses[(18, 123456)] = row with
        {
            SourceEntityId = 123456
        };
        Press();
        Step(1.3);
        Assert.That(a.IsActive, Is.True);
        Assert.That(receipts, Is.Empty);
        Assert.That(model.DispelReason, Does.Contain("provider"));
        Assert.That(Native(receiver).Statuses.Keys.Any(k => k.Source == 123456), Is.True);
    }

    [Test]
    public void ExpiredBeforeApplicationDoesNotRemoveAnotherUnreviewedEffect()
    {
        var a = Add(duration: .5f);
        var b = Add(299);
        Press();
        Step(1.3);
        Assert.That(a.LastLossReason, Is.EqualTo(StatusLossReason.Expired));
        Assert.That(b.IsActive, Is.True);
        Assert.That(receipts, Is.Empty);
        Assert.That(model.Faulted, Is.False, model.Failure);
    }

    [Test]
    public void CancelledInputRetainsOriginalManaCostAndNeverProjectsLateRemoval()
    {
        var a = Add();
        Assert.That(model.Press("ESUNA", "cancel", [receiver], true, true, [receiver]), Is.True);
        var mana = model.Snapshot.GetProperty("resources").EnumerateArray().Single(r => r.GetProperty("key").GetString() == "MANA").GetProperty("value").GetInt32();
        Assert.That(mana, Is.EqualTo(9600));
        Assert.That(model.CancelInput("cancel"), Is.True);
        Assert.That(model.CompleteInput("cancel"), Is.False);
        Step(2);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(a.IsActive, Is.True);
        Assert.That(receipts, Is.Empty);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == 7568), Is.False);
    }

    [Test]
    public void DeadOrWrongRelationTargetDoesNotGainInventedSelfFallback()
    {
        Add(holder: caster);
        Assert.Throws<InvalidOperationException>(() => model.Press("ESUNA", "wrong", [hostile], true, true, [hostile]));
        Native(receiver).Health = 0;
        Assert.Throws<InvalidOperationException>(() => model.Press("ESUNA", "dead", [receiver], true, true, [receiver]));
        Assert.That(caster.FindStatus(18, enemy.GameObjectId), Is.Not.Null);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == 7568), Is.False);
    }

    [Test]
    public void RefreshAfterPreparationCannotRemoveTheNewInstance()
    {
        var a = Add();
        var plan = owned.PrepareDispel(source, receiver, 7568, CombatDispelRules.Embedded, out var reason);
        Assert.That(plan, Is.Not.Null, reason);
        a.Reapply(40, 0);
        target.FlushPendingStatuses();
        Assert.Throws<InvalidOperationException>(() => owned.CommitDispel(plan!, 1));
        Assert.That(a.IsActive, Is.True);
        Assert.That(receipts, Is.Empty);
    }

    [Test]
    public void RecipientDeathAfterAcceptedInputCancelsApplicationWithoutReplay()
    {
        var a = Add();
        Press();
        ((SimPartyNpc)target).OnKilled(false);
        Step(1.3);
        Assert.That(a.LastLossReason, Is.EqualTo(StatusLossReason.Died));
        Assert.That(receipts, Is.Empty);
        Assert.That(model.CancelledTargets, Is.EqualTo(1));
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == 7568), Is.False);
        Assert.That(model.Faulted, Is.False, model.Failure);
    }

    [Test]
    public void StandaloneSourceEsunaDoesNotAcquireTheOwnedNativeDispelAdapter()
    {
        engine.Dispatch(new { op = "create", id = "legacy-dispel", job = "WHM", level = 90 });
        var action = engine.Dispatch(new { op = "actions", id = "legacy-dispel" }).GetProperty("actions").EnumerateArray().Single(a => a.GetProperty("key").GetString() == "ESUNA");
        Assert.That(action.GetProperty("dispel").GetBoolean(), Is.False);
        engine.Dispatch(new { op = "press", id = "legacy-dispel", action = "ESUNA", sequence = "legacy", targets = new[] { 1 } });
        var state = engine.Dispatch(new { op = "advance", id = "legacy-dispel", seconds = 2 });
        Assert.That(state.GetProperty("events").EnumerateArray().Any(e => e.GetProperty("kind").GetString() == "dispel"), Is.False);
    }

    [TestCase("WHM")]
    [TestCase("SCH")]
    [TestCase("AST")]
    [TestCase("SGE")]
    public void FourSourceRolesKeepOriginalEsunaCostAndOneApplicationEvent(string job)
    {
        JsonElement Call(object request) => engine.Dispatch(request);
        Call(new { op = "create", id = "source-role", job, level = 90, ownedDispel = true });
        var actions = Call(new { op = "actions", id = "source-role" }).GetProperty("actions").EnumerateArray();
        var skill = actions.Single(a => a.GetProperty("key").GetString() == "ESUNA");
        Assert.That(skill.GetProperty("id").GetUInt32(), Is.EqualTo(7568));
        Assert.That(skill.GetProperty("dispel").GetBoolean(), Is.True);
        var pressed = Call(new { op = "press", id = "source-role", action = "ESUNA", sequence = "esuna", targets = new[] { 1 }, healTargetCount = 1 });
        Assert.That(pressed.GetProperty("accepted").GetBoolean(), Is.True);
        var state = Call(new { op = "advance", id = "source-role", seconds = 1.2 });
        Assert.That(state.GetProperty("events").EnumerateArray().Count(e => e.GetProperty("kind").GetString() == "dispel"), Is.EqualTo(1));
    }
}
