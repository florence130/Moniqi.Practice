using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    public static IEnumerable<TestCaseData> HitCases => CombatJobCatalog.Jobs.SelectMany(job => new[] { (false, false), (true, false), (false, true), (true, true) }
        .Select(hit => new TestCaseData(job.JobId, job.Key, hit.Item1, hit.Item2).SetName($"NumericHit_{job.Key}_{hit.Item1}_{hit.Item2}")));

    private CombatJobModelBridge NumericBridge(uint job, string key, ObserveTransport observed, Func<CombatHitRolls> roll)
    {
        fake.BattleCharas.Player.ClassJob = (byte)job; transport.TryBind(game.Player!, out var token); NpcCombatPresets.TryGet(job, out var preset);
        var attributes = new CombatHitAttributes(2000, 1500, preset!.Profile.Determination, preset.SkillSpeed, preset.SpellSpeed);
        var model = new CombatJobModelBridge(engine.Dispatch, observed, id => new(id, 100, 1), results.Add, "numeric-" + key, key, token!, preset.Profile,
            preset.Action.Formula, new { criticalHit = attributes.CriticalHit, directHit = attributes.DirectHit, determination = attributes.Determination,
                skillSpeed = attributes.SkillSpeed, spellSpeed = attributes.SpellSpeed }, localPlayer: true,
            hitSettlement: new(CombatHitSettlement.Level90, attributes, roll));
        bridges.Add(model); return model;
    }

    // NumericBridge has no selected duty profile. Its single response includes the outcome and marker.
    private ActionEffectEntry DragoonOutcome(ObserveTransport observed, ushort request)
    {
        var packet = observed.Emitted.Single();
        Assert.That(packet.SourceSequence, Is.EqualTo(request));
        Assert.That(packet.ActionId, Is.EqualTo(75));
        var hit = packet.Targets!.Single();
        Assert.That(hit.Id.Id, Is.EqualTo(target.GameObjectId));
        Assert.That(hit.Effects, Has.Count.EqualTo(2));
        Assert.That(hit.Effects![1], Is.EqualTo(ActionEffectEntry.ActionMarker(75)));
        return hit.Effects[0];
    }

    [TestCaseSource(nameof(HitCases))]
    public void AllJobsSettleOneDiscreteHitAndDoNotRepeat(uint job, string key, bool critical, bool direct)
    {
        var observed = new ObserveTransport(transport); var rolls = 0;
        var model = NumericBridge(job, key, observed, () => { rolls++; return new(critical ? 0 : .999m, direct ? 0 : .999m, 1); });
        var action = engine.Dispatch(new { op = "catalog" }).GetProperty("jobs").EnumerateArray().Single(j => j.GetProperty("job").GetString() == key).GetProperty("probeAction").GetString()!;
        var before = enemy.Health;
        Assert.That(model.Press(action, "hit", [target], deferNative: true, nativeSequence: 91), Is.True);
        model.Advance(5); Assert.That(enemy.Health, Is.EqualTo(before)); Assert.That(rolls, Is.Zero);
        Assert.That(model.CompleteInput("hit"), Is.True); model.Advance(1);
        Assert.That(model.Faulted, Is.False, model.Failure);
        var receipt = results.Single(r => r.FormulaRevision == CombatHitSettlement.Revision);
        var effect = key == "DRG" ? DragoonOutcome(observed, 91) :
            observed.Emitted.Single(e => e.SourceSequence == 91).Targets!.Single().Effects!.Single(e => e.Type == 3);
        Assert.That(effect.Type, Is.EqualTo(3));
        Assert.That(effect.Param0, Is.EqualTo((critical ? 0x20 : 0) | (direct ? 0x40 : 0)));
        Assert.That((uint)effect.Value | (uint)effect.Param3 << 16, Is.EqualTo(receipt.NominalAmount));
        Assert.That(before - enemy.Health, Is.EqualTo(receipt.NominalAmount)); Assert.That(receipt.AppliedDelta, Is.EqualTo(receipt.NominalAmount));
        Assert.That(receipt.NativeValidated, Is.False); Assert.That(model.SettledDirectHits, Is.EqualTo(1)); Assert.That(rolls, Is.EqualTo(1));
        var after = enemy.Health; model.CompleteInput("hit"); model.Advance(2);
        Assert.That(enemy.Health, Is.EqualTo(after)); Assert.That(rolls, Is.EqualTo(1));
    }

    [Test] public void DeniedDamageDoesNotRollOrPretendToHaveSettledAHit()
    {
        var observed = new ObserveTransport(transport); var rolls = 0;
        var model = NumericBridge(22, "DRG", observed, () => { rolls++; return new(0, 0, 1); });
        transport.DamageAdmissionPolicy = (_, _, _, _) => new(CombatDamageAdmissionState.Denied, "test denial", "denied");
        var before = enemy.Health; model.Press("TRUE_THRUST", "denied", [target], deferNative: true, nativeSequence: 92);
        model.Advance(2); model.CompleteInput("denied");
        Assert.That(model.Faulted, Is.False, model.Failure); Assert.That(enemy.Health, Is.EqualTo(before));
        Assert.That(rolls, Is.Zero); Assert.That(model.SettledDirectHits, Is.Zero);
        Assert.That(DragoonOutcome(observed, 92), Is.EqualTo(ActionEffectEntry.Invulnerable()));
    }

    [Test] public void FailedConfirmationRetainsOneIssuedOutcomeWithoutPublishingAConfirmedHit()
    {
        var observed = new ObserveTransport(transport) { FailConfirm = true }; var rolls = 0;
        var model = NumericBridge(22, "DRG", observed, () => { rolls++; return new(0, 0, 1); });
        model.Press("TRUE_THRUST", "uncertain", [target], deferNative: true, nativeSequence: 93); model.Advance(2); model.CompleteInput("uncertain");
        Assert.That(model.Faulted, Is.True); Assert.That(model.SettledDirectHits, Is.Zero); Assert.That(rolls, Is.EqualTo(1));
        Assert.Throws<InvalidOperationException>(() => model.CompleteInput("uncertain")); Assert.That(rolls, Is.EqualTo(1));
        Assert.That(DragoonOutcome(observed, 93).Type, Is.EqualTo(3));
        Assert.That(results.Any(r => r.State == "partial"), Is.True);
    }

    [Test] public void AreaRecipientsRollSeparatelyUnderOneConfirmedActionSequence()
    {
        var observed = new ObserveTransport(transport); var rolls = 0;
        var model = NumericBridge(24, "WHM", observed, () => ++rolls == 1 ? new(.999m, .999m, 1) : new(0, 0, 1));
        var other = game.World.Children.OfType<AnoMech.Core.SimObjects.SimEnemy>().First(e => e.Targetable && e != enemy);
        transport.TryBind(other, out var otherToken);
        model.Press("HOLY_III", "area", [target, otherToken!], deferNative: true, nativeSequence: 94);
        model.Advance(5); model.CompleteInput("area"); model.Advance(2);
        Assert.That(model.Faulted, Is.False, model.Failure); Assert.That(rolls, Is.EqualTo(2));
        var action = observed.Emitted.Single(e => e.SourceSequence == 94);
        Assert.That(action.Targets!.SelectMany(t => t.Effects!).Where(e => e.Type == 3).Select(e => e.Param0), Is.EqualTo(new byte[] { 0, 0x60 }));
        Assert.That(results.Count(r => r.FormulaRevision == CombatHitSettlement.Revision), Is.EqualTo(2));
        Assert.That(model.SettledDirectHits, Is.EqualTo(2));
    }

    [Test] public void LifeSurgeGuaranteeAndExpiredPartyBuffUseTheFrozenSourceSnapshot()
    {
        var observed = new ObserveTransport(transport);
        var model = NumericBridge(22, "DRG", observed, () => new(.999m, .999m, 1));
        model.Press("LIFE_SURGE", "life", [target], nativeSequence: 96); model.Advance(1);
        var start = model.Snapshot.GetProperty("time").GetDouble();
        model.SetPartyEffects([new(1878, 1, start, start + .1, null)]);
        model.Press("TRUE_THRUST", "hit", [target], deferNative: true, nativeSequence: 95); model.Advance(3); model.CompleteInput("hit");
        Assert.That(model.Faulted, Is.False, model.Failure);
        var receipt = results.Single(r => r.FormulaRevision == CombatHitSettlement.Revision);
        Assert.That(receipt.CalculationSteps!["critical"], Is.EqualTo(1)); Assert.That(receipt.CalculationSteps["direct"], Is.Zero);
        Assert.That(receipt.CalculationSteps["criticalRateConversion"], Is.EqualTo(1));
        Assert.That(receipt.CalculationSteps["snapshotTime"], Is.LessThan((decimal)(start + .1)));
        Assert.That(receipt.CalculationSteps["applicationTime"], Is.GreaterThan((decimal)(start + .1)));
        var noParty = decimal.Floor(receipt.CalculationSteps["baseAmount"] * receipt.CalculationSteps["criticalMultiplier"]);
        Assert.That(receipt.NominalAmount, Is.EqualTo((uint)decimal.Floor(noParty * 1.06m)));
    }
}
