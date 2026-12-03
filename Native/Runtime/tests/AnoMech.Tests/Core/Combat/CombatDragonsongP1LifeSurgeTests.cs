using System.Numerics;
using System.Text.Json;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Tests.Core.Combat;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    private CombatJobModelBridge P1LifeSurgeModel(ObserveTransport observed)
    {
        var metadataModel = bridges.FirstOrDefault(b => b.Snapshot.GetProperty("job").GetString() == "DRG")
            ?? PlayerPolicyModel("DRG", observed);
        Assert.That(transport.TryBind(game.Player!, out var source), Is.True);
        var attributes = CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request(22));
        var stats = attributes.HitAttributes;
        var id = "p1-life-surge-" + Guid.NewGuid().ToString("N");
        CombatJobActionMetadata? Metadata(uint action)
        {
            if (P1Metadata(metadataModel, action) is not { } known) return null;
            var row = playerPolicySheets!.GetExcelSheet<Lumina.Excel.Sheets.Action>()!.GetRow(action);
            return known with { AttackType = row.AttackType.RowId is >= 1 and <= 6 ? (byte)row.AttackType.RowId : (byte)1 };
        }
        var model = new CombatJobModelBridge(engine.Dispatch, observed, Metadata, results.Add,
            id, "DRG", source!, attributes.Numeric, DirectFormula.PhysicalDamage,
            new { criticalHit = stats.CriticalHit, directHit = stats.DirectHit, determination = stats.Determination,
                skillSpeed = stats.SkillSpeed, spellSpeed = stats.SpellSpeed, procMode = "Never" },
            CombatJobNativeData.LoadEmbedded(), localPlayer: true,
            hitSettlement: new(CombatHitSettlement.Level90, stats, () => new(.999m, .999m, 1),
                CnPotencyProfileId: "cn-2026.10.06-potencies90-v1"), sourceRevision: () => engine.SessionRevision(id));
        model.SetFriendlyParty([source!]);
        bridges.Add(model);
        return model;
    }

    private string P1LifeInput(CombatJobModelBridge model, string key, ushort sequence, CombatActorToken? on = null,
        bool complete = true)
    {
        var action = model.Actions().Single(a => a.Key == key);
        Assert.That(action.Ready && action.ComboReady, Is.True, action.Availability.GetRawText());
        Assert.That(transport.TryBind(game.Player!, out var self), Is.True);
        var healing = action.Kind == "ability" && action.DamagePotency == 0;
        var origin = "life-source-" + sequence;
        Assert.That(model.Press(key, origin, [healing ? self! : on ?? target], healing, true, [self!], sequence), Is.True);
        if (complete) Assert.That(model.CompleteInput(origin), Is.True);
        return origin;
    }

    private void PrepareP1LifeNext(CombatJobModelBridge model, string next, bool lance = false)
    {
        ushort request = 1;
        if (lance) { P1LifeInput(model, "LANCE_CHARGE", request++); model.Advance(.8, false); }
        var chain = next switch
        {
            "HEAVENS_THRUST" => new[] { "TRUE_THRUST", "VORPAL_THRUST" },
            "DRAKESBANE" => ["TRUE_THRUST", "DISEMBOWEL", "CHAOTIC_SPRING", "WHEELING_THRUST"],
            "CHAOTIC_SPRING" => ["TRUE_THRUST", "DISEMBOWEL"],
            _ => throw new ArgumentOutOfRangeException(nameof(next)),
        };
        for (var i = 0; i < chain.Length; i++)
        {
            P1LifeInput(model, chain[i], request++);
            model.Advance(i == chain.Length - 1 ? .8 : P1OriginalGcdRemaining(model) + .001, false);
        }
    }

    private bool P1LifeFutureGeometry(CombatJobModelBridge model, CombatJobModelAction action, CombatActorToken on)
    {
        var recipient = game.World.Children.OfType<SimEnemy>().FirstOrDefault(e => e.EntityId == on.EntityId);
        return recipient != null && recipient.IsAlive() && recipient.Targetable && recipient.Health > recipient.HealthFloor &&
            transport.TryRead(on, out var actor, out _) && actor is { Alive: true, Targetable: true, Health: > 0 } &&
            CombatDragonsongP1Offense.CanSubmit(action, P1Metadata(model, action.ActionId), game.Player!.Position,
                game.Player.HitboxRadius, recipient.Position, recipient.HitboxRadius, false);
    }

    private CombatJobModelAction? P1LifeChoice(CombatJobModelBridge model, CombatActorToken? on = null,
        bool provideFuture = true, bool futureAllowed = true, bool emulateNativeGcdStatus = false,
        Func<CombatJobModelAction, bool>? held = null)
    {
        var current = on ?? target;
        bool Geometry(CombatJobModelAction a) => a.Kind == "ability" && a.DamagePotency == 0 || P1LifeFutureGeometry(model, a, current);
        return CombatDragonsongP1Offense.Select(CombatDragonsongP1Offense.Profile90, model, current,
            id => P1Metadata(model, id), a => Geometry(a) && (!emulateNativeGcdStatus || a.Kind == "ability" || a.Ready),
            held, futureGcdAdmission: provideFuture ? a => futureAllowed && P1LifeFutureGeometry(model, a, current) : null);
    }
    private static JsonElement P1LifeResource(CombatJobModelBridge model)
        => model.Snapshot.GetProperty("resources").EnumerateArray().Single(r => r.GetProperty("key").GetString() == "LIFE_SURGE");
    private static JsonElement P1LifeCooldown(CombatJobModelBridge model)
        => model.Snapshot.GetProperty("cooldowns").EnumerateArray().Single(r => r.GetProperty("key").GetString() == "cd_LIFE_SURGE");

    [TestCase("HEAVENS_THRUST", 25771u, .71)] [TestCase("DRAKESBANE", 36952u, 1.0)]
    public void P1LifeSurgeUsesActualOriginalGrantAndNextWeaponCriticalWithoutChangingPotency(string next, uint actionId, double delay)
    {
        CombatResolutionResult Run(bool useSurge)
        {
            var emitted = new ObserveTransport(transport);
            var model = P1LifeSurgeModel(emitted);
            PrepareP1LifeNext(model, next);
            var snapshot = model.Snapshot.GetRawText();
            var choice = P1LifeChoice(model, emulateNativeGcdStatus: true);
            Assert.That(choice?.Key, Is.EqualTo("LIFE_SURGE"));
            Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(snapshot));
            Assert.That(P1LifeCooldown(model).GetProperty("maxStacks").GetInt32(), Is.EqualTo(2));
            if (useSurge)
            {
                var origin = P1LifeInput(model, choice!.Key, 400);
                var resource = P1LifeResource(model);
                Assert.That(resource.GetProperty("value").GetInt32(), Is.EqualTo(1));
                Assert.That(resource.GetProperty("remaining").GetDouble(), Is.EqualTo(5.52).Within(.00001));
                Assert.That(resource.GetProperty("grant").GetProperty("sequence").GetString(), Is.EqualTo(origin));
                Assert.That(resource.GetProperty("grant").GetProperty("actionId").GetUInt32(), Is.EqualTo(83));
                Assert.That(model.HasConfirmedPlannedInput(origin), Is.True);
                Assert.That(P1LifeCooldown(model).GetProperty("stacks").GetInt32(), Is.EqualTo(1));
                Assert.That(P1LifeCooldown(model).GetProperty("nextStack").GetDouble(), Is.EqualTo(40).Within(.00001));
                Assert.That(P1OriginalInputLock(model), Is.EqualTo(.7).Within(.00001));
            }
            model.Advance(P1OriginalGcdRemaining(model) + .001, false);
            Assert.That(P1LifeChoice(model)?.Key, Is.EqualTo(next));
            var before = results.Count;
            var at = model.Snapshot.GetProperty("time").GetDouble();
            P1LifeInput(model, next, 401);
            Assert.That(model.Resource("LIFE_SURGE"), Is.Zero, "Only the original weaponskill confirmation consumes the buff.");
            model.Advance(delay + .01, false);
            var receipt = results.Skip(before).Single(r => r.ActionId == actionId && r.FormulaRevision == CombatHitSettlement.Revision);
            Assert.That(receipt.CalculationSteps!["applicationTime"], Is.EqualTo((decimal)(at + delay)).Within(.00001m));
            Assert.That(receipt.CalculationSteps["critical"], Is.EqualTo(useSurge ? 1 : 0));
            var effect = emitted.Emitted.Single(e => e.SourceSequence == 401).Targets!.Single().Effects!.Single(e => e.Type == 3);
            Assert.That(effect.Param0 & 0x20, Is.EqualTo(useSurge ? 0x20 : 0));
            Assert.That(receipt.AppliedDelta, Is.GreaterThan(0));
            Assert.That(receipt.HealthBefore - receipt.HealthAfter, Is.EqualTo(receipt.AppliedDelta));
            return receipt;
        }
        var ordinary = Run(false);
        var surged = Run(true);
        Assert.That(surged.CalculationSteps!["effectivePotency"], Is.EqualTo(ordinary.CalculationSteps!["effectivePotency"]));
        Assert.That(surged.CalculationSteps["criticalRateConversion"], Is.EqualTo(ordinary.CalculationSteps["criticalRateConversion"]));
        Assert.That(surged.NominalAmount, Is.GreaterThan(ordinary.NominalAmount));
    }

    [TestCase("HEAVENS_THRUST")][TestCase("DRAKESBANE")]
    public void P1LifeSurgeNeverPreemptsAnAlreadyReadyOriginalGcd(string next)
    {
        var model = P1LifeSurgeModel(new ObserveTransport(transport));
        PrepareP1LifeNext(model, next);
        model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        var before = model.Snapshot.GetRawText();
        Assert.That(P1LifeChoice(model)?.Key, Is.EqualTo(next));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
        Assert.That(P1LifeCooldown(model).GetProperty("stacks").GetInt32(), Is.EqualTo(2));
    }

    [TestCase(.74, false)][TestCase(.76, true)]
    public void P1LifeSurgeRequiresItsEntireOriginalLockBeforeTheGcd(double remaining, bool expected)
    {
        var model = P1LifeSurgeModel(new ObserveTransport(transport));
        PrepareP1LifeNext(model, "HEAVENS_THRUST");
        model.Advance(P1OriginalGcdRemaining(model) - remaining, false);
        var before = model.Snapshot.GetRawText();
        Assert.That(P1LifeChoice(model, held: a => a.Kind == "ability" && a.Key != "LIFE_SURGE")?.Key,
            Is.EqualTo(expected ? "LIFE_SURGE" : null));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
    }

    [TestCase("missing-delegate")][TestCase("future-rejected")][TestCase("range")]
    [TestCase("dead")][TestCase("untargetable")][TestCase("actual-hp-floor")]
    [TestCase("held-surge")][TestCase("held-next")][TestCase("wrong-combo")]
    public void P1LifeSurgeRequiresCurrentTargetAndOriginalFutureCombo(string reason)
    {
        var model = P1LifeSurgeModel(new ObserveTransport(transport));
        PrepareP1LifeNext(model, reason == "wrong-combo" ? "CHAOTIC_SPRING" : "HEAVENS_THRUST");
        if (reason == "range") enemy.SetPosition(game.Player!.Position + new Vector3(50, 0, 0));
        if (reason == "dead") { enemy.Defeat(); Assert.That(enemy.Dead, Is.True); }
        if (reason == "untargetable") enemy.SetTargetable(false);
        if (reason == "actual-hp-floor") enemy.HealthFloor = enemy.Health;
        var before = model.Snapshot.GetRawText();
        bool Held(CombatJobModelAction a) => reason == "held-surge" && a.Key == "LIFE_SURGE" || reason == "held-next" && a.Key == "HEAVENS_THRUST";
        var choice = P1LifeChoice(model, provideFuture: reason != "missing-delegate", futureAllowed: reason != "future-rejected", held: Held);
        Assert.That(choice?.Key, Is.Not.EqualTo("LIFE_SURGE"));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
        Assert.That(model.Resource("LIFE_SURGE"), Is.Zero);
    }

    [TestCase(2, true)][TestCase(6, false)]
    public void P1DelayedWeaponUsesOnlyTheStillLivingOriginalLifeSurge(double delay, bool active)
    {
        var observed = new ObserveTransport(transport);
        var model = P1LifeSurgeModel(observed);
        PrepareP1LifeNext(model, "HEAVENS_THRUST");
        P1LifeInput(model, P1LifeChoice(model)!.Key, 410);
        model.Advance(P1OriginalGcdRemaining(model) + delay, false);
        Assert.That(model.Resource("LIFE_SURGE"), Is.EqualTo(active ? 1 : 0));
        Assert.That(P1LifeChoice(model)?.Key, Is.EqualTo("HEAVENS_THRUST"));
        var first = results.Count;
        P1LifeInput(model, "HEAVENS_THRUST", 411);
        model.Advance(.72, false);
        Assert.That(results.Skip(first).Single(r => r.ActionId == 25771).CalculationSteps!["critical"], Is.EqualTo(active ? 1 : 0));
        Assert.That(model.Resource("LIFE_SURGE"), Is.Zero);
    }

    [Test]
    public void P1UnsubmittedLifeSurgeCanBeAbandonedAndReevaluatedWithoutSpendingAnything()
    {
        var observed = new ObserveTransport(transport);
        var model = P1LifeSurgeModel(observed);
        PrepareP1LifeNext(model, "HEAVENS_THRUST");
        var before = model.Snapshot.GetRawText();
        Assert.That(P1LifeChoice(model)?.Key, Is.EqualTo("LIFE_SURGE"));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
        model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        Assert.That(P1LifeChoice(model)?.Key, Is.EqualTo("HEAVENS_THRUST"));
        Assert.That(P1LifeCooldown(model).GetProperty("stacks").GetInt32(), Is.EqualTo(2));
        Assert.That(model.Resource("LIFE_SURGE"), Is.Zero);
        Assert.That(observed.Emitted.Any(e => e.ActionId == 83), Is.False);
    }

    [Test]
    public void P1LifeSurgeLateCancellationCannotRefundOrReplayAnOriginalInstantInput()
    {
        var observed = new ObserveTransport(transport);
        var model = P1LifeSurgeModel(observed);
        PrepareP1LifeNext(model, "HEAVENS_THRUST");
        var origin = P1LifeInput(model, P1LifeChoice(model)!.Key, 420, complete: false);
        Assert.That(model.CancelInput(origin), Is.True);
        Assert.That(model.CompleteInput(origin), Is.True);
        Assert.That(model.HasConfirmedPlannedInput(origin), Is.True, "The original instant was already source-confirmed; cancellation cannot invent an unspent state.");
        Assert.That(model.Resource("LIFE_SURGE"), Is.EqualTo(1));
        Assert.That(P1LifeCooldown(model).GetProperty("stacks").GetInt32(), Is.EqualTo(1));
        Assert.That(observed.Emitted.Count(e => e.ActionId == 83 && e.SourceSequence == 420), Is.EqualTo(1));
    }

    [Test]
    public void P1LifeSurgeLastChargeWaitsForAnActualBuffWindowAndRespectsOriginalCooldown()
    {
        var model = P1LifeSurgeModel(new ObserveTransport(transport));
        PrepareP1LifeNext(model, "HEAVENS_THRUST");
        P1LifeInput(model, "LIFE_SURGE", 430);
        model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        P1LifeInput(model, "HEAVENS_THRUST", 431);
        model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        P1LifeInput(model, "FANG_AND_CLAW", 432);
        model.Advance(.8, false);
        Assert.That(P1LifeCooldown(model).GetProperty("stacks").GetInt32(), Is.EqualTo(1));
        Assert.That(P1LifeChoice(model)?.Key, Is.Not.EqualTo("LIFE_SURGE"));
        P1LifeInput(model, "LANCE_CHARGE", 433);
        model.Advance(.75, false);
        Assert.That(P1LifeChoice(model)?.Key, Is.EqualTo("LIFE_SURGE"));
        P1LifeInput(model, "LIFE_SURGE", 434);
        Assert.That(P1LifeCooldown(model).GetProperty("stacks").GetInt32(), Is.Zero);
        Assert.That(model.Actions(83).Single(a => a.Key == "LIFE_SURGE").Ready, Is.False);
        model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        P1LifeInput(model, "DRAKESBANE", 435);
        Assert.That(model.Resource("LIFE_SURGE"), Is.Zero);
        model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        P1LifeInput(model, "RAIDEN_THRUST", 436);
        model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        P1LifeInput(model, "VORPAL_THRUST", 437);
        model.Advance(.8, false);
        Assert.That(P1LifeCooldown(model).GetProperty("stacks").GetInt32(), Is.Zero);
        Assert.That(P1LifeChoice(model)?.Key, Is.Not.EqualTo("LIFE_SURGE"));
    }

    [Test]
    public void P1LifeSurgeFollowsTheActualNextWeaponAfterALegalTargetChange()
    {
        var observed = new ObserveTransport(transport);
        var model = P1LifeSurgeModel(observed);
        PrepareP1LifeNext(model, "HEAVENS_THRUST");
        P1LifeInput(model, P1LifeChoice(model)!.Key, 440);
        var second = game.World.SpawnEnemy(enemy.SpawnConfig)!;
        fake.Frame(.01f, game.World.Tick);
        second.SetPosition(game.Player!.Position);
        Assert.That(transport.TryBind(second, out var other), Is.True);
        model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        var hp = second.Health;
        Assert.That(P1LifeChoice(model, other)?.Key, Is.EqualTo("HEAVENS_THRUST"));
        var first = results.Count;
        P1LifeInput(model, "HEAVENS_THRUST", 441, other);
        model.Advance(.72, false);
        var hit = results.Skip(first).Single(r => r.ActionId == 25771);
        Assert.That(hit.TargetEntityId, Is.EqualTo(second.EntityId));
        Assert.That(hit.CalculationSteps!["critical"], Is.EqualTo(1));
        Assert.That(second.Health, Is.LessThan(hp));
        Assert.That(model.Resource("DRG_HEAVENS_COMBO_TRACKER"), Is.EqualTo(3));
        Assert.That(model.Resource("LIFE_SURGE"), Is.Zero);
    }

    [Test]
    public void P1LifeSurgeNeverOverwritesAnExistingOriginalGrant()
    {
        var model = P1LifeSurgeModel(new ObserveTransport(transport));
        PrepareP1LifeNext(model, "HEAVENS_THRUST");
        P1LifeInput(model, P1LifeChoice(model)!.Key, 450);
        model.Advance(.71, false);
        var before = model.Snapshot.GetRawText();
        Assert.That(model.Resource("LIFE_SURGE"), Is.EqualTo(1));
        Assert.That(P1LifeChoice(model)?.Key, Is.Not.EqualTo("LIFE_SURGE"));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
        Assert.That(P1LifeCooldown(model).GetProperty("stacks").GetInt32(), Is.EqualTo(1));
    }

    [Test]
    public void P1SustainedOriginalLifeSurgeInputsConsumeOnTheirChosenWeaponWithoutAddingGcdLag()
    {
        List<P1RotationInput> Run(bool useSurge)
        {
            var observed = new ObserveTransport(transport);
            var model = P1LifeSurgeModel(observed);
            var inputs = new List<P1RotationInput>();
            var consumers = new List<string>();
            var confirmed = new List<string>();
            ushort sequence = 500;
            double nextGcdAt = 0;
            while (model.Snapshot.GetProperty("time").GetDouble() < 85)
            {
                var now = model.Snapshot.GetProperty("time").GetDouble();
                var remaining = P1OriginalGcdRemaining(model);
                var action = P1LifeChoice(model, provideFuture: useSurge);
                if (action != null)
                {
                    inputs.Add(new(now, action.Key, action.ActionId, action.Kind, remaining, sequence));
                    var consumes = action.Kind != "ability" && model.Resource("LIFE_SURGE") > 0;
                    if (action.Kind != "ability")
                        Assert.That(now, Is.InRange(nextGcdAt - .00001, nextGcdAt + .05001));
                    if (action.Key == "LIFE_SURGE")
                    {
                        Assert.That(remaining, Is.GreaterThanOrEqualTo(.75));
                        Assert.That(P1LifeCooldown(model).GetProperty("stacks").GetInt32(), Is.GreaterThan(0));
                    }
                    var origin = P1LifeInput(model, action.Key, sequence++);
                    if (action.Key == "LIFE_SURGE") confirmed.Add(origin);
                    if (consumes)
                    {
                        Assert.That(action.Key, Is.EqualTo("HEAVENS_THRUST").Or.EqualTo("DRAKESBANE"));
                        Assert.That(model.Resource("LIFE_SURGE"), Is.Zero);
                        consumers.Add(action.Key);
                    }
                    if (action.Kind != "ability") nextGcdAt = now + P1OriginalGcdRemaining(model);
                }
                model.Advance(.05, false);
            }
            model.Advance(2, false);
            Assert.That(model.Faulted, Is.False, model.Failure);
            var gcds = inputs.Where(i => i.Kind != "ability").ToArray();
            Assert.That(gcds.Count(i => i.Key == "CHAOTIC_SPRING"), Is.GreaterThanOrEqualTo(2));
            Assert.That(gcds.Count(i => i.Key == "HEAVENS_THRUST"), Is.GreaterThanOrEqualTo(2));
            Assert.That(gcds.Count(i => i.Key == "DRAKESBANE"), Is.GreaterThanOrEqualTo(4));
            if (useSurge)
            {
                Assert.That(consumers.Count, Is.GreaterThanOrEqualTo(2));
                Assert.That(confirmed, Has.Count.EqualTo(consumers.Count));
                Assert.That(confirmed.All(model.HasConfirmedPlannedInput), Is.True);
            }
            else Assert.That(consumers, Is.Empty);
            TestContext.Out.WriteLine(JsonSerializer.Serialize(new { LifeSurgeEnabled = useSurge, Inputs = inputs, Consumers = consumers }));
            return inputs;
        }
        var ordinary = Run(false).Where(i => i.Kind != "ability").ToArray();
        var surged = Run(true).Where(i => i.Kind != "ability").ToArray();
        Assert.That(surged.Select(i => i.Key), Is.EqualTo(ordinary.Select(i => i.Key)));
        Assert.That(surged.Select(i => i.At), Is.EqualTo(ordinary.Select(i => i.At)).Within(.00001));
    }

    [Test]
    public void P1LifeSurgeRejectedNativeReceiptDoesNotBecomeAConfirmedSupportInput()
    {
        var observed = new ObserveTransport(transport);
        var model = P1LifeSurgeModel(observed);
        PrepareP1LifeNext(model, "HEAVENS_THRUST");
        observed.FailConfirm = true;
        var origin = P1LifeInput(model, P1LifeChoice(model)!.Key, 460, complete: false);
        Assert.That(model.Resource("LIFE_SURGE"), Is.EqualTo(1), "Original source input is separate from native confirmation.");
        Assert.That(model.HasConfirmedPlannedInput(origin), Is.False);
        Assert.That(model.CompleteInput(origin), Is.False);
        Assert.That(model.Faulted, Is.True);
        Assert.That(model.HasConfirmedPlannedInput(origin), Is.False);
        Assert.That(P1LifeCooldown(model).GetProperty("stacks").GetInt32(), Is.EqualTo(1));
        Assert.That(observed.Emitted.Count(e => e.ActionId == 83 && e.SourceSequence == 460), Is.EqualTo(1));
    }
}
