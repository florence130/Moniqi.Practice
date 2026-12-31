using System.Text.Json;
using System.Text.Json.Nodes;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    [Test, Category("JobStateProjection")]
    public void ResourceHintsTrackReplacementReorderingAndRemovalAcrossAdvances()
    {
        var actor = game.World.Party.AllMembers().OfType<SimPartyNpc>().First(a => a.ClassJob == 21);
        Assert.That(transport.TryBind(actor, out var source), Is.True);
        Assert.That(NpcCombatPresets.TryGet(21, out var preset), Is.True);
        var data = CombatJobNativeData.LoadEmbedded();
        (string Key, decimal Value)[] rows = [];
        JsonElement Dispatch(object request)
        {
            var state = engine.Dispatch(request);
            if (!JsonSerializer.SerializeToElement(request).GetProperty("op").ValueEquals("advance")) return state;
            var copy = JsonNode.Parse(state.GetRawText())!.AsObject();
            var resources = copy["resources"]!.AsArray();
            foreach (var (key, value) in rows)
                resources.Add(JsonSerializer.SerializeToNode(new { key, value, enabled = true, remaining = 0 }));
            return JsonSerializer.SerializeToElement(copy);
        }
        using var model = new CombatJobModelBridge(Dispatch, transport, data.Action, results.Add, "slot-war",
            "WAR", source!, preset!.Profile, preset.Action.Formula, nativeData: data);
        void Check(decimal expected, params (string, decimal)[] next)
        {
            rows = next;
            model.Advance(.1, autoEnabled: false);
            Assert.That(model.Resource("SLOT_TEST"), Is.EqualTo(expected));
            Assert.That(model.Resource("slot_test"), Is.Zero);
        }
        Check(1, ("OTHER", 5), ("SLOT_TEST", 1));
        Check(2.25m, ("OTHER", 5), ("SLOT_TEST", 2.25m));
        Check(3, ("SLOT_TEST", 3), ("OTHER", 6));
        Check(0);
        Check(0, ("OTHER", 8));
        Check(9, ("OTHER", 5), ("SLOT_TEST", 9));
    }

    [Test, Category("JobStateProjection")]
    public void HostAdvanceRechecksVisibilityEvenWhenTheResourceValueDoesNotChange()
    {
        var actor = game.World.Party.AllMembers().OfType<SimPartyNpc>().First(a => a.ClassJob == 21);
        Assert.That(transport.TryBind(actor, out var source), Is.True);
        Assert.That(NpcCombatPresets.TryGet(21, out var preset), Is.True);
        var data = CombatJobNativeData.LoadEmbedded().WithJobStatus("WAR", "TEST_STATUS", 1191);
        var predicted = true;
        JsonElement Dispatch(object request)
        {
            var state = engine.Dispatch(request);
            if (!JsonSerializer.SerializeToElement(request).GetProperty("op").ValueEquals("advance")) return state;
            var copy = JsonNode.Parse(state.GetRawText())!.AsObject();
            copy["resources"]!.AsArray().Add(JsonSerializer.SerializeToNode(new
            {
                key = "TEST_STATUS", value = 1, enabled = true, remaining = 5,
                grant = predicted ? new { sequence = "not-confirmed", actionId = 7531 } : null
            }));
            return JsonSerializer.SerializeToElement(copy);
        }
        using var model = new CombatJobModelBridge(Dispatch, transport, data.Action, results.Add, "projection-war",
            "WAR", source!, preset!.Profile, preset.Action.Formula, nativeData: data);
        foreach (var hidden in new[] { true, false, true, false })
        {
            predicted = hidden;
            model.Advance(.1, autoEnabled: false);
            Assert.That(model.Resource("TEST_STATUS"), Is.EqualTo(1));
            Assert.That(actor.FindStatus(1191, actor.GameObjectId) != null, Is.EqualTo(!hidden));
        }
    }

    [Test, Category("JobStateProjection")]
    public void HostAndSanitizedTransportAgreeOnIndependentResourceAndDebuffMasks()
    {
        var actor = game.Player!;
        Assert.That(transport.TryBind(actor, out var source), Is.True);
        var data = CombatJobNativeData.LoadEmbedded().WithBardStatuses(90);
        var enemies = new Dictionary<int, CombatActorToken> { [1] = target };
        var friends = new Dictionary<string, IReadOnlyList<CombatActorToken>>();
        var state = JsonSerializer.SerializeToElement(new
        {
            resources = new[] { new { key = "BARRAGE", value = 1, remaining = 8, enabled = true },
                new { key = "HAWKS_EYE", value = 1, remaining = 9, enabled = true } },
            debuffs = new[] { new { key = "CAUSTIC_BITE", target = 1, value = 1, remaining = 20 },
                new { key = "STORMBITE", target = 1, value = 1, remaining = 25 } }
        });
        var original = state.GetRawText();
        Assert.That(CombatJobModelBridge.SanitizeJobState(state, null, null), Is.EqualTo(state));
        foreach (var first in new[] { true, false })
        {
            bool[] resources = [first, !first], debuffs = [!first, first];
            var legacy = CombatJobModelBridge.SanitizeJobState(state, resources, debuffs);
            foreach (var field in new[] { "value", "remaining" })
            {
                Assert.That(legacy.GetProperty("resources")[first ? 0 : 1].GetProperty(field).GetInt32(), Is.Zero);
                Assert.That(legacy.GetProperty("debuffs")[first ? 1 : 0].GetProperty(field).GetInt32(), Is.Zero);
            }
            void Check()
            {
                Assert.That(actor.FindStatus(128, actor.GameObjectId) != null, Is.EqualTo(!first));
                Assert.That(actor.FindStatus(3861, actor.GameObjectId) != null, Is.EqualTo(first));
                Assert.That(enemy.FindStatus(1200, actor.GameObjectId) != null, Is.EqualTo(first));
                Assert.That(enemy.FindStatus(1201, actor.GameObjectId) != null, Is.EqualTo(!first));
            }
            transport.SynchronizeVisibleJobState(source!, "BRD", state, data, enemies, friends, resources, debuffs);
            Check();
            transport.ClearJobState(source!);
            transport.SynchronizeJobState(source!, "BRD", legacy, data, enemies, friends);
            Check();
        }
        Assert.That(state.GetRawText(), Is.EqualTo(original));
    }

    [Test, Category("JobStateProjection")]
    public void MedicineWithdrawalReachesTheNativeListBeforeTheNextOwnershipCheck()
    {
        var actor = game.Player!;
        Assert.That(transport.TryBind(actor, out var source), Is.True);
        Assert.That(NpcCombatPresets.TryGet(25, out var preset), Is.True);
        var medicine = CombatMedicineProfile.FromNpc(preset!);
        var data = CombatJobNativeData.LoadEmbedded().WithMedicine("BLM", medicine);
        void Project(int value) => transport.SynchronizeJobState(source!, "BLM", JsonSerializer.SerializeToElement(new
        {
            resources = new[] { new { key = "TINCTURE", value, remaining = value * 30, enabled = true } },
            debuffs = Array.Empty<object>()
        }), data, new Dictionary<int, CombatActorToken>(), new Dictionary<string, IReadOnlyList<CombatActorToken>>());
        foreach (var reset in new[] { false, true })
        {
            Project(1);
            actor.FlushPendingStatuses();
            var slot = fake.BattleCharas.Player.Statuses.Values.Single(s => s.StatusId == 49);
            Assert.That(slot.Param, Is.EqualTo(medicine.StatusParameter));
            // The model can retire a grant just after the character has flushed this frame.
            if (reset) transport.ClearJobState(source!);
            else Project(0);
            Assert.That(actor.FindStatus(49, actor.GameObjectId), Is.Null);
            Assert.That(fake.BattleCharas.Player.Statuses.Values.Any(s => s.StatusId == 49), Is.False);
        }
    }

    [Test, Category("JobStateProjection")]
    public void HiddenTrackerCannotSupplyMudraAndHidingEitherRowRemovesIt()
    {
        var actor = game.Player!;
        Assert.That(transport.TryBind(actor, out var source), Is.True);
        var data = CombatJobNativeData.LoadEmbedded().WithNinjaMudra();
        var state = JsonSerializer.SerializeToElement(new
        {
            resources = new object[] { new { key = "MUDRA_TRACKER", value = 12, remaining = (int?)null, enabled = true },
                new { key = "MUDRA", value = 1, remaining = 5, enabled = true } },
            debuffs = Array.Empty<object>()
        });
        foreach (var mask in new bool[][] { [false, false], [true, false], [false, false], [false, true] })
        {
            transport.SynchronizeVisibleJobState(source!, "NIN", state, data, new Dictionary<int, CombatActorToken>(),
                new Dictionary<string, IReadOnlyList<CombatActorToken>>(), mask, null);
            Assert.That(actor.FindStatus(496, actor.GameObjectId) != null, Is.EqualTo(!mask[0] && !mask[1]));
        }
    }

    [Category("JobStateProjection")]
    [TestCase("SMN", "IFRITS_FAVOR", 2724)]
    [TestCase("BLM", "THUNDERHEAD", 3870)]
    [TestCase("PCT", "SUBTRACTIVE_PALETTE", 3674)]
    [TestCase("RPR", "SOULSOW", 2594)]
    public void UntimedStatusStillRequiresVisibilityAndAnEnabledResource(string job, string key, int status)
    {
        var actor = game.Player!;
        Assert.That(transport.TryBind(actor, out var source), Is.True);
        var data = CombatJobNativeData.LoadEmbedded();
        data = job switch
        {
            "BLM" => data.WithBlackMageCastStatuses(), "PCT" => data.WithPictomancerColors(), _ => data.WithJobFollowUps(job)
        };
        foreach (var (enabled, hidden) in new[] { (true, false), (true, true), (true, false), (false, false) })
        {
            var state = JsonSerializer.SerializeToElement(new
            {
                resources = new[] { new { key, enabled, remaining = (int?)null, value = 1,
                    grant = new { sequence = "confirmed", actionId = 25838 } } },
                debuffs = Array.Empty<object>()
            });
            transport.SynchronizeVisibleJobState(source!, job, state, data, new Dictionary<int, CombatActorToken>(),
                new Dictionary<string, IReadOnlyList<CombatActorToken>>(), hidden ? [true] : null, null);
            Assert.That(actor.FindStatus((ushort)status, actor.GameObjectId) != null, Is.EqualTo(enabled && !hidden));
        }
    }
}
