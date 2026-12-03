using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Tests.Core.Combat;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    private CombatJobModelBridge DsrDragoonStatusModel(ObserveTransport observed, bool selected = true)
    {
        var metadataModel = bridges.FirstOrDefault(b => b.Snapshot.GetProperty("job").GetString() == "DRG")
            ?? PlayerPolicyModel("DRG", observed);
        Assert.That(transport.TryBind(game.Player!, out var source), Is.True);
        var attributes = CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request(22));
        var stats = attributes.HitAttributes;
        var id = "dsr-drg-native-" + Guid.NewGuid().ToString("N");
        CombatJobActionMetadata? Metadata(uint action)
        {
            if (P1Metadata(metadataModel, action) is not { } known) return null;
            var row = playerPolicySheets!.GetExcelSheet<Lumina.Excel.Sheets.Action>()!.GetRow(action);
            return known with { AttackType = row.AttackType.RowId is >= 1 and <= 6 ? (byte)row.AttackType.RowId : (byte)1 };
        }
        var native = CombatJobNativeData.LoadEmbedded();
        if (selected) native = native.WithDsrDragoonStatus90("DRG", 90, CombatDsrDragoonNativeRules.Profile90);
        var model = new CombatJobModelBridge(engine.Dispatch, new BarrageTransport(observed, transport), Metadata, results.Add,
            id, "DRG", source!, attributes.Numeric, DirectFormula.PhysicalDamage,
            new { criticalHit = stats.CriticalHit, directHit = stats.DirectHit, determination = stats.Determination,
                skillSpeed = stats.SkillSpeed, spellSpeed = stats.SpellSpeed, procMode = "Never" }, native, localPlayer: true,
            hitSettlement: new(CombatHitSettlement.Level90, stats, () => new(.999m, .999m, 1),
                CnPotencyProfileId: "cn-2026.10.06-potencies90-v1"), sourceRevision: () => engine.SessionRevision(id));
        model.SetFriendlyParty([source!]); bridges.Add(model); return model;
    }

    [Test]
    public void SelectedDragoonReadyWaitsForActualGeirNativeConfirmationAndOriginalNastrondConsumesIt()
    {
        var observed = new ObserveTransport(transport); var model = DsrDragoonStatusModel(observed);
        var origin = P1LifeInput(model, "GEIRSKOGUL", 1800, complete: false);
        Assert.That(model.Resource("NASTROND_READY"), Is.Zero, "Original refreshBuff schedules a zero-delay event; Press does not tick it.");
        model.Advance(.001, false);
        Assert.That(model.Resource("NASTROND_READY"), Is.EqualTo(1));
        Assert.That(game.Player!.FindStatus(3844, game.Player.GameObjectId), Is.Null);
        Assert.That(model.HasConfirmedPlannedInput(origin), Is.False);
        Assert.That(model.CompleteInput(origin), Is.True);
        Assert.That(game.Player.FindStatus(3844, game.Player.GameObjectId), Is.Null,
            "Completing the wrapper before the source .67s effect is not native confirmation.");
        model.Advance(.659, false);
        Assert.That(model.HasConfirmedPlannedInput(origin), Is.False);
        Assert.That(game.Player.FindStatus(3844, game.Player.GameObjectId), Is.Null);
        model.Advance(.05, false);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(model.HasConfirmedPlannedInput(origin), Is.True);
        Assert.That(game.Player.FindStatus(3844, game.Player.GameObjectId), Is.Not.Null);
        Assert.That(observed.Emitted.Count(e => e.ActionId == 3555), Is.EqualTo(1));
        var geir = observed.Emitted.Single(e => e.ActionId == 3555);
        Assert.That(geir.SourceSequence, Is.EqualTo(1800));
        var before = enemy.Health;
        var nastrond = P1LifeInput(model, "NASTROND", 1801);
        Assert.That(model.Resource("NASTROND_READY"), Is.Zero);
        Assert.That(game.Player.FindStatus(3844, game.Player.GameObjectId), Is.Null);
        Assert.That(model.HasConfirmedPlannedInput(nastrond), Is.False);
        Assert.That(enemy.Health, Is.EqualTo(before));
        model.Advance(.77, false);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(model.HasConfirmedPlannedInput(nastrond), Is.True);
        Assert.That(enemy.Health, Is.LessThan(before));
        Assert.That(observed.Emitted.Count(e => e.ActionId == 7400), Is.EqualTo(1));
        Assert.That(observed.Emitted.Single(e => e.ActionId == 7400).SourceSequence, Is.EqualTo(1801));
    }

    [TestCase("expiry")] [TestCase("dispose")] [TestCase("death")]
    public void SelectedDragoonNativeReadyRetiresWithOriginalLifetime(string ending)
    {
        var model = DsrDragoonStatusModel(new ObserveTransport(transport));
        P1LifeInput(model, "GEIRSKOGUL", 1810); model.Advance(.71, false);
        Assert.That(game.Player!.FindStatus(3844, game.Player.GameObjectId), Is.Not.Null);
        if (ending == "dispose") model.Dispose();
        else if (ending == "expiry") model.Advance(20, false);
        else
        {
            var life = game.Player.LifeRevision;
            Assert.That(game.GodMode, Is.False);
            Assert.That(game.Player.Die(0, "Selected Dragoon status lifecycle fixture"), Is.True);
            Assert.That(game.Player.Dead, Is.True);
            Assert.That(game.Player.Health, Is.Zero);
            Assert.That(game.Player.LifeRevision, Is.GreaterThan(life));
            Assert.That(model.SourceDeathStateReason, Is.Not.Null);
            Assert.That(game.Player.FindStatus(3844, game.Player.GameObjectId), Is.Null);
            model.Advance(.01, false);
            game.Player.ClearRunState();
            Assert.That(game.Player.Dead, Is.False);
            Assert.That(game.Player.Health, Is.GreaterThan(0));
            model.Advance(.01, false);
            Assert.That(model.SourceDeathStateReason, Is.Not.Null);
            Assert.That(model.Actions(7400).All(a => !a.Ready), Is.True, "Restored native life cannot reuse the old blocked source session.");
        }
        Assert.That(game.Player.FindStatus(3844, game.Player.GameObjectId), Is.Null);
    }

    [Test]
    public void SelectedDragoonNativeReadyDoesNotAppearAfterUncertainOriginalReceipt()
    {
        var observed = new ObserveTransport(transport); var model = DsrDragoonStatusModel(observed);
        var origin = P1LifeInput(model, "GEIRSKOGUL", 1820);
        observed.FailConfirm = true; model.Advance(.71, false);
        Assert.That(model.Faulted, Is.True);
        Assert.That(model.HasConfirmedPlannedInput(origin), Is.False);
        Assert.That(game.Player!.FindStatus(3844, game.Player.GameObjectId), Is.Null);
        Assert.That(observed.Emitted.Count(e => e.ActionId == 3555), Is.EqualTo(1));
    }

    [Test]
    public void SelectedDragoonLateCancelUsesExistingOriginalInstantSemanticsWithoutRefundOrDuplicateRelease()
    {
        var observed = new ObserveTransport(transport); var model = DsrDragoonStatusModel(observed);
        var origin = P1LifeInput(model, "GEIRSKOGUL", 1830, complete: false);
        var cooldowns = model.Snapshot.GetProperty("cooldowns").GetRawText();
        Assert.That(model.Resource("LIFE_OF_THE_DRAGON"), Is.Zero);
        Assert.That(P1OriginalInputLock(model), Is.EqualTo(.7).Within(.00001));
        Assert.That(model.CancelInput(origin), Is.True);
        Assert.That(model.Snapshot.GetProperty("cooldowns").GetRawText(), Is.EqualTo(cooldowns));
        Assert.That(P1OriginalInputLock(model), Is.EqualTo(.7).Within(.00001));
        Assert.That(model.HasConfirmedPlannedInput(origin), Is.False);
        model.Advance(.001, false);
        Assert.That(model.Resource("LIFE_OF_THE_DRAGON"), Is.EqualTo(1));
        Assert.That(model.Resource("NASTROND_READY"), Is.EqualTo(1));
        Assert.That(P1OriginalInputLock(model), Is.EqualTo(.699).Within(.00001));
        Assert.That(game.Player!.FindStatus(3844, game.Player.GameObjectId), Is.Null);
        model.Advance(.709, false);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(model.HasConfirmedPlannedInput(origin), Is.True);
        Assert.That(game.Player.FindStatus(3844, game.Player.GameObjectId), Is.Not.Null);
        Assert.That(observed.Emitted.Count(e => e.ActionId == 3555), Is.EqualTo(1));
        Assert.That(model.LateCancellationConfirmations, Is.EqualTo(1));
        Assert.That(model.Actions(3555).All(a => !a.Ready), Is.True);
    }

    [Test]
    public void SelectedDragoonDoesNotAdoptOrRemoveAnExternalNastrondStatus()
    {
        var model = DsrDragoonStatusModel(new ObserveTransport(transport));
        var external = game.Player!.AddStatus(3844, 30, 1, true, game.Player.GameObjectId, broadcastAddEvent: false);
        Assert.That(external, Is.Not.Null);
        P1LifeInput(model, "GEIRSKOGUL", 1840); model.Advance(.71, false);
        Assert.That(game.Player.FindStatus(3844, game.Player.GameObjectId), Is.SameAs(external));
        P1LifeInput(model, "NASTROND", 1841); model.Advance(.77, false); model.Dispose();
        Assert.That(external!.IsActive, Is.True);
        Assert.That(game.Player.FindStatus(3844, game.Player.GameObjectId), Is.SameAs(external));
    }

    [Test]
    public void UnselectedDragoonOriginalSourceStillWorksWithoutResolvingAmbiguousNativeReady()
    {
        var model = DsrDragoonStatusModel(new ObserveTransport(transport), false);
        var origin = P1LifeInput(model, "GEIRSKOGUL", 1850); model.Advance(.71, false);
        Assert.That(model.HasConfirmedPlannedInput(origin), Is.True);
        Assert.That(model.Resource("NASTROND_READY"), Is.EqualTo(1));
        Assert.That(model.DsrDragoonNativeStatusProfile, Is.Null);
        Assert.That(game.Player!.FindStatus(3844, game.Player.GameObjectId), Is.Null);
    }

    [Test]
    public void SelectedDragoonMappingClonesAndSurvivesExistingNativeMetadataClones()
    {
        var original = CombatJobNativeData.LoadEmbedded();
        var selected = original.WithDsrDragoonStatus90("DRG", 90, CombatDsrDragoonNativeRules.Profile90);
        Assert.That(original.Status("DRG", "NASTROND_READY"), Is.Null);
        Assert.That(original.DsrDragoonStatusProfile, Is.Null);
        Assert.That(selected.Status("DRG", "NASTROND_READY"), Is.EqualTo(3844));
        Assert.That(selected.Status("DRG", "LIFE_OF_THE_DRAGON"), Is.EqualTo(original.Status("DRG", "LIFE_OF_THE_DRAGON")));
        foreach (var copy in new[] { selected.WithMeleeUtilities(), selected.WithRoleResistance90() })
        {
            Assert.That(copy.DsrDragoonStatusProfile, Is.EqualTo(CombatDsrDragoonNativeRules.Profile90));
            Assert.That(copy.Status("DRG", "NASTROND_READY"), Is.EqualTo(3844));
        }
    }

    [TestCase("DRG", 70)] [TestCase("DRG", 80)] [TestCase("DRG", 100)] [TestCase("WHM", 90)]
    public void SelectedDragoonNativeContractRejectsUnownedJobAndLevel(string job, int level)
    {
        var original = CombatJobNativeData.LoadEmbedded();
        Assert.Throws<InvalidOperationException>(() => original.WithDsrDragoonStatus90(job, level, CombatDsrDragoonNativeRules.Profile90));
        Assert.That(original.Status("DRG", "NASTROND_READY"), Is.Null);
    }
    [Test]
    public void SelectedDragoonNativeProjectionPreservesOriginalSourceCooldownsAndSettledDamage()
    {
        (string Resources, string Cooldowns, uint[] Applied) Run(bool selected)
        {
            var observed = new ObserveTransport(transport); var model = DsrDragoonStatusModel(observed, selected);
            var start = results.Count;
            P1LifeInput(model, "GEIRSKOGUL", 1860); model.Advance(.71, false);
            P1LifeInput(model, "NASTROND", 1861); model.Advance(.77, false);
            Assert.That(model.Faulted, Is.False, model.Failure);
            var value = (model.Snapshot.GetProperty("resources").GetRawText(), model.Snapshot.GetProperty("cooldowns").GetRawText(),
                results.Skip(start).Where(r => r.State == "applied" && r.ActionId is 3555 or 7400).Select(r => r.AppliedDelta).ToArray());
            Assert.That(value.Item3, Has.Length.EqualTo(2));
            model.Dispose(); return value;
        }
        var original = Run(false); var selected = Run(true);
        Assert.That(selected.Resources, Is.EqualTo(original.Resources));
        Assert.That(selected.Cooldowns, Is.EqualTo(original.Cooldowns));
        Assert.That(selected.Applied, Is.EqualTo(original.Applied));
    }

}
