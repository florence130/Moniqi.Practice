using System.Text.Json;
using System.Numerics;
using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    private sealed record P1RotationInput(double At, string Key, uint Action, string Kind, double GcdRemaining, ushort Sequence);
    private static double P1OriginalGcdRemaining(CombatJobModelBridge model)
    {
        var cd = model.Snapshot.GetProperty("cooldowns").EnumerateArray().Single(c => c.GetProperty("key").GetString() == "cd_GCD");
        return cd.GetProperty("stacks").GetInt32() > 0 ? 0 : cd.GetProperty("nextStack").GetDouble();
    }
    private static double P1OriginalInputLock(CombatJobModelBridge model)
        => model.Actions(3).Single(a => a.Key == "SPRINT").Availability.GetProperty("timeTillAvailable").GetDouble();

    // P1 keeps the pinned original 1.5 s Stardiver lock; P2-P7's late weave starts it with 0.95 s left (the bots decide
    // ~0.9 s after a GCD, so 1.5 s was never left). Other abilities and jobs are unchanged.
    [TestCase(1.6, true, true)][TestCase(1.4, false, true)][TestCase(1.0, false, true)]
    [TestCase(.94, false, false)][TestCase(.5, false, false)]
    public void StardiverFitsItsLockOnlyWhenTheLateWeaveIsAskedFor(double remaining, bool p1Fits, bool lateFits)
    {
        Assert.That(CombatDragonsongP1Offense.OriginalAbilityFits("DRG", "STARDIVER", remaining), Is.EqualTo(p1Fits));
        Assert.That(CombatDragonsongP1Offense.OriginalAbilityFits("DRG", "STARDIVER", remaining, lateStardiver: true), Is.EqualTo(lateFits));
        Assert.That(CombatDragonsongP1Offense.OriginalAbilityFits("DRG", "HIGH_JUMP", .9, lateStardiver: true), Is.True);
        Assert.That(CombatDragonsongP1Offense.OriginalAbilityFits("WAR", "ONSLAUGHT", .8, lateStardiver: true), Is.False);
    }

    [TestCase("WAR", "HEAVY_SWING")][TestCase("PLD", "FAST_BLADE")]
    [TestCase("WHM", "AFFLATUS_MISERY")][TestCase("SCH", "BIOLYSIS")]
    [TestCase("DRG", "TRUE_THRUST")][TestCase("BRD", "CAUSTIC_BITE")]
    public void P1ReadyOriginalOffensiveGcdPrecedesTheAbilityOpener(string job, string expected)
    {
        var model = PlayerPolicyModel(job, new ObserveTransport(transport));
        var before = model.Snapshot.GetRawText();
        var old = CombatJobActionPolicy.Select(job, model, target, model.NativeMetadata, shortCircuitAdmission: true);
        var chosen = P1Action(model, 2);
        if (job == "WHM") Assert.That(model.Resource("BLOOD_LILY"), Is.EqualTo(3), "The pinned source default starts with three blood lilies.");
        Assert.That(old?.Kind, Is.EqualTo("ability"));
        Assert.That(chosen?.Key, Is.EqualTo(expected));
        Assert.That(chosen!.Kind, Is.Not.EqualTo("ability"));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
        AcceptPlayerPolicyAction(model, chosen, 1);
        if (job == "WHM") Assert.That(model.Resource("BLOOD_LILY"), Is.Zero);
        Assert.That(P1OriginalGcdRemaining(model), Is.GreaterThan(1));
        Assert.That(P1Action(model, 2), Is.Null, "Original input lock still prevents a same-tick weave.");
    }

    [TestCase("LANCE_CHARGE", .7)][TestCase("HIGH_JUMP", .8)]
    [TestCase("DRAGONFIRE_DIVE", .8)][TestCase("STARDIVER", 1.5)]
    public void P1DragoonWeaveRequiresTheEntireOriginalLockBeforeTheNextGcd(string key, double originalLock)
    {
        var observed = new ObserveTransport(transport);
        var model = PlayerPolicyModel("DRG", observed);
        ushort sequence = 1;
        if (key == "STARDIVER")
        {
            AcceptPlayerPolicyAction(model, model.Actions().Single(a => a.Key == "GEIRSKOGUL"), sequence++);
            model.Advance(1, false);
        }
        AcceptPlayerPolicyAction(model, model.Actions().Single(a => a.Key == "TRUE_THRUST"), sequence++);
        model.Advance(.75, false);
        var remaining = P1OriginalGcdRemaining(model);
        Assert.That(remaining, Is.GreaterThan(originalLock + .05));
        bool Held(CombatJobModelAction a) => a.Kind == "ability" && a.Key != key;
        var selected = P1Action(model, 2, held: Held);
        Assert.That(selected?.Key, Is.EqualTo(key));
        AcceptPlayerPolicyAction(model, selected!, sequence++);
        Assert.That(P1OriginalInputLock(model), Is.EqualTo(originalLock).Within(.00001),
            "The independent original unused Sprint admission exposes the real lock after actual source input.");
        model.Advance(remaining + .01, false);
        Assert.That(P1Action(model, 2, held: a => a.Kind == "ability")!.Kind, Is.Not.EqualTo("ability"));
        Assert.That(observed.Emitted.Count(e => e.ActionId == selected!.ActionId), Is.EqualTo(1));
        Assert.That(model.Faulted, Is.False, model.Failure);
    }

    [TestCase("LANCE_CHARGE", .7)][TestCase("HIGH_JUMP", .8)]
    [TestCase("DRAGONFIRE_DIVE", .8)][TestCase("STARDIVER", 1.5)]
    public void P1DragoonDoesNotStartAnOriginalLockThatCrossesTheNextGcd(string key, double originalLock)
    {
        var model = PlayerPolicyModel("DRG", new ObserveTransport(transport));
        ushort sequence = 1;
        if (key == "STARDIVER")
        {
            AcceptPlayerPolicyAction(model, model.Actions().Single(a => a.Key == "GEIRSKOGUL"), sequence++);
            model.Advance(1, false);
        }
        AcceptPlayerPolicyAction(model, model.Actions().Single(a => a.Key == "TRUE_THRUST"), sequence++);
        var recast = P1OriginalGcdRemaining(model);
        model.Advance(recast - originalLock + .02, false);
        Assert.That(P1OriginalGcdRemaining(model), Is.LessThan(originalLock));
        Assert.That(model.Actions().Single(a => a.Key == key).Ready, Is.True);
        var state = model.Snapshot.GetRawText();
        Assert.That(P1Action(model, 2, held: a => a.Kind == "ability" && a.Key != key), Is.Null);
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(state));
        model.Advance(originalLock, false);
        var next = P1Action(model, 2, held: a => a.Kind == "ability" && a.Key != key);
        Assert.That(next?.Key, Is.EqualTo("DISEMBOWEL"));
    }

    [Test]
    public void P1DragoonSustainedOriginalInputsCompleteBothBranchesWithoutAddedGcdLag()
    {
        var observed = new ObserveTransport(transport);
        var model = PlayerPolicyModel("DRG", observed);
        var inputs = new List<P1RotationInput>();
        var gcds = new List<string>();
        ushort sequence = 1;
        double nextGcdAt = 0;
        var hp = enemy.Health;
        while (model.Snapshot.GetProperty("time").GetDouble() < 65)
        {
            var now = model.Snapshot.GetProperty("time").GetDouble();
            var remaining = P1OriginalGcdRemaining(model);
            var action = P1Action(model, 2);
            if (action != null)
            {
                inputs.Add(new(now, action.Key, action.ActionId, action.Kind, remaining, sequence));
                if (action.Kind != "ability")
                {
                    Assert.That(now, Is.InRange(nextGcdAt - .00001, nextGcdAt + .05001),
                        "An ability's source lock must not add offensive GCD drift.");
                    gcds.Add(action.Key);
                }
                AcceptPlayerPolicyAction(model, action, sequence++);
                if (action.Kind != "ability") nextGcdAt = now + P1OriginalGcdRemaining(model);
            }
            model.Advance(.05, false);
        }
        model.Advance(2, false);
        Assert.That(gcds.Take(10), Is.EqualTo(new[] { "TRUE_THRUST", "DISEMBOWEL", "CHAOTIC_SPRING", "WHEELING_THRUST", "DRAKESBANE",
            "RAIDEN_THRUST", "VORPAL_THRUST", "HEAVENS_THRUST", "FANG_AND_CLAW", "DRAKESBANE" }));
        Assert.That(gcds.Count, Is.GreaterThanOrEqualTo(26));
        Assert.That(gcds.Count(k => k == "HEAVENS_THRUST"), Is.GreaterThanOrEqualTo(2));
        Assert.That(gcds.Count(k => k == "CHAOTIC_SPRING"), Is.GreaterThanOrEqualTo(2));
        foreach (var id in new uint[] { 25772, 25771, 3554 })
            Assert.That(observed.Emitted.Any(e => e.ActionId == id && e.SourceSequence != 0), Is.True, id.ToString());
        Assert.That(inputs.Any(i => i.Key == "STARDIVER"), Is.True);
        Assert.That(enemy.Health, Is.LessThan(hp));
        Assert.That(results.Where(r => r.ActionId == 25771).Any(r => r.State == "applied" && r.AppliedDelta > 0), Is.True);
        Assert.That(model.Faulted, Is.False, model.Failure);
        TestContext.Out.WriteLine(JsonSerializer.Serialize(new { Inputs = inputs, ActualEnemyHpLost = hp - enemy.Health }));
    }

    [Test]
    public void P1DragoonEnteredChaosBranchFinishesAgainstAnAlreadyDottedTarget()
    {
        var model = PlayerPolicyModel("DRG", new ObserveTransport(transport));
        ushort sequence = 1;
        foreach (var key in new[] { "TRUE_THRUST", "DISEMBOWEL", "CHAOTIC_SPRING", "WHEELING_THRUST", "DRAKESBANE", "RAIDEN_THRUST", "DISEMBOWEL" })
        {
            var action = model.Actions().Single(a => a.Key == key);
            Assert.That(action.Ready && action.ComboReady, Is.True, key);
            AcceptPlayerPolicyAction(model, action, sequence++);
            model.Advance(2.5, false);
        }
        Assert.That(model.Resource("DRG_CHAOS_COMBO_TRACKER"), Is.EqualTo(2));
        Assert.That(model.HostileEffectRemaining("CHAOTIC_SPRING_DOT", target), Is.GreaterThan(3));
        Assert.That(PlayerPolicyAction(model, a => a.Kind == "ability")?.Key, Is.EqualTo("TRUE_THRUST"), "Retain evidence of the old filter's branch reset.");
        var chosen = P1Action(model, 2, held: a => a.Kind == "ability");
        Assert.That(chosen?.Key, Is.EqualTo("CHAOTIC_SPRING"));
        AcceptPlayerPolicyAction(model, chosen!, sequence++);
        Assert.That(model.Resource("DRG_CHAOS_COMBO_TRACKER"), Is.EqualTo(3));
    }

    [Test]
    public void WhiteMageCarriesAReadyMiseryThroughSacrificeAndStillCastsGlare()
    {
        var model = PlayerPolicyModel("WHM", new ObserveTransport(transport));
        ushort sequence = 1;
        for (var i = 0; i < 3; i++)
        {
            var spell = P1Action(model, 2, held: a => a.Kind == "ability" || AnoMech.Control.ClientCombatRuntime.SavesGaugeForThordan(a.Key));
            Assert.That(spell?.Key, Is.EqualTo(i == 0 ? "DIA" : "GLARE_III"));
            AcceptPlayerPolicyAction(model, spell!, sequence++);
            model.Advance(2.5, false);
        }
        Assert.That(model.Resource("BLOOD_LILY"), Is.EqualTo(3));
        Assert.That(P1Action(model, 2, held: a => a.Kind == "ability")?.Key, Is.EqualTo("AFFLATUS_MISERY"));
    }

    [TestCase("P2", 8f, true, "VORPAL_THRUST")]
    [TestCase("P2", 18f, true, "DISEMBOWEL")]
    [TestCase("P2", 8f, false, "DISEMBOWEL")]
    [TestCase("P1", 8f, true, "DISEMBOWEL")]
    public void DragoonBranchFitsThordanTargetableWindow(string phase, float left, bool buff, string expected)
    {
        var model = PlayerPolicyModel("DRG", new ObserveTransport(transport));
        ushort sequence = 1;
        foreach (var key in buff ? new[] { "TRUE_THRUST", "DISEMBOWEL", "TRUE_THRUST" } : new[] { "TRUE_THRUST" })
        {
            AcceptPlayerPolicyAction(model, model.Actions().Single(a => a.Key == key), sequence++);
            model.Advance(2.5, false);
        }
        model.BossModWindow = new(Phase: phase, DowntimeIn: left);
        var branch = P1Action(model, 2, held: action => action.Kind == "ability");
        Assert.That(branch?.Key, Is.EqualTo(expected));
        AcceptPlayerPolicyAction(model, branch!, sequence++);
        model.Advance(2.5, false);
        Assert.That(P1Action(model, 2, held: action => action.Kind == "ability")?.Key,
            Is.EqualTo(expected == "VORPAL_THRUST" ? "HEAVENS_THRUST" : "CHAOTIC_SPRING"));
    }

    // Game run 2026-11-14 15:20: the client refused Drakesbane after a weave, DragoonGcd returned null and the
    // fallback pressed Piercing Talon, which keeps the combo, so the player AI repeated Talon in melee range.
    [Test]
    public void RefusedDrakesbaneRestartsTheComboInsteadOfPiercingTalon()
    {
        var model = PlayerPolicyModel("DRG", new ObserveTransport(transport));
        ushort sequence = 1;
        foreach (var key in new[] { "TRUE_THRUST", "DISEMBOWEL", "CHAOTIC_SPRING", "WHEELING_THRUST" })
        {
            AcceptPlayerPolicyAction(model, model.Actions().Single(a => a.Key == key), sequence++);
            model.Advance(2.5, false);
        }
        Assert.That(model.Resource("DRG_CHAOS_COMBO_TRACKER"), Is.EqualTo(4));
        Assert.That(P1Action(model, 2, held: a => a.Kind == "ability")?.Key, Is.EqualTo("DRAKESBANE"));
        var chosen = P1Action(model, 2, held: a => a.Kind == "ability" || a.Key == "DRAKESBANE");
        Assert.That(chosen?.Key, Is.EqualTo("RAIDEN_THRUST").Or.EqualTo("TRUE_THRUST"));
    }

    private void SpendOriginalP1ScholarMana(CombatJobModelBridge model, ref ushort sequence)
    {
        var required = model.Actions().Where(a => a.Key is "BIOLYSIS" or "BROIL_IV")
            .Select(a => a.Availability.GetProperty("capturedManaCost").GetDecimal()).ToArray();
        Assert.That(required, Has.Length.EqualTo(2));
        Assert.That(required.Min(), Is.GreaterThan(0));
        for (var attempts = 0; model.Resource("MANA") >= required.Min() && attempts < 40; attempts++)
        {
            var actions = model.Actions();
            var spend = actions.FirstOrDefault(a => a.Key == "ADLOQUIUM" && a.Ready)
                ?? actions.FirstOrDefault(a => a.Key == "PHYSICK" && a.Ready)
                ?? actions.FirstOrDefault(a => a.Key == "BIOLYSIS" && a.Ready);
            Assert.That(spend, Is.Not.Null, JsonSerializer.Serialize(new { Snapshot = model.Snapshot,
                Rows = actions.Where(a => a.Key is "ADLOQUIUM" or "PHYSICK" or "BIOLYSIS") }));
            AcceptPlayerPolicyAction(model, spend!, sequence++);
            model.Advance(3, false);
        }
        Assert.That(model.Resource("MANA"), Is.LessThan(required.Min()), "Use captured native costs and actual original spending, not a hardcoded imported MP cost.");
        foreach (var action in model.Actions().Where(a => a.Key is "BIOLYSIS" or "BROIL_IV"))
        {
            Assert.That(action.Ready, Is.False);
            Assert.That(action.Availability.GetProperty("status").GetProperty("unavailableReasons").EnumerateArray()
                .Select(v => v.GetString()), Is.EqualTo(new[] { "not enough MP" }));
        }
    }

    [Test]
    public void P1ResourcePreparationRemainsAvailableWhenOriginalManaCannotAdmitAnyOffensiveGcd()
    {
        var model = PlayerPolicyModel("SCH", new ObserveTransport(transport));
        ushort sequence = 1;
        AcceptPlayerPolicyAction(model, model.Actions().Single(a => a.Key == "BIOLYSIS"), sequence++);
        model.Advance(3, false);
        SpendOriginalP1ScholarMana(model, ref sequence);
        Assert.That(P1OriginalGcdRemaining(model), Is.Zero);
        var before = model.Resource("MANA");
        var prepare = P1Action(model, 2);
        Assert.That(prepare?.Key, Is.EqualTo("AETHERFLOW"));
        AcceptPlayerPolicyAction(model, prepare!, sequence++);
        Assert.That(model.Resource("MANA"), Is.EqualTo(before + 2000));
        model.Advance(.75, false);
        Assert.That(P1Action(model, 2)?.Kind, Is.EqualTo("spell"));
    }

    [TestCase("NIN")][TestCase("BLM")][TestCase("DNC")][TestCase("RDM")]
    public void P1UnreviewedJobsKeepTheirOriginalPolicy(string job)
    {
        var model = PlayerPolicyModel(job, new ObserveTransport(transport));
        Assert.That(CombatDragonsongP1Offense.UsesOriginalWeavePolicy(job), Is.False);
        var before = model.Snapshot.GetRawText();
        Assert.That(P1Action(model, 2)?.Key, Is.EqualTo(PlayerPolicyAction(model)?.Key));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
    }
    [TestCase(20f, true)][TestCase(22f, true)][TestCase(22.01f, false)][TestCase(22.49f, false)]
    public void P1SelfCircleAdmissionUsesTheSameEnemyMembershipBoundary(float distance, bool expected)
    {
        var action = new CombatJobModelAction("SELF_CIRCLE", 3571, true, 0, 0, 0, default, Kind: "ability", DamagePotency: 400);
        var metadata = new CombatJobActionMetadata(3571, 0, 5, CanTargetSelf: true, CastType: 2, EffectRange: 20);
        Assert.That(CombatDragonsongP1Offense.CanSubmit(action, metadata, Vector3.Zero, .5f, new(distance, 0, 0), 2, false), Is.EqualTo(expected));
        Assert.That(CombatDragonsongP1Offense.CanSubmit(action, metadata with { Range = 3, CastType = 1 },
            Vector3.Zero, .5f, new(5.5f, 0, 0), 2, false), Is.True, "Ordinary targeted range still includes both hitboxes.");
    }

    [Test]
    public void P1AssizeOriginalTwentyYalmEffectIsAdmittedAtTenYalms()
    {
        var model = PlayerPolicyModel("WHM", new ObserveTransport(transport));
        var assize = model.Actions(3571).Single(a => a.Key == "ASSIZE");
        var metadata = P1Metadata(model, 3571)!;
        Assert.That((metadata.Range, metadata.CanTargetSelf, metadata.CastType, metadata.EffectRange), Is.EqualTo((0f, true, (byte)2, (byte)20)));
        Assert.That(assize.Ready, Is.True);
        AcceptPlayerPolicyAction(model, model.Actions(16532).Single(a => a.Key == "DIA"), 1);
        model.Advance(.8, false);
        Assert.That(P1Action(model, 10, held: a => a.Key != "ASSIZE")?.ActionId, Is.EqualTo(3571));
        var edge = metadata.EffectRange + enemy.HitboxRadius;
        Assert.That(P1Action(model, edge, held: a => a.Key != "ASSIZE")?.ActionId, Is.EqualTo(3571));
        Assert.That(P1Action(model, edge + .01f, held: a => a.Key != "ASSIZE"), Is.Null);
    }

    [Test]
    public void P1LocalOriginalUtilitySelectionRequiresRealManaBlockingOrALegalWeave()
    {
        var model = PlayerPolicyModel("SCH", new ObserveTransport(transport));
        ushort sequence = 1;
        AcceptPlayerPolicyAction(model, model.Actions(16540).Single(a => a.Key == "BIOLYSIS"), sequence++);
        model.Advance(3, false);
        SpendOriginalP1ScholarMana(model, ref sequence);
        var before = model.Snapshot.GetRawText();
        var lucid = CombatDragonsongP1Offense.SelectUtility(model, null, id => P1Metadata(model, id), _ => true, _ => true, true);
        Assert.That(lucid?.Key, Is.EqualTo("LUCID_DREAMING"));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
        Assert.That(CombatDragonsongP1Offense.SelectUtility(model, null, id => P1Metadata(model, id), _ => true, _ => false, true), Is.Null,
            "An unreachable or otherwise illegal GCD is not proof that mana alone blocks output.");
        AcceptPlayerPolicyAction(model, model.Actions(166).Single(a => a.Key == "AETHERFLOW"), sequence++);
        model.Advance(.75, false);
        Assert.That(model.Resource("MANA"), Is.GreaterThanOrEqualTo(2000));
        Assert.That(CombatDragonsongP1Offense.SelectUtility(model, null, id => P1Metadata(model, id), _ => true, _ => true, true), Is.Null,
            "Low mana is insufficient while an original offensive GCD remains usable, even if a caller did not select one.");
    }

    [TestCase(70)][TestCase(80)][TestCase(100)]
    public void P1UtilityAdmissionCannotEnterOtherOriginalLevels(int level)
    {
        var model = PlayerPolicyModel("DRG", new ObserveTransport(transport), level);
        Assert.That(CombatDragonsongP1Offense.SelectUtility(model, null, model.NativeMetadata, _ => true, _ => true, true), Is.Null);
    }

}
