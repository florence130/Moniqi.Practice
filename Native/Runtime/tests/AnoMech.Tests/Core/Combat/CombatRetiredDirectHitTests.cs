using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Scenarios;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    [TestCase("recycled")]
    [TestCase("live")]
    [TestCase("missing-numeric")]
    public void RetiredDirectHitRequiresBothAnEmptyRosterAndTheOriginalSlotToBeRecycled(string mode)
    {
        fake.BattleCharas.Player.ClassJob = 22;
        fake.BattleCharas.Player.Level = 100;
        transport = new(game.World, Guid.NewGuid(), () => 1, () => true, () => true)
            { JobSync = CombatJobSync.Level100Item735V1 };
        Assert.That(transport.TryBind(enemy, out var original), Is.True);
        target = original!;
        Assert.That(transport.TryBind(game.Player!, out var caster), Is.True);
        var data = CombatJobNativeData.LoadEmbedded();
        var job = CombatSyncedJob.Preset100(CombatJobCatalog.Find(22)!, player: true);
        var origin = fake.BattleCharas.Player.Position;
        enemy.Proxy!.SetPos(origin, 0);
        CombatActorToken AddTarget()
        {
            var next = game.World.SpawnEnemy(enemy.SpawnConfig with
            {
                Placement = new(Vector3.Zero, 0), Targetable = true, MaxHealth = 10000000, InitialHealth = 10000000
            })!;
            next.Proxy!.SetPos(origin, 0);
            Assert.That(transport.TryBind(next, out var token), Is.True);
            return token!;
        }

        var observed = false;
        JsonElement Dispatch(object request)
        {
            var state = engine.Dispatch(request);
            if (state.ValueKind != JsonValueKind.Object || !state.TryGetProperty("events", out var events) ||
                !events.EnumerateArray().Any(e => e.GetProperty("kind").ValueEquals("damage") &&
                    e.GetProperty("args")[0].GetProperty("skill").ValueEquals("TRUE_THRUST"))) return state;
            observed = true;
            if (mode == "recycled") return state;
            // Corrupt a real, live event. An empty numeric array alone must
            // never turn a broken receipt into a valid cancelled action.
            var copy = JsonNode.Parse(state.GetRawText())!;
            var hit = copy["events"]!.AsArray().Where(e => e!["kind"]?.GetValue<string>() == "damage")
                .Select(e => e!["args"]![0]!)
                .Single(p => p["skill"]?.GetValue<string>() == "TRUE_THRUST");
            hit["numericTargets"] = new JsonArray();
            if (mode == "live")
            {
                hit["targetCount"] = 0;
                hit["targets"] = new JsonArray();
                hit["perTarget"] = new JsonArray();
                hit["expectedPotency"] = 0;
            }
            return JsonSerializer.SerializeToElement(copy);
        }

        CombatJobActionMetadata? Metadata(uint id) => data.Action(id) is { } row
            ? PlayerTargeting.WithWeaponRange(row, 22, CombatJobSync.Level100Item735V1) : null;
        using var model = job.Create(Dispatch, transport, Metadata, results.Add, "retired-hit", caster!, data,
            true, new Rng(1079).Fork, () => engine.SessionRevision("retired-hit"));
        model.SetFriendlyParty([caster!]);
        if (mode == "recycled")
        {
            // Fill the enemy table through ordinary automatic target changes.
            foreach (var binding in new[] { target }.Concat(Enumerable.Range(0, 15).Select(_ => AddTarget())))
            {
                model.SetAutoTarget(binding);
                model.Advance(.01);
            }
        }
        Assert.That(model.Press("TRUE_THRUST", "late", [target], deferNative: true, nativeSequence: 17), Is.True, model.Failure);
        Assert.That(model.CompleteInput("late"), Is.True);
        CombatActorToken? replacement = null;
        if (mode == "recycled")
        {
            fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!.Health = 0;
            replacement = AddTarget();
            model.SetAutoTarget(replacement);
            model.Advance(.01);
        }
        model.Advance(3, autoEnabled: false);
        Assert.That(observed, Is.True, model.Failure);
        if (mode != "recycled")
        {
            Assert.That(model.Faulted, Is.True);
            Assert.That(model.Failure, Does.Contain("numerical snapshot"));
            return;
        }
        Assert.That(model.Faulted, Is.False, model.Failure);
        var cancelled = results.Single(r => r.ActionId == 75);
        Assert.That((cancelled.State, cancelled.TargetEntityId), Is.EqualTo(("cancelled", target.EntityId)));
        Assert.That(cancelled.AppliedDelta, Is.Zero);
        Assert.That(model.SettledDirectHits, Is.Zero);
        Assert.That(model.Press("TRUE_THRUST", "next", [replacement!], nativeSequence: 18), Is.True, model.Failure);
        model.Advance(2, autoEnabled: false);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(results.Single(r => r.ActionId == 75 && r.AppliedDelta > 0).TargetEntityId, Is.EqualTo(replacement!.EntityId));
        Assert.That(model.SettledDirectHits, Is.EqualTo(1));
    }
}
