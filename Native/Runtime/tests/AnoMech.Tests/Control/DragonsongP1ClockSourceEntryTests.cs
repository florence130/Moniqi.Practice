using System.Reflection;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Combat;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P1Knights;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    [Test]
    public void DragonsongActualPictomancerKeepsCapturedHitStatsBelowPresetForAutoSettlement()
    {
        Start("WAR", scenarioOverride: new DragonsongRun());
        fake.BattleCharas.Player.ClassJob = 42;
        Assert.That(owned.TryBind(game.Player!, out var player), Is.True);
        Assert.That(NpcCombatPresets.TryGet(42, out var preset), Is.True);
        var captured = CombatAttributeProfile.Compose(Core.Combat.CombatAttributeProfileTests.Request(42));
        var actual = CombatActualDsrProfile.CreateForParty(captured, [21, 19, 24, 28, 22, 20, 23, 42]);
        Assert.That(captured.HitAttributes.CriticalHit < preset!.CriticalHit ||
                    captured.HitAttributes.DirectHit < preset.DirectHit, Is.True);

        using var model = runtime.CreatePlayerModel(player!, CombatJobCatalog.Find(42)!, preset!,
            actual.Attributes.Numeric, actual, mnk100: null, selectedDsr90: true);
        Assert.That(model.AutoProfileId, Is.EqualTo(CombatAutoSettlement.Level90));
        Assert.That(model.AutoApplicationProfile, Is.EqualTo(CombatJobModelBridge.AutoApplication90));
    }

    [Test]
    public void DragonsongP2OpeningChecksAllEightBeforeResettingTheBenchmarkPlayerAndPartyOnce()
    {
        Start("WAR", scenarioOverride: new DragonsongRun());
        typeof(ClientCombatRuntime).GetField("directHitsEnabled", Private)!.SetValue(runtime, true);
        Models().Remove(source);
        bridge.Dispose();
        var models = new List<CombatJobModelBridge>();

        foreach (var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>())
        {
            var npc = NpcCombatFixture.Preset(bot.ClassJob);
            models.Add(runtime.GetOrCreateNpcModel(bot, npc)!);
        }
        Assert.That(models.Count, Is.EqualTo(7));
        Assert.That(owned.TryBind(game.Player!, out var player), Is.True);
        NpcCombatPresets.TryGet(22, out var preset);
        CombatJobModelBridge Player(bool selected) => runtime.CreatePlayerModel(player!, CombatJobCatalog.Find(22)!,
            preset!, preset!.Profile, actual: null, mnk100: null, selectedDsr90: selected);
        using (var unselected = Player(false))
            Assert.Throws<InvalidOperationException>(() => ThordanOpening.ApplyToParty([..models, unselected]));
        using var benchmark = Player(true);
        models.Add(benchmark);
        Assert.That(benchmark.EncounterTargetProfile, Is.EqualTo(CombatEncounterTargetGrant.Profile90));
        var originalTimes = models.Select(m => m.Snapshot.GetProperty("time").GetDouble()).ToArray();
        Assert.Throws<InvalidOperationException>(() => ThordanOpening.ApplyToParty(models.Take(7).ToArray()));
        Assert.Throws<InvalidOperationException>(() => ThordanOpening.ApplyToParty([..models.Take(7), models[0]]));
        Assert.Throws<InvalidOperationException>(() => ThordanOpening.ApplyToParty([], remoteSeats: 8));
        Assert.Throws<InvalidOperationException>(() => ThordanOpening.ApplyToParty(models, remoteSeats: -1));
        Assert.DoesNotThrow(() => ThordanOpening.ApplyToParty(models));
        Assert.That(models.Select(m => m.Snapshot.GetProperty("time").GetDouble()), Is.EqualTo(originalTimes));
        Assert.Throws<InvalidOperationException>(() => ThordanOpening.ApplyToParty(models));
        foreach (var npc in models.Take(7)) npc.Dispose();
    }

    [TestCase(false)] [TestCase(true)]
    public void P1RealScenarioEntrySubmitsOriginalBellBeforeSlashRecoveryWithoutFixtureClock(bool continuous)
    {
        IScenario scenario = continuous ? new DragonsongRun() : new DragonsongP1KnightsScenario();
        Start("WHM", scenarioOverride: scenario);
        var fight = DragonsongFight.Of(game.World)!;
        Assert.That(fight.Phase, Is.EqualTo("P1"));
        // Start injects the fake transport directly; retain EnsureOwner's actual policy wiring.
        owned.EncounterTargetEffectPolicy = target => game.ActiveScenario is DragonsongRun &&
            DragonsongFight.Of(game.World) is { } encounter ? encounter.EncounterTargetEffects(target) : [];
        Assert.That(owned.TryRead(actor, out var bound, out var bindingReason), Is.True, bindingReason);
        Assert.That(bound is { PartyMember: true, Hostile: false, Alive: true }, Is.True);
        Assert.That(game.World.Party.AllMembers(), Does.Contain(source));
        Assert.That(owned.ReadEncounterTargetEffects(actor, []), Is.Empty, "P1 has no Discomposed grant; the actual current policy must still be present");
        Assert.That(fight.LogTime(game.World), Is.Not.Null, "No manual Clock or substitute phase object may hide a missing entry hook");
        fight.SourceOwnsActions = true;
        fight.SourceOwnsP1Support = true;
        Models().Remove(source); bridge.Dispose();
        typeof(ClientCombatRuntime).GetField("directHitsEnabled", Private)!.SetValue(runtime, true);
        var preset = NpcCombatFixture.Preset(source.ClassJob);
        bridge = runtime.GetOrCreateNpcModel(source, preset)!;
        Assert.That(bridge.EncounterTargetProfile, Is.EqualTo(continuous ? CombatEncounterTargetGrant.Profile90 : null));
        // Same original offense/support scheduler as the real-cadence comparator. This fixture
        // replaces only client/native execution with fakes; it does not prime an instant GCD,
        // edit source resources, manually submit Bell, or set a synthetic encounter clock.
        var route = new RealP6CadenceResolver(runtime, true);
        var scheduler = new DragonsongPartyCombat(route);
        while (fight.LogTime(game.World) < 45.5f)
        {
            AdvanceP6Pet(.05);
            scheduler.Update(game.World);
            fight.PlannedP1Support(game.World, source, out _);
        }
        var entry = JsonSerializer.SerializeToElement(fight.P1SupportSnapshot).GetProperty("Entries").EnumerateArray()
            .Single(e => e.GetProperty("Key").GetString() == "p1-ref-bell");
        TestContext.Out.WriteLine(JsonSerializer.Serialize(new { Continuous = continuous, Clock = fight.LogClockSnapshot,
            Support = fight.P1SupportSnapshot, Gcds = route.Gcds, Source = bridge.Snapshot,
            Releases = fake.BattleCharas.ActionEffects.Where(e => e.Source == source.EntityId).Select(e => e.Effect.ActionId).ToArray() }));
        Assert.Multiple(() =>
        {
            Assert.That(entry.GetProperty("State").GetString(), Is.EqualTo("CommandConfirmed"));
            Assert.That(entry.GetProperty("SubmittedAt").GetSingle(), Is.InRange(42.4f, 45.1f));
            Assert.That(entry.GetProperty("ConfirmedAt").GetSingle(), Is.LessThan(45.87f));
            Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Source == source.EntityId && e.Effect.ActionId == 25862), Is.EqualTo(1));
            Assert.That(bridge.Resource("LITURGY_OF_THE_BELL"), Is.EqualTo(5), "Original native-confirmed placement must create the actual five-charge source effect");
            Assert.That(route.Gcds.Count, Is.GreaterThanOrEqualTo(18), "The test must also run original offensive admissions");
            Assert.That(route.Cancelled, Is.Zero);
            Assert.That(bridge.Faulted, Is.False, bridge.Failure);
        });
        // GodMode is used only to isolate the entry/placement regression; this is not a healing
        // throughput or native survival acceptance test. Existing incoming-feedback tests own
        // Bell's original per-hit response and the root native probe owns real first-Holy survival.
    }
}
