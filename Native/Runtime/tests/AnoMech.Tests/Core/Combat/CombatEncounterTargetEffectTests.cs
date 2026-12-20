using System.Text.Json;
using System.Text.Json.Nodes;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    private CombatJobModelBridge EncounterBridge(uint job = 22, string key = "DRG", bool selected = true,
        Func<JsonElement, JsonElement>? transform = null)
    {
        fake.BattleCharas.Player.ClassJob = (byte)job;
        transport.TryBind(game.Player!, out var token); NpcCombatPresets.TryGet(job, out var preset);
        var attributes = new CombatHitAttributes(2000, 1500, preset!.Profile.Determination, preset.SkillSpeed, preset.SpellSpeed);
        JsonElement Dispatch(object request)
        {
            var result = engine.Dispatch(request);
            return transform?.Invoke(result) ?? result;
        }
        var model = new CombatJobModelBridge(Dispatch, transport, id => new(id, 100, 1), results.Add,
            "encounter-" + key, key, token!, preset.Profile, preset.Action.Formula,
            new { criticalHit = attributes.CriticalHit, directHit = attributes.DirectHit, determination = attributes.Determination,
                skillSpeed = attributes.SkillSpeed, spellSpeed = attributes.SpellSpeed }, localPlayer: true,
            hitSettlement: new(CombatHitSettlement.Level90, attributes, () => new(.999m, .999m, 1)),
            encounterTargetProfile: selected ? CombatEncounterTargetGrant.Profile90 : null,
            encounterWorldOrigin: selected ? game.World.Events.Elapsed : null);
        bridges.Add(model); return model;
    }

    private CombatEncounterTargetGrant EncounterGrant()
    {
        var status = enemy.AddStatus(2733, stacks: 1, overrideStacks: true)!;
        var grant = new CombatEncounterTargetGrant(game.World, enemy, status);
        transport.EncounterTargetEffectPolicy = actor => ReferenceEquals(actor, enemy) ? [grant] : [];
        return grant;
    }

    private CombatEncounterTargetGrant DamageDownGrant(SimCharacter holder, SimCharacter caster)
    {
        var status = holder.AddStatus(3166, 180f, 1, true, caster.GameObjectId)!;
        return new CombatEncounterTargetGrant(game.World, holder, status);
    }

    [TestCase(false, false, false)]
    [TestCase(true, false, false)]
    [TestCase(true, true, false)]
    [TestCase(true, false, true)]
    public void EncounterDamageDownIsFrozenOnceForItsSourceAndMatchesThePacket(bool selected, bool twoOrbs, bool otherMember)
    {
        SimCharacter holder = otherMember ? game.World.Party.AllMembers().OfType<SimPartyNpc>().First() : game.Player!;
        var first = DamageDownGrant(holder, enemy);
        var grants = new List<CombatEncounterTargetGrant> { first };
        if (twoOrbs)
            grants.Add(DamageDownGrant(holder, game.World.Children.OfType<SimEnemy>().First(e => e != enemy && e.IsAlive())));
        transport.EncounterTargetEffectPolicy = actor => ReferenceEquals(actor, holder) ? grants : [];
        var model = EncounterBridge(selected: selected);
        var before = enemy.Health;
        Assert.That(model.Press("TRUE_THRUST", "penalty", [target], deferNative: true, nativeSequence: 405), Is.True);
        fake.Frame(.1f, game.Tick);
        foreach (var grant in grants) grant.Status.Despawn();
        model.Advance(2);
        Assert.That(model.CompleteInput("penalty"), Is.True, model.Failure);
        var receipt = results.Single(r => r.FormulaRevision == CombatHitSettlement.Revision);
        var applies = selected && !otherMember;
        var expected = (uint)decimal.Floor(receipt.CalculationSteps!["baseAmount"] * (applies ? .50m : 1));
        var effect = fake.BattleCharas.ActionEffects.Single(e => e.Effect.SourceSequence == 405).Effect.Targets!.Single().Effects!.Single(e => e.Type == 3);
        Assert.Multiple(() =>
        {
            Assert.That(model.Faulted, Is.False, model.Failure);
            Assert.That(receipt.NominalAmount, Is.EqualTo(expected));
            Assert.That(receipt.AppliedDelta, Is.EqualTo(expected));
            Assert.That(before - enemy.Health, Is.EqualTo(expected));
            Assert.That((uint)effect.Value | (uint)effect.Param3 << 16, Is.EqualTo(expected));
            Assert.That(receipt.CalculationSteps.Count(p => p.Key.EndsWith(CombatEncounterTargetGrant.DamageDownFactor)), Is.EqualTo(applies ? 1 : 0));
        });
    }

    [Test]
    public void EncounterDamageDownNeverChangesAnAlreadySnapshottedAttack()
    {
        transport.EncounterTargetEffectPolicy = _ => [];
        var model = EncounterBridge();
        Assert.That(model.Press("TRUE_THRUST", "before-cross", [target], deferNative: true, nativeSequence: 406), Is.True);
        fake.Frame(.1f, game.Tick);
        var grant = DamageDownGrant(game.Player!, enemy);
        transport.EncounterTargetEffectPolicy = actor => ReferenceEquals(actor, game.Player) ? [grant] : [];
        model.Advance(2);
        Assert.That(model.CompleteInput("before-cross"), Is.True, model.Failure);
        var receipt = results.Single(r => r.FormulaRevision == CombatHitSettlement.Revision);
        Assert.That(receipt.CalculationSteps!.Any(p => p.Key.EndsWith(CombatEncounterTargetGrant.DamageDownFactor)), Is.False);
    }

    [Test]
    public void EncounterDamageDownNeedsAnActualTimedGrantOnThePartyMember()
    {
        Assert.Throws<InvalidOperationException>(() => new CombatEncounterTargetGrant(game.World, enemy,
            enemy.AddStatus(3166, 180f, sourceObject: enemy.GameObjectId)!));
        Assert.Throws<InvalidOperationException>(() => new CombatEncounterTargetGrant(game.World, game.Player!,
            game.Player!.AddStatus(3166, sourceObject: enemy.GameObjectId)!));
        Assert.Throws<InvalidOperationException>(() => new CombatEncounterTargetGrant(game.World, game.Player!,
            game.Player!.AddStatus(2733)!));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void EncounterTargetDamageUsesOneFrozenFactorAndMatchesPacketReceiptAndHealth(bool selected)
    {
        EncounterGrant();
        var model = EncounterBridge(selected: selected);
        var before = enemy.Health;
        Assert.That(model.Press("TRUE_THRUST", "encounter", [target], deferNative: true, nativeSequence: 401), Is.True);
        enemy.FindStatus(2733)!.Despawn();
        fake.Frame(.1f, game.Tick);
        model.Advance(2);
        Assert.That(enemy.Health, Is.EqualTo(before));
        Assert.That(model.CompleteInput("encounter"), Is.True, model.Failure);
        var receipt = results.Single(r => r.FormulaRevision == CombatHitSettlement.Revision);
        var expected = (uint)decimal.Floor(receipt.CalculationSteps!["baseAmount"] * (selected ? 1.3m : 1));
        var effect = fake.BattleCharas.ActionEffects.Single(e => e.Effect.SourceSequence == 401).Effect.Targets!.Single().Effects!.Single(e => e.Type == 3);
        Assert.Multiple(() =>
        {
            Assert.That(model.Faulted, Is.False, model.Failure);
            Assert.That(receipt.NominalAmount, Is.EqualTo(expected));
            Assert.That(receipt.AppliedDelta, Is.EqualTo(expected));
            Assert.That(before - enemy.Health, Is.EqualTo(expected));
            Assert.That((uint)effect.Value | (uint)effect.Param3 << 16, Is.EqualTo(expected));
            Assert.That(receipt.Calibration!.Contains(CombatEncounterTargetGrant.Profile90), Is.EqualTo(selected));
            Assert.That(receipt.CalculationSteps.Count(p => p.Key.EndsWith(CombatEncounterTargetGrant.FactorSource)), Is.EqualTo(selected ? 1 : 0));
        });
    }

    [Test]
    public void EncounterGrantAfterDirectSnapshotCannotChangeItsPendingNativeHit()
    {
        transport.EncounterTargetEffectPolicy = _ => [];
        var model = EncounterBridge();
        Assert.That(model.Press("TRUE_THRUST", "before-grant", [target], deferNative: true, nativeSequence: 402), Is.True);
        fake.Frame(.1f, game.Tick);
        EncounterGrant(); model.Advance(2); model.CompleteInput("before-grant");
        var receipt = results.Single(r => r.FormulaRevision == CombatHitSettlement.Revision);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(receipt.CalculationSteps!.Any(p => p.Key.EndsWith(CombatEncounterTargetGrant.FactorSource)), Is.False);
    }

    [Test]
    public void EncounterGrantDuringCastUsesTheConfirmationSnapshotAndExplicitWorldOrigin()
    {
        transport.EncounterTargetEffectPolicy = _ => [];
        fake.Frame(2, game.Tick);
        var model = EncounterBridge(24, "WHM");
        Assert.That(model.Press("GLARE_III", "cast-grant", [target], deferNative: true, nativeSequence: 403), Is.True);
        fake.Frame(.5f, game.Tick); model.Advance(.5);
        EncounterGrant(); fake.Frame(2, game.Tick); model.Advance(2); model.CompleteInput("cast-grant"); model.Advance(1);
        var receipt = results.Single(r => r.FormulaRevision == CombatHitSettlement.Revision);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(receipt.CalculationSteps!.Single(p => p.Key.EndsWith(CombatEncounterTargetGrant.FactorSource)).Value, Is.EqualTo(1.3m));
        Assert.That(receipt.CalculationSteps!["snapshotTime"], Is.GreaterThan(.5m));
    }

    [Test]
    public void EncounterGrantImmediatelyFlushesTheRealNativeStatusList()
    {
        var native = (ICombatStatusReadback)enemy.Proxy!;
        Assert.That(native.ReadCombatStatuses()!.Any(s => s.StatusId == 2733), Is.False);
        EncounterGrant();
        var row = native.ReadCombatStatuses()!.Single(s => s.StatusId == 2733);
        Assert.That(row.RemainingTime, Is.Zero);
        Assert.That(row.SourceEntityId, Is.Zero);
    }

    [TestCase("missing")]
    [TestCase("source")]
    [TestCase("param")]
    public void EncounterGrantRejectsNativeStatusDrift(string corruption)
    {
        EncounterGrant();
        var native = fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!;
        if (corruption == "missing") native.Statuses.Clear();
        else
        {
            var pair = native.Statuses.Single(s => s.Key.StatusId == 2733);
            native.Statuses[pair.Key] = pair.Value with { Param = corruption == "param" ? (ushort)2 : pair.Value.Param,
                SourceEntityId = corruption == "source" ? 123u : pair.Value.SourceEntityId };
        }
        transport.TryBind(game.Player!, out var source);
        Assert.Throws<InvalidOperationException>(() => transport.ReadEncounterTargetEffects(source!, [target]));
    }

    [Test]
    public void EncounterGrantRejectsAnUnownedRefreshOfTheSameLogicalStatus()
    {
        EncounterGrant(); enemy.AddStatus(2733, stacks: 1, overrideStacks: true);
        transport.TryBind(game.Player!, out var source);
        Assert.Throws<InvalidOperationException>(() => transport.ReadEncounterTargetEffects(source!, [target]));
    }

    [Test]
    public void EncounterStatusRemovalRetainsOnlyItsActualPastWindow()
    {
        var grant = EncounterGrant();
        fake.Frame(.2f, game.Tick); grant.Status.Despawn();
        transport.TryBind(game.Player!, out var source);
        var window = transport.ReadEncounterTargetEffects(source!, [target]).Single();
        Assert.That(window.End, Is.EqualTo(game.World.Events.Elapsed));
        Assert.That(window.End, Is.GreaterThan(window.Start));
        enemy.AddStatus(2733);
        Assert.That(transport.ReadEncounterTargetEffects(source!, [target]).Single(), Is.EqualTo(window));
    }

    [TestCase("remove")]
    [TestCase("duplicate")]
    [TestCase("factor")]
    [TestCase("revision")]
    [TestCase("snapshot")]
    public void EncounterNumericPayloadCannotForgeItsOriginalNativeWindow(string corruption)
    {
        EncounterGrant();
        JsonElement Tamper(JsonElement state)
        {
            if (!state.TryGetProperty("events", out _)) return state;
            var node = JsonNode.Parse(state.GetRawText())!;
            foreach (var entry in node["events"]!.AsArray())
            {
                if ((string?)entry!["kind"] != "damage" || (string?)entry["args"]![0]!["skill"] != "TRUE_THRUST") continue;
                var input = entry["args"]![0]!["numericTargets"]![0]!;
                if (corruption == "snapshot") input.AsObject().Remove("encounterTargetSnapshot");
                else if (corruption == "revision") input["encounterTargetSnapshot"]!["revision"] = 9999;
                else if (corruption == "remove") input["factors"]!.AsArray().Clear();
                else if (corruption == "factor") input["factors"]![0]!["factor"] = 1.5;
                else input["factors"]!.AsArray().Add(input["factors"]![0]!.DeepClone());
            }
            return JsonSerializer.SerializeToElement(node);
        }
        var model = EncounterBridge(transform: Tamper);
        var before = enemy.Health;
        Assert.That(model.Press("TRUE_THRUST", "tampered", [target], nativeSequence: 404), Is.True);
        try { model.Advance(2); } catch (InvalidOperationException) { }
        Assert.That(model.Faulted, Is.True);
        Assert.That(model.SettledDirectHits, Is.Zero);
        Assert.That(enemy.Health, Is.EqualTo(before));
    }
}
