using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    [TestCase(null, 2.5, true)]
    [TestCase(0d, 2.5, false)]
    [TestCase(4d, 2.5, false)]
    [TestCase(8d, 2.5, false)]
    [TestCase(11.6d, 2.5, false)]
    [TestCase(11.6d, 2.4, true)]
    [TestCase(12d, 2.5, true)]
    public void RedMageOnlyStartsFundedSwordsWithTimeForResolution(double? uptime, double spellRecast, bool expected)
        => Assert.That(CombatRedMageActionPolicy.CanFinishSwordChain(uptime, spellRecast), Is.EqualTo(expected));

    [Test]
    public void ObservedTargetUptimeUsesOnlyContiguousDamageInTheSameLife()
    {
        var samples = new CombatTargetUptime();
        var phase = new AnoMech.Core.Game.DamageEventContext(Guid.NewGuid(), 1, "training");
        samples.Observe(phase, 0, 10, 100000, 90000);
        samples.Observe(phase, 0, 12, 90000, 70000);
        Assert.That(samples.Remaining(phase, 0, 12, 70000, 0), Is.Null);
        samples.Observe(phase, 0, 14, 70000, 60000);
        Assert.That(samples.Remaining(phase, 0, 14, 60000, 10000), Is.EqualTo(5));
        Assert.That(samples.Remaining(phase, 0, 14, 65000, 0), Is.Null);
        Assert.That(samples.Remaining(phase, 1, 14, 60000, 0), Is.Null);
        Assert.That(samples.Remaining(phase with { Generation = 2 }, 0, 14, 60000, 0), Is.Null);
        Assert.That(samples.Remaining(phase, 0, 18, 60000, 0), Is.Null);
        samples.Observe(phase, 0, 15, 65000, 60000);
        Assert.That(samples.Remaining(phase, 0, 15, 60000, 0), Is.Null);
    }

    [TestCase(7520u, 37005u, (ushort)3876)]
    [TestCase(7521u, 37007u, (ushort)3878)]
    [TestCase(37004u, 25855u, (ushort)1249)]
    [TestCase(7561u, 25856u, (ushort)167)]
    public void RedMage100ProjectsEarnedStatusesAndSpendsThemOnce(uint grant, uint spender, ushort status)
    {
        var model = PlayerPolicyModel("RDM", transport, level: 100, rotationProfile: CombatRedMageActionPolicy.Level100);
        var player = game.Player!;
        bool HasGrant() => player.Proxy is AnoMech.Core.Native.Interfaces.ICombatStatusReadback readback &&
            readback.ReadCombatStatuses()?.Any(s => s.StatusId == status && s.SourceEntityId == player.EntityId) == true;
        Assert.That(transport.TryBind(player, out var source), Is.True);
        void Step(double seconds)
        {
            model.Advance(seconds, false);
            fake.Frame((float)seconds, game.World.Tick);
        }
        // Start combat so Manafication is available without adding resources by hand.
        AcceptPlayerPolicyAction(model, model.Actions(7517).Single(a => a.Ready), 40);
        Step(3);
        Assert.That(HasGrant(), Is.False);
        var granting = model.Actions(grant).Single(a => a.ActionId == grant && a.Ready);
        var self = grant != 37004;
        Assert.That(model.Press(granting.Key, "grant", [self ? source! : target], self, true, [source!], 41), Is.True);
        Step(Math.Max(1, granting.CastSeconds + .1));
        Assert.That(HasGrant(), Is.False, "An unconfirmed input cannot give a proc.");
        Assert.That(model.CompleteInput("grant"), Is.True);
        Step(3);
        Assert.That(HasGrant(), Is.True, "The character must receive the source model's grant.");
        var action = model.Actions(spender).Single(a => a.ActionId == spender && a.Ready);
        Assert.That(action.CastSeconds, Is.Zero);
        AcceptPlayerPolicyAction(model, action, 42);
        Step(3);
        Assert.That(HasGrant(), Is.False);
        Assert.That(results.Count(hit => hit.ActionId == spender && hit.TargetEntityId == target.EntityId && hit.AppliedDelta > 0), Is.EqualTo(1));
        if (spender is 37005 or 37007)
            Assert.That(model.Actions(spender).Any(a => a.ActionId == spender && a.Ready), Is.False);
        else
            Assert.That(model.Actions(spender).Single(a => a.ActionId == spender).CastSeconds, Is.Positive);
    }

    [Test]
    public void RedMageFinishesTheActualChainBeforeReservingManafication()
    {
        var model = PlayerPolicyModel("RDM", new ObserveTransport(transport), level: 100,
            rotationProfile: CombatJobActionPolicy.Level100Rotation("RDM"));
        ushort sequence = 20;
        void Use(uint id)
        {
            var action = model.Actions(id).Single(a => a.ActionId == id && a.Ready);
            if (id is >= 45960 and <= 45962)
            {
                var key = "dummy-red-sword-" + ++sequence;
                Assert.That(model.Press(action.Key, key, [target], false, true, nativeSequence: sequence, redMageSwordId: id), Is.True);
                Assert.That(model.CompleteInput(key), Is.True);
            }
            else AcceptPlayerPolicyAction(model, action, ++sequence);
            if (CombatRedMageActionPolicy.IsAttackGcd(id))
                Assert.That(CombatRedMageActionPolicy.AttackButtons(model, 16528), Is.Empty,
                    "A cooling global recast cannot admit another attack GCD.");
            if (id is 45960 or 45961)
            {
                Assert.That(action.RecastSeconds, Is.EqualTo(1.5f));
                Assert.That(CombatJobActionPolicy.FitsBeforeAssignment(action, 1.55, true), Is.True);
                Assert.That(CombatJobActionPolicy.FitsBeforeAssignment(action, 1.40, true), Is.False);
                var recovery = CombatJobActionPolicy.GcdRemaining(model);
                Assert.That(recovery, Is.InRange(1.47, 1.54));
                model.Advance(recovery - .04, false);
                Assert.That(CombatRedMageActionPolicy.AttackButtons(model, 37004), Is.Empty);
                model.Advance(.041, false);
                Assert.That(CombatRedMageActionPolicy.AttackButtons(model, 37004).First(), Is.EqualTo(id + 1));
            }
            else model.Advance(3, false);
        }
        Assert.That(CombatRedMageActionPolicy.IsAttackGcd(16528), Is.True);
        Assert.That(CombatRedMageActionPolicy.AttackButtons(model, 16528).Last(), Is.EqualTo(16528u));
        Use(7517);
        Use(7521);
        Use(37007);
        Assert.That(CombatRedMageActionPolicy.ManaficationBreaksCombo(model), Is.False);
        Use(45960);
        Assert.That(CombatRedMageActionPolicy.ManaficationBreaksCombo(model), Is.True);
        var continuation = CombatRedMageActionPolicy.AttackButtons(model, 16528).ToArray();
        Assert.That(continuation[0], Is.EqualTo(45961u));
        Assert.That(continuation, Does.Not.Contain(16528u));
        Use(45961);
        Use(45962);
        Use(7525);
        Assert.That(CombatRedMageActionPolicy.ManaficationBreaksCombo(model), Is.True);
        Use(16530);
        Use(25858);
        Assert.That(results.Where(hit => hit.TargetEntityId == target.EntityId && hit.AppliedDelta > 0 && hit.ActionId is >= 45960 and <= 45962)
            .Select(hit => hit.ActionId), Is.EqualTo(new uint[] { 45960, 45961, 45962 }));
        Assert.That(CombatRedMageActionPolicy.ManaficationBreaksCombo(model), Is.False);
    }

    [TestCase(90)]
    [TestCase(100)]
    public void RedMageNeverWastesDualcastOnRiposteAndNeverBreaksActiveSwordComboOnOutOfRangeFrame(int level)
    {
        var profile = level == 100 ? CombatJobActionPolicy.Level100Rotation("RDM") : null;
        var model = PlayerPolicyModel("RDM", new ObserveTransport(transport), level: level, rotationProfile: profile);
        ushort sequence = 60;
        CombatJobModelAction? SelectNext(Func<CombatJobModelAction, bool>? denied = null) =>
            level == 90
                ? CombatDragonsong90ActionPolicy.Select(CombatDragonsong90ActionPolicy.Profile90, model, target, model.NativeMetadata, denied)
                : CombatJobActionPolicy.Select("RDM", model, target, model.NativeMetadata, denied,
                    shortCircuitAdmission: true, actionQueryProfile: model.EnrageQueryProfile100, gcdAware: true);

        void UseKey(string key)
        {
            var action = model.Actions().First(a => a.Key == key && a.Ready);
            if (action.ActionId is >= 45960 and <= 45962)
            {
                var inputKey = "rdm-lock-sword-" + ++sequence;
                Assert.That(model.Press(action.Key, inputKey, [target], false, true, nativeSequence: sequence, redMageSwordId: action.ActionId), Is.True);
                Assert.That(model.CompleteInput(inputKey), Is.True);
            }
            else AcceptPlayerPolicyAction(model, action, ++sequence);
        }

        // Start combat, earn Dualcast via Jolt III (learned at Lv.84, active at both 90 and 100), then activate Manafication while Dualcast is up.
        UseKey("JOLT_III");
        model.Advance(2.6, false);
        Assert.That(model.Resource("DUALCAST"), Is.GreaterThan(0));
        UseKey("MANAFICATION");
        model.Advance(.8, false);
        if (level == 100)
        {
            while (SelectNext() is { Kind: "ability" } weave)
            {
                UseKey(weave.Key);
                model.Advance(.8, false);
            }
        }

        // With Dualcast active, RDM must spend Dualcast on Veraero III / Verthunder III first, never cancelling Dualcast with Riposte.
        var withDualcast = SelectNext();
        Assert.That(withDualcast?.Key, Is.EqualTo("VERAERO_III").Or.EqualTo("VERTHUNDER_III"));
        UseKey(withDualcast!.Key);
        model.Advance(2.6, false);
        Assert.That(model.Resource("DUALCAST"), Is.Zero);

        // Drain any ready oGCD weaves before starting the sword combo.
        for (var guard = 0; guard < 6 && SelectNext() is { Kind: "ability" } preWeave; guard++)
        {
            UseKey(preWeave.Key);
            model.Advance(.8, false);
        }

        var riposte = SelectNext();
        Assert.That(riposte?.Key, Is.EqualTo("ENCHANTED_RIPOSTE"));
        Assert.That(CombatRedMageActionPolicy.RequiresMeleeTarget(model), Is.False);
        UseKey("ENCHANTED_RIPOSTE");
        model.Advance(1.6, false);
        Assert.That(model.Resource("RDM_MELEE_COUNTER"), Is.EqualTo(1));
        // Lv.90 sword steps are always 3y; Lv.100 Manafication sword steps (45960..45962) are 25y, while normal 50/50 sword steps are 3y.
        Assert.That(CombatRedMageActionPolicy.RequiresMeleeTarget(model), Is.EqualTo(level < 100));

        // Simulate out-of-melee-range denial on step 2 (Zwerchhau): neither policy nor AttackButtons may fall through to Jolt/Verfire/Verstone!
        for (var guard = 0; guard < 10 && SelectNext(a => a.Key == "ENCHANTED_ZWERCHHAU") is { Kind: "ability" } midWeave; guard++)
        {
            UseKey(midWeave.Key);
            model.Advance(.8, false);
        }
        var deniedStep2 = SelectNext(a => a.Key == "ENCHANTED_ZWERCHHAU");
        Assert.That(deniedStep2, Is.Null, "Out-of-range Zwerchhau must hold the GCD rather than breaking RDM_MELEE_COUNTER with a spell.");
        var attackButtonsStep2 = CombatRedMageActionPolicy.AttackButtons(model, 37004u).ToArray();
        Assert.That(attackButtonsStep2, Is.EqualTo(new[] { level == 100 ? 45961u : 7528u }));
        Assert.That(model.Resource("RDM_MELEE_COUNTER"), Is.EqualTo(1));

        // Once back in 3y range, Zwerchhau -> Redoublement -> Verholy/Verflare -> Scorch -> Resolution complete unbroken.
        var step2 = SelectNext();
        Assert.That(step2?.Key, Is.EqualTo("ENCHANTED_ZWERCHHAU"));
        UseKey("ENCHANTED_ZWERCHHAU");
        model.Advance(1.6, false);
        Assert.That(model.Resource("RDM_MELEE_COUNTER"), Is.EqualTo(2));
        Assert.That(CombatRedMageActionPolicy.RequiresMeleeTarget(model), Is.EqualTo(level < 100));

        var deniedStep3 = SelectNext(a => a.Key == "ENCHANTED_REDOUBLEMENT");
        Assert.That(deniedStep3 == null || deniedStep3.Kind == "ability", Is.True);
        Assert.That(model.Resource("RDM_MELEE_COUNTER"), Is.EqualTo(2));

        while (SelectNext() is { Kind: "ability" } w2) { UseKey(w2.Key); model.Advance(.8, false); }
        var step3 = SelectNext();
        Assert.That(step3?.Key, Is.EqualTo("ENCHANTED_REDOUBLEMENT"));
        UseKey("ENCHANTED_REDOUBLEMENT");
        model.Advance(2.3, false);
        Assert.That(model.Resource("MANA_STACKS"), Is.EqualTo(3));
        Assert.That(CombatRedMageActionPolicy.RequiresMeleeTarget(model), Is.False);

        while (SelectNext() is { Kind: "ability" } w3) { UseKey(w3.Key); model.Advance(.8, false); }
        var finisher1 = SelectNext();
        Assert.That(finisher1?.Key, Is.EqualTo("VERHOLY").Or.EqualTo("VERFLARE"));
        UseKey(finisher1!.Key);
        model.Advance(2.6, false);

        while (SelectNext() is { Kind: "ability" } w4) { UseKey(w4.Key); model.Advance(.8, false); }
        var scorch = SelectNext();
        Assert.That(scorch?.Key, Is.EqualTo("SCORCH"));
        UseKey("SCORCH");
        model.Advance(2.6, false);

        while (SelectNext() is { Kind: "ability" } w5) { UseKey(w5.Key); model.Advance(.8, false); }
        var resolution = SelectNext();
        Assert.That(resolution?.Key, Is.EqualTo("RESOLUTION"));
        UseKey("RESOLUTION");
        model.Advance(2.6, false);
        Assert.That(CombatRedMageActionPolicy.ManaficationBreaksCombo(model), Is.False);
    }

    [TestCase("MNK", "BROTHERHOOD")]
    [TestCase("AST", "DIVINATION")]
    [TestCase("DRG", "BATTLE_LITANY")]
    public void Level100TeamBuffProvidersReserveTheirTwoMinuteRaidBuffForPartyBurstAndSecondOriginal(string job, string buffKey)
    {
        var model = PlayerPolicyModel(job, new ObserveTransport(transport), level: 100, rotationProfile: CombatJobActionPolicy.Level100Rotation(job));
        var opener = CombatJobActionPolicy.Select(job, model, target, model.NativeMetadata,
            shortCircuitAdmission: true, actionQueryProfile: model.EnrageQueryProfile100, gcdAware: true);
        Assert.That(opener, Is.Not.Null);
        AcceptPlayerPolicyAction(model, opener!, 71);
        model.Advance(.8, false);
        bool OnlyTargetWeave(CombatJobModelAction a) => a.Kind == "ability" && a.Key != buffKey;

        var heldForBurst = CombatJobActionPolicy.Select(job, model, target, model.NativeMetadata, OnlyTargetWeave,
            shortCircuitAdmission: true, actionQueryProfile: model.EnrageQueryProfile100, gcdAware: true,
            partyBurst: (0f, 25f), targetLifetime: 120);
        Assert.That(heldForBurst?.Key, Is.Not.EqualTo(buffKey));

        var heldForSecondBoss = CombatJobActionPolicy.Select(job, model, target, model.NativeMetadata, OnlyTargetWeave,
            shortCircuitAdmission: true, actionQueryProfile: model.EnrageQueryProfile100, gcdAware: true,
            partyBurst: (15f, 120f), secondTargetIn: 12);
        Assert.That(heldForSecondBoss?.Key, Is.Not.EqualTo(buffKey));

        var released = CombatJobActionPolicy.Select(job, model, target, model.NativeMetadata, OnlyTargetWeave,
            shortCircuitAdmission: true, actionQueryProfile: model.EnrageQueryProfile100, gcdAware: true,
            partyBurst: (15f, 120f), targetLifetime: 120);
        Assert.That(released?.Key, Is.EqualTo(buffKey));
    }
}
