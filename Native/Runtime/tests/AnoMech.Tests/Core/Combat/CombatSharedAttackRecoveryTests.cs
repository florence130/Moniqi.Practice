using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    [Test]
    public void SamuraiUsesCurrentFukaRecastAndKeepsFullSenDuringForcedMovement()
    {
        var observed = new ObserveTransport(transport);
        using var model = PlayerPolicyModel("SAM", observed, level: 100,
            rotationProfile: CombatJobActionPolicy.Samurai100);
        var initial = model.Actions(36963).Single(a => a.ActionId == 36963).RecastSeconds;
        ushort request = 910;
        foreach (var id in new uint[] { 7499, 7481, 7482, 7480 })
        {
            var action = model.Actions(id).Single(a => a.ActionId == id && a.Ready);
            AcceptPlayerPolicyAction(model, action, ++request);
            model.Advance(3, false);
        }
        Assert.That(model.Resource("FUKA"), Is.EqualTo(1));
        // Enhanced Fuka is delivered on the hit, not by a separate pre-impact marker.
        var kasha = observed.Emitted.Single(e => e.ActionId == 7482);
        Assert.That(kasha.SourceSequence, Is.EqualTo(913));
        var marker = kasha.Targets!.Single().Effects!.Last();
        Assert.That(marker.Type, Is.EqualTo(ActionEffectEntry.ActionMarkerType));
        Assert.That(marker.Value, Is.EqualTo(7482));
        Assert.That(kasha.Targets!.Single().Effects!.Select(e => e.Type), Is.EqualTo(new byte[] { 0x03, 0x0F, ActionEffectEntry.ActionMarkerType }));
        Assert.That(kasha.Targets!.Single().Effects!.Any(e => e.Type == 0x0F && e.Param0 == 243 && e.Param4 == 0x80 && e.Value == 1299), Is.True);
        Assert.That(observed.Emitted.Where(e => e.ActionId != 7482).SelectMany(e => e.Targets ?? [])
            .SelectMany(t => t.Effects ?? []).Any(e => e.Type == 0x0F && e.Value == 1299), Is.False);
        Assert.That(model.Actions(36963).Single(a => a.ActionId == 36963).RecastSeconds, Is.EqualTo(initial * .87).Within(.02));
        CombatJobModelAction? MovingGcd() => CombatJobActionPolicy.Select("SAM", model, target, model.NativeMetadata,
            a => a.CastSeconds > 0 || a.Kind == "ability", gcdAware: true, moving: true);
        var melee = MovingGcd();
        Assert.That(melee?.Key, Is.EqualTo("GYOFU"));
        AcceptPlayerPolicyAction(model, melee!, ++request);
        model.Advance(3, false);
        Assert.That(MovingGcd()?.Key, Is.AnyOf("JINPU", "SHIFU", "YUKIKAZE"));
        game.Player!.SetPosition(enemy.Position + new System.Numerics.Vector3(12, 0, 0));
        var ranged = MovingGcd();
        Assert.That(ranged?.Key, Is.EqualTo("ENPI"));
        AcceptPlayerPolicyAction(model, ranged!, ++request);
        Assert.That(model.Resource("GETSU") + model.Resource("KA_SEN") + model.Resource("SETSU"), Is.EqualTo(3));
    }

    [Test]
    public void SamuraiSpendsExistingTendoBeforeUsingAnotherMeikyoCharge()
    {
        using var model = PlayerPolicyModel("SAM", new ObserveTransport(transport), level: 100,
            rotationProfile: CombatJobActionPolicy.Samurai100);
        ushort sequence = 5300;
        foreach (var button in new uint[] { 7499, 7481, 7482, 7480 })
        {
            AcceptPlayerPolicyAction(model, model.Actions(button).Single(a => a.Ready), ++sequence);
            model.Advance(3, false);
        }
        CombatJobModelAction? Meikyo() => CombatJobActionPolicy.Select("SAM", model, target, model.NativeMetadata,
            a => a.Key != "MEIKYO_SHISUI", gcdAware: true);
        Assert.That(model.Actions(7499).Single(a => a.Ready).Key, Is.EqualTo("MEIKYO_SHISUI"));
        Assert.That(Meikyo(), Is.Null);
        AcceptPlayerPolicyAction(model, model.Actions(36966).Single(a => a.Ready), ++sequence);
        model.Advance(3, false);
        Assert.That(Meikyo()?.Key, Is.EqualTo("MEIKYO_SHISUI"));
    }

    [Test]
    public void SamuraiUsesTwoSenToEarnShohaWhenMidareCannotLand()
    {
        using var model = PlayerPolicyModel("SAM", new ObserveTransport(transport), level: 100,
            rotationProfile: CombatJobActionPolicy.Samurai100);
        ushort sequence = 6100;
        foreach (var button in new uint[] { 7499, 7481, 7482, 7480, 36966, 16482, 25781, 36963, 7478, 7481, 36963, 7480 })
        {
            AcceptPlayerPolicyAction(model, model.Actions(button).Single(a => a.ActionId == button && a.Ready), ++sequence);
            model.Advance(3, false);
        }
        Assert.That(model.Resource("MEDITATION"), Is.EqualTo(2));
        CombatJobModelAction? FinalGcd(double seconds) => CombatJobActionPolicy.Select("SAM", model, target,
            model.NativeMetadata, a => a.Kind == "ability", gcdAware: true, enrageReleaseIn: seconds);
        Assert.That(FinalGcd(8)?.Key, Is.Not.EqualTo("TENKA_GOKEN"));
        Assert.That(FinalGcd(1)?.Key, Is.Not.EqualTo("TENKA_GOKEN"));
        var finish = FinalGcd(2.6);
        Assert.That(finish?.Key, Is.EqualTo("TENKA_GOKEN"));
        AcceptPlayerPolicyAction(model, finish!, ++sequence);
        model.Advance(3, false);
        Assert.That(model.Actions(16487).Any(a => a.ActionId == 16487 && a.Ready), Is.True);
        var clock = new CombatRotationInput();
        CombatJobModelAction? LastInput(Func<CombatJobModelAction, bool> held) => CombatJobActionPolicy.Select("SAM", model,
            target, model.NativeMetadata, held, gcdAware: true, enrageReleaseIn: 1.8);
        Assert.That(clock.TrySubmit(1, LastInput, a => a.Key == "SHOHA", availableWeaveTime: .2, targetClosesIn: 1.8), Is.True);
    }

    [Test]
    public void BlackMageUsesAmplifierDuringDowntimeOnlyWithRoomForNaturalStacks()
    {
        using var model = PlayerPolicyModel("BLM", new ObserveTransport(transport), level: 100,
            rotationProfile: CombatJobActionPolicy.BlackMage100);
        PrepareBlackMage(model, "FIRE_III");
        string? Prepare(double seconds) => CombatJobActionPolicy.PrepareTargetReturn(model, seconds, a => a.Key != "AMPLIFIER")?.Key;
        Assert.That(Prepare(10), Is.EqualTo("AMPLIFIER"));
        model.Advance(30, false);
        model.Advance(30, false);
        Assert.That(model.Resource("POLYGLOT"), Is.EqualTo(2));
        Assert.That(Prepare(30), Is.Null);
        Assert.That(Prepare(2), Is.EqualTo("AMPLIFIER"));
    }

    [Test]
    public void SamuraiRestoresFugetsuWhenGetsuOutlastsItsBuff()
    {
        using var model = PlayerPolicyModel("SAM", new ObserveTransport(transport), level: 100,
            rotationProfile: CombatJobActionPolicy.Samurai100);
        ushort request = 5200;
        foreach (uint id in new uint[] { 7499, 7481, 7480 })
        {
            AcceptPlayerPolicyAction(model, model.Actions(id).Single(a => a.ActionId == id && a.Ready), ++request);
            model.Advance(3, false);
        }
        model.Advance(30, false);
        model.Advance(12, false);
        Assert.That(model.Resource("GETSU"), Is.EqualTo(1));
        Assert.That(model.Resource("FUGETSU"), Is.Zero);
        AcceptPlayerPolicyAction(model, model.Actions(7499).Single(a => a.Ready), ++request);
        model.Advance(1, false);
        var next = CombatJobActionPolicy.Select("SAM", model, target, model.NativeMetadata,
            a => a.Kind == "ability", gcdAware: true);
        Assert.That(next?.Key, Is.EqualTo("GEKKO"));
        AcceptPlayerPolicyAction(model, next!, ++request);
        model.Advance(3, false);
        Assert.That(model.Resource("FUGETSU"), Is.EqualTo(1));
    }

    [TestCase("DRK", 3617u, 3623u, 3632u)]
    [TestCase("RPR", 24373u, 24374u, 24375u)]
    [TestCase("NIN", 2240u, 2242u, 3563u)]
    [TestCase("DNC", 15989u, 15990u, 15989u)]
    public void OrdinaryMeleeAndDanceCombosFollowTheJobAcrossTargets(string job, uint first, uint second, uint third)
    {
        var model = PlayerPolicyModel(job, new ObserveTransport(transport), level: 100,
            rotationProfile: CombatJobActionPolicy.Level100Rotation(job));
        Assert.That(CombatJobActionPolicy.CurrentComboButton(model, second), Is.EqualTo(first));
        AcceptPlayerPolicyAction(model, model.Actions(first).Single(a => a.ActionId == first && a.Ready), 20);
        model.Advance(3, false);
        Assert.That(CombatJobActionPolicy.CurrentComboButton(model, first), Is.EqualTo(second));
        var next = game.World.Children.OfType<SimEnemy>().First(e => e != enemy && e.Targetable && e.SpawnConfig.IsHostile);
        Assert.That(transport.TryBind(next, out var secondTarget), Is.True);
        fake.BattleCharas.ActorAt(next.Proxy!.Slot)!.Position = game.Player!.Proxy!.Position;
        var nextAction = model.Actions(second).Single(a => a.ActionId == second && a.Ready);
        Assert.That(model.Press(nextAction.Key, "second-target", [secondTarget!], deferNative: true, nativeSequence: 21), Is.True);
        Assert.That(model.CompleteInput("second-target"), Is.True);
        model.Advance(3, false);
        Assert.That(results.Any(hit => hit.ActionId == second && hit.TargetEntityId == next.EntityId && hit.AppliedDelta > 0), Is.True);
        Assert.That(CombatJobActionPolicy.CurrentComboButton(model, first), Is.EqualTo(third));
        Assert.That(CombatJobActionPolicy.CurrentComboButton(model, 7541), Is.EqualTo(7541u));
    }

    [TestCase(15989u, false, 15993u)]
    [TestCase(15989u, true, 15994u)]
    [TestCase(15990u, false, 0u)]
    [TestCase(15992u, false, 15996u)]
    public void DancerTwoTargetFillerRespectsTheActiveCombo(uint single, bool windmillCombo, uint area)
    {
        Assert.That(CombatJobActionPolicy.DancerAreaButton(single, windmillCombo), Is.EqualTo(area));
    }

    [Test]
    public void DancerSpendsEitherEarnedProcBeforeAnOrdinaryComboButton()
    {
        var model = PlayerPolicyModel("DNC", new ObserveTransport(transport), level: 100,
            rotationProfile: CombatJobActionPolicy.DancerCombo100);
        void Press(uint id, ushort sequence)
        {
            AcceptPlayerPolicyAction(model, model.Actions(id).Single(a => a.ActionId == id && a.Ready), sequence);
            model.Advance(3, false);
        }
        Press(15989, 20);
        Press(16013, 21); // Flourish grants both procs without resetting the combo.
        Assert.That(CombatJobActionPolicy.CurrentComboButton(model, 15989), Is.EqualTo(15992u));
        Press(15992, 22);
        Assert.That(CombatJobActionPolicy.CurrentComboButton(model, 15990), Is.EqualTo(15991u));
        Press(15991, 23);
        Assert.That(CombatJobActionPolicy.CurrentComboButton(model, 15989), Is.EqualTo(15990u));
        Assert.That(CombatJobActionPolicy.CurrentComboButton(model, 16005), Is.EqualTo(16005u));
        Assert.That(CombatJobActionPolicy.RecoverDancerAreaProc(model, 15995)?.ActionId, Is.EqualTo(15990u));
        Assert.That(CombatJobActionPolicy.RecoverDancerAreaProc(model, 16008), Is.Null);
        Assert.That(CombatJobActionPolicy.CurrentComboButton(model, 25790), Is.EqualTo(15990u));
        Press(16011, 24);
        Assert.That(CombatJobActionPolicy.CurrentComboButton(model, 16005), Is.EqualTo(25792u));
        Assert.That(CombatJobActionPolicy.CurrentComboButton(model, 25792), Is.EqualTo(25792u));
        Press(25792, 25);
        Assert.That(CombatJobActionPolicy.CurrentComboButton(model, 25792), Is.EqualTo(15990u));
        Assert.That(CombatJobActionPolicy.CurrentComboButton(model, 16005), Is.EqualTo(16005u));
    }

    [Test]
    public void DancerCanSpendOnlyOneDawnPerTechnicalFinish()
    {
        var model = PlayerPolicyModel("DNC", new ObserveTransport(transport), level: 100,
            rotationProfile: CombatJobActionPolicy.DancerCombo100);
        ushort sequence = 4100;
        void Press(uint id)
        {
            var ready = model.Actions(id).SingleOrDefault(a => a.ActionId == id && a.Ready);
            Assert.That(ready, Is.Not.Null, $"Expected dancer action {id}");
            AcceptPlayerPolicyAction(model, ready!, ++sequence);
            model.Advance(id is >= 15999 and <= 16002 ? 1.25 : 3, false);
        }
        Assert.That(CombatJobActionPolicy.CurrentComboButton(model, 36983), Is.EqualTo(36983u));
        for (var i = 0; i < 20; i++) Press(15989);
        Assert.That(model.Resource("ESPRIT_GAUGE"), Is.EqualTo(100));
        Assert.That(CombatJobActionPolicy.CurrentComboButton(model, 36983), Is.EqualTo(16005u));
        Assert.That(CombatJobActionPolicy.CurrentComboButton(model, 36984), Is.EqualTo(16005u));
        Assert.That(model.Actions(36985).Any(a => a.Ready), Is.False);
        foreach (var id in new uint[] {15998, 15999, 16000, 16001, 16002, 16196}) Press(id);
        Assert.That(CombatJobActionPolicy.CurrentComboButton(model, 36983), Is.EqualTo(36985u));
        Assert.That(CombatJobActionPolicy.CurrentComboButton(model, 36985), Is.EqualTo(36985u));
        Press(36985);
        Assert.That(model.Resource("ESPRIT_GAUGE"), Is.GreaterThanOrEqualTo(50));
        Assert.That(model.Actions(36985).Any(a => a.Ready), Is.False);
        Assert.That(model.Press("DANCE_OF_THE_DAWN", "duplicate-dawn", [target], deferNative: true, nativeSequence: ++sequence), Is.False);
        Assert.That(CombatJobActionPolicy.CurrentComboButton(model, 36985), Is.EqualTo(16005u));
        Assert.That(model.Resource("FLOURISHING_FINISH"), Is.EqualTo(1));
        Assert.That(CombatJobActionPolicy.CurrentComboButton(model, 36983), Is.EqualTo(16005u));
        Press(16005);
        Assert.That(CombatJobActionPolicy.CurrentComboButton(model, 36983), Is.EqualTo(36983u));
    }

    [Test]
    public void BlackMageBanksEarnedPolyglotForAReachableWindowWithoutLosingAGcd()
    {
        var model = PlayerPolicyModel("BLM", new ObserveTransport(transport), level: 100,
            rotationProfile: CombatJobActionPolicy.BlackMage100);
        PrepareBlackMage(model, "FIRE_III", "AMPLIFIER");
        Assert.That(model.Resource("POLYGLOT"), Is.EqualTo(1));
        string? Choose((float Left, float UntilNext)? burst, double? second = null, bool moving = false, double? enrage = null, double? lifetime = null) =>
            CombatJobActionPolicy.Select("BLM", model, target, model.NativeMetadata,
                a => a.Key is not ("FIRE_IV" or "XENOGLOSSY") || moving && a.CastSeconds > 0,
                gcdAware: true, moving: moving, partyBurst: burst, secondTargetIn: second, enrageReleaseIn: enrage, targetLifetime: lifetime)?.Key;
        Assert.That(Choose((0, 20)), Is.EqualTo("FIRE_IV"));
        Assert.That(Choose((0, 35)), Is.EqualTo("FIRE_IV"));
        Assert.That(Choose(null, second: 5), Is.EqualTo("FIRE_IV"));
        Assert.That(Choose((15, 120)), Is.EqualTo("FIRE_IV"));
        Assert.That(Choose((11, 120)), Is.EqualTo("XENOGLOSSY"));
        var now = model.Snapshot.GetProperty("time").GetDouble();
        model.SetPartyEffects([new(2105, 2, now, now + 20, null)]);
        Assert.That(Choose((15, 120)), Is.EqualTo("FIRE_IV"));
        model.SetPartyEffects([new(1221, 1, now, now + 20, target with { InstanceId = Guid.NewGuid() })]);
        Assert.That(Choose((15, 120)), Is.EqualTo("FIRE_IV"));
        model.SetPartyEffects([new(1221, 1, now, now + 20, target)]);
        Assert.That(Choose((0, 20)), Is.EqualTo("XENOGLOSSY"));
        model.SetPartyEffects([new(1822, 1, now, now + 20, null)]);
        Assert.That(Choose((15, 120)), Is.EqualTo("XENOGLOSSY"));
        model.SetPartyEffects([new(1822, 1, now - 2, now, null)]);
        Assert.That(Choose((15, 120)), Is.EqualTo("FIRE_IV"));
        model.SetPartyEffects([]);
        var recast = model.Actions(16507).Single(a => a.Key == "XENOGLOSSY").RecastSeconds;
        Assert.That(Choose((0, .5f), lifetime: recast + .2), Is.EqualTo("XENOGLOSSY"));
        Assert.That(Choose((0, 5), moving: true), Is.EqualTo("XENOGLOSSY"));
        Assert.That(Choose((0, 20), enrage: 3), Is.EqualTo("XENOGLOSSY"));
        model.Advance(30, false);
        model.Advance(30, false);
        Assert.That(model.Resource("POLYGLOT"), Is.EqualTo(3));
        Assert.That(Choose((16, 0.8f)), Is.EqualTo("FIRE_IV"));
        Assert.That(Choose((0, 12)), Is.EqualTo("XENOGLOSSY"));
        model.Advance(24, false);
        Assert.That(Choose((16, 0.8f)), Is.EqualTo("XENOGLOSSY"));
    }

    [Test]
    public void BlackMageCanWeaveAnInstantIceEntryAfterSpendingItsFireAndManafont()
    {
        var model = PlayerPolicyModel("BLM", new ObserveTransport(transport), level: 100,
            rotationProfile: CombatJobActionPolicy.BlackMage100);
        PrepareBlackMage(model, "FIRE_III", "DESPAIR", "MANAFONT");
        var despair = model.Actions(16505).Single(a => a.Ready);
        AcceptPlayerPolicyAction(model, despair, 5000);
        model.Advance(.7, false);
        CombatJobModelAction? Choose(bool holdSwift = false) => CombatJobActionPolicy.Select("BLM", model, target, model.NativeMetadata,
            a => a.Key is not ("SWIFTCAST" or "TRANSPOSE" or "BLIZZARD_III" or "BLIZZARD_IV") || holdSwift && a.Key == "SWIFTCAST", gcdAware: true);
        Assert.That(Choose(true), Is.Null);
        var swift = Choose();
        Assert.That(swift?.Key, Is.EqualTo("SWIFTCAST"));
        AcceptPlayerPolicyAction(model, swift!, 5001);
        model.Advance(.72, false);
        var transpose = Choose();
        Assert.That(transpose?.Key, Is.EqualTo("TRANSPOSE"));
        AcceptPlayerPolicyAction(model, transpose!, 5002);
        model.Advance(1.25, false);
        Assert.That(model.Resource("UMBRAL_ICE"), Is.EqualTo(1));
        var ice = Choose();
        Assert.That(ice?.Key, Is.EqualTo("BLIZZARD_III"));
        Assert.That(ice!.CastSeconds, Is.Zero);
        AcceptPlayerPolicyAction(model, ice, 5003);
        model.Advance(3, false);
        Assert.That(model.Resource("UMBRAL_ICE"), Is.EqualTo(3));
    }

    [Test]
    public void BlackMageCarriesOneLeyLinesChargeIntoReachableRaidBuffs()
    {
        Assert.That(CombatJobActionPolicy.ReserveLeyLines((0, 24), 1, 2, 100, null), Is.True);
        Assert.That(CombatJobActionPolicy.ReserveLeyLines((0, 24), 2, 2, 0, null), Is.False);
        Assert.That(CombatJobActionPolicy.ReserveLeyLines((0, 24), 1, 2, 20, null), Is.False);
        Assert.That(CombatJobActionPolicy.ReserveLeyLines((0, 24), 1, 2, 100, 30), Is.False);
        Assert.That(CombatJobActionPolicy.ReserveLeyLines((12, 0), 1, 2, 100, null), Is.False);
    }

    [Test]
    public void TwoMinutePartyBuffRespectsTheNextWindowAndTheCurrentTargetDeadline()
    {
        Assert.That(CombatRaidBurstPlanner.ReserveForWindow((0, 95), 120), Is.True);
        Assert.That(CombatRaidBurstPlanner.ReserveForWindow((12, 120), 120), Is.False);
        Assert.That(CombatRaidBurstPlanner.ReserveForWindow((0, 125), 120), Is.False);
        Assert.That(CombatRaidBurstPlanner.ReserveForWindow((0, 95), 120, 4), Is.False);
    }

    [Test]
    public void BlackMagePrefersFireOverAtMostTwoThunderTicksWhenItCanLand()
    {
        var model = PlayerPolicyModel("BLM", new ObserveTransport(transport), level: 100,
            rotationProfile: CombatJobActionPolicy.BlackMage100);
        PrepareBlackMage(model, "FIRE_III");
        var fire = model.Actions(3577).Single(a => a.Key == "FIRE_IV" && a.Ready);
        string? Choose(double? release, bool moving = false) => CombatJobActionPolicy.Select("BLM", model, target, model.NativeMetadata,
            a => a.Key is not ("HIGH_THUNDER" or "FIRE_IV") || moving && a.CastSeconds > 0,
            gcdAware: true, moving: moving, targetLifetime: release, enrageReleaseIn: release)?.Key;
        Assert.That(Choose(null), Is.EqualTo("HIGH_THUNDER"));
        Assert.That(Choose(20), Is.EqualTo("HIGH_THUNDER"));
        Assert.That(Choose(5), Is.EqualTo("FIRE_IV"));
        Assert.That(Choose(5, moving: true), Is.EqualTo("HIGH_THUNDER"));
        Assert.That(Choose(fire.CastSeconds + 1.15), Is.EqualTo("HIGH_THUNDER"));
    }

    [Test]
    public void BlackMageUsesTheLastAmplifierWeaveAndSpendsItsEarnedAttackBeforeRelease()
    {
        var model = PlayerPolicyModel("BLM", new ObserveTransport(transport), level: 100,
            rotationProfile: CombatJobActionPolicy.BlackMage100);
        PrepareBlackMage(model, "FIRE_III");
        var thunder = model.Actions(36986).Single(a => a.Ready && a.Key == "HIGH_THUNDER");
        AcceptPlayerPolicyAction(model, thunder, 5200);
        model.Advance(.9, false);
        Assert.That(model.Resource("ASTRAL_FIRE"), Is.EqualTo(3));
        Assert.That(model.Actions(7561).Single(a => a.Key == "SWIFTCAST").Ready, Is.True);
        Assert.That(CombatJobActionPolicy.WeaveFits(CombatJobActionPolicy.GcdRemaining(model), .7), Is.True);
        CombatJobModelAction? Swift(double? deadline) => CombatJobActionPolicy.Select("BLM", model, target,
            model.NativeMetadata, a => a.Key != "SWIFTCAST", gcdAware: true, enrageReleaseIn: deadline);
        Assert.That(Swift(null), Is.Null);
        Assert.That(Swift(.1), Is.Null);
        Assert.That(Swift(8)?.Key, Is.EqualTo("SWIFTCAST"));
        var amp = model.Actions(25796).Single(a => a.Ready && a.Key == "AMPLIFIER");
        AcceptPlayerPolicyAction(model, amp, 5201);
        model.Advance(3, false);
        string? Last(double? release) => CombatJobActionPolicy.Select("BLM", model, target,
            model.NativeMetadata, a => a.Key is not ("XENOGLOSSY" or "DESPAIR"),
            gcdAware: true, targetLifetime: 2, enrageReleaseIn: release)?.Key;
        Assert.That(Last(null), Is.EqualTo("DESPAIR"));
        Assert.That(Last(2), Is.EqualTo("XENOGLOSSY"));
    }

    [Test]
    public void BlackMageUsesFirestarterForAMovingGcdThatWouldOtherwiseBeEmpty()
    {
        using var model = PlayerPolicyModel("BLM", new ObserveTransport(transport), level: 100,
            rotationProfile: CombatJobActionPolicy.BlackMage100);
        PrepareBlackMage(model, "BLIZZARD_III", "BLIZZARD_IV", "FIRE_III", "PARADOX");
        Assert.That(model.Resource("FIRESTARTER"), Is.Positive);
        CombatJobModelAction? Choose(bool moving, bool canCast) => CombatJobActionPolicy.Select("BLM", model, target, model.NativeMetadata,
            action => action.Key is not ("FIRE_III" or "FIRE_IV") || !canCast && action.CastSeconds > 0,
            gcdAware: true, moving: moving);
        Assert.That(Choose(false, true)?.Key, Is.EqualTo("FIRE_IV"));
        Assert.That(Choose(true, true)?.Key, Is.EqualTo("FIRE_IV"));
        var instant = Choose(true, false);
        Assert.That(instant?.Key, Is.EqualTo("FIRE_III"));
        Assert.That(instant!.CastSeconds, Is.Zero);
        AcceptPlayerPolicyAction(model, instant, 5300);
        Assert.That(model.Resource("FIRESTARTER"), Is.Zero);
    }

    [Test]
    public void BlackMagePreparesAnInstantWhenScheduledTravelCutsTheNextFireCast()
    {
        using var model = PlayerPolicyModel("BLM", new ObserveTransport(transport), level: 100,
            rotationProfile: CombatJobActionPolicy.BlackMage100);
        PrepareBlackMage(model, "FIRE_III");
        AcceptPlayerPolicyAction(model, model.Actions(36986).Single(a => a.Ready && a.Key == "HIGH_THUNDER"), 5310);
        model.Advance(.9, false);
        string? Choose(double available) => CombatJobActionPolicy.Select("BLM", model, target, model.NativeMetadata,
            a => a.Key != "TRIPLECAST", gcdAware: true, stationaryCastWindow: available)?.Key;
        Assert.That(Choose(5), Is.EqualTo("TRIPLECAST"), "A full bank can start recharging on a legal fire weave.");
        Assert.That(Choose(1), Is.EqualTo("TRIPLECAST"));
    }

    [Test]
    public void BlackMageUsesTheIceParadoxWeaveBeforeSpendingFirestarter()
    {
        var model = PlayerPolicyModel("BLM", new ObserveTransport(transport), level: 100,
            rotationProfile: CombatJobActionPolicy.BlackMage100);
        PrepareBlackMage(model, "BLIZZARD_III", "BLIZZARD_IV", "FIRE_III", "PARADOX", "FIRE_IV", "FIRE_IV", "FIRE_IV", "BLIZZARD_III");
        Assert.That(model.Resource("FIRESTARTER"), Is.Positive);
        CombatJobModelAction? Choose(bool canCast = true) => CombatJobActionPolicy.Select("BLM", model, target, model.NativeMetadata,
            a => a.Key is not ("PARADOX" or "BLIZZARD_IV" or "TRANSPOSE" or "FIRE_III") || !canCast && a.CastSeconds > 0,
            gcdAware: true, moving: !canCast);
        Assert.That(Choose(false)?.Key, Is.EqualTo("PARADOX"));
        var ice = Choose();
        Assert.That(ice?.Key, Is.EqualTo("BLIZZARD_IV"));
        AcceptPlayerPolicyAction(model, ice!, 5100);
        model.Advance(4, false);
        var paradox = Choose();
        Assert.That(paradox?.Key, Is.EqualTo("PARADOX"));
        AcceptPlayerPolicyAction(model, paradox!, 5101);
        model.Advance(.75, false);
        var transpose = Choose();
        Assert.That(transpose?.Key, Is.EqualTo("TRANSPOSE"));
        AcceptPlayerPolicyAction(model, transpose!, 5102);
        model.Advance(3, false);
        Assert.That(Choose()?.Key, Is.EqualTo("FIRE_III"));
    }

    [TestCase("DRK", 3617u, 3624u)]
    [TestCase("NIN", 2240u, 2247u)]
    public void SharedAttackRecoveryUsesAnAvailableRangedGcdAndRechecksWhenMeleeReturns(string job, uint melee, uint ranged)
    {
        var model = PlayerPolicyModel(job, new ObserveTransport(transport), level: 100,
            rotationProfile: CombatJobActionPolicy.Level100Rotation(job));
        var original = model.Actions(melee).Single(a => a.Ready && a.ActionId == melee);
        CombatJobModelAction? Recover(params uint[] reachable) => CombatJobActionPolicy.RecoverAttackGcd(model, melee,
            original, id => reachable.Contains(id), seconds => seconds == 0);
        Assert.That(Recover(), Is.Null);
        Assert.That(Recover(ranged)?.ActionId, Is.EqualTo(ranged));
        Assert.That(Recover(melee, ranged), Is.Null, "Keep the original when its target comes back into reach");
    }

    [Test]
    public void NinjaKeepsItsFinisherWhenTheTargetLeavesMeleeAndReturns()
    {
        var model = PlayerPolicyModel("NIN", new ObserveTransport(transport), level: 100,
            rotationProfile: CombatNinja90Rotation.Level100);
        ushort sequence = 20;
        foreach (uint id in new uint[] { 2240, 2242 })
        {
            AcceptPlayerPolicyAction(model, model.Actions(id).Single(action => action.ActionId == id && action.Ready), ++sequence);
            model.Advance(3, false);
        }
        var finisher = CombatJobActionPolicy.CurrentComboButton(model, 2240);
        Assert.That(finisher, Is.EqualTo(3563u));
        var ranged = CombatJobActionPolicy.RecoverAttackGcd(model, finisher, null, id => id == 2247, _ => true);
        Assert.That(ranged?.ActionId, Is.EqualTo(2247u));
        AcceptPlayerPolicyAction(model, ranged!, ++sequence);
        model.Advance(3, false);
        var returned = CombatJobActionPolicy.RecoverAttackGcd(model, finisher, null, _ => true, _ => true);
        Assert.That(returned?.ActionId, Is.EqualTo(finisher));
        AcceptPlayerPolicyAction(model, returned!, ++sequence);
        model.Advance(3, false);
        Assert.That(results.Any(hit => hit.ActionId == finisher && hit.AppliedDelta > 0), Is.True);
    }

    [Test]
    public void Reaper90MarksBeforeTheOpenerAndOnlySowsDuringSufficientDowntime()
    {
        var model = PlayerPolicyModel("RPR", new ObserveTransport(transport), level: 90);
        game.Player!.SetPosition(enemy.Position);
        CombatJobModelAction? Pick(double seconds) => CombatJobActionPolicy.Select("RPR", model, target,
            model.NativeMetadata, a => a.Kind == "ability", gcdAware: true, targetLifetime: seconds);
        Assert.That(Pick(5)?.Key, Is.Not.EqualTo("SHADOW_OF_DEATH"));
        var mark = Pick(90);
        Assert.That(mark?.ActionId, Is.EqualTo(24378u));
        AcceptPlayerPolicyAction(model, mark!, 20);
        model.Advance(2.6, false);
        Assert.That(model.HostileEffectRemaining("DEATHS_DESIGN", target), Is.GreaterThan(25));
        Assert.That(Pick(90)?.Key, Is.Not.EqualTo("SHADOW_OF_DEATH"));
        Assert.That(CombatReaperActionPolicy.PrepareSoulsow90(model, 7), Is.Null);
        AcceptPlayerPolicyAction(model, model.Actions(24388).Single(a => a.Ready), 21);
        model.Advance(2.6, false);
        Assert.That(CombatReaperActionPolicy.PrepareSoulsow90(model, 4), Is.Null);
        var sow = CombatReaperActionPolicy.PrepareSoulsow90(model, 7);
        Assert.That(sow?.ActionId, Is.EqualTo(24387u));
        AcceptPlayerPolicyAction(model, sow!, 22);
        model.Advance(5.5, false);
        Assert.That(model.Resource("SOULSOW"), Is.EqualTo(1));
        Assert.That(CombatReaperActionPolicy.PrepareSoulsow90(model, 7), Is.Null);
    }

    [Test]
    public void ReaperRefreshChecksTheChosenEnemyAfterTargetSwitches()
    {
        var model = PlayerPolicyModel("RPR", new ObserveTransport(transport), level: 100,
            rotationProfile: CombatReaperActionPolicy.Level100);
        CombatJobModelAction? Pick(CombatActorToken original) => CombatJobActionPolicy.Select("RPR", model, original,
            model.NativeMetadata, gcdAware: true, priorityOverride: ["SHADOW_OF_DEATH", "SLICE"]);
        var mark = Pick(target);
        Assert.That(mark?.ActionId, Is.EqualTo(24378u));
        AcceptPlayerPolicyAction(model, mark!, 20);
        model.Advance(3, false);
        Assert.That(model.HostileEffectRemaining("DEATHS_DESIGN", target), Is.GreaterThan(20));
        var other = game.World.SpawnEnemy(new(enemy.BNpcBaseId, Targetable: true, IsHostile: true,
            MaxHealth: 1000000, InitialHealth: 1000000))!;
        other.SetPosition(enemy.Position);
        Assert.That(transport.TryBind(other, out var otherTarget), Is.True);
        Assert.That(CombatReaperActionPolicy.MarkWeaponskill(model, 24373, target, null), Is.Null);
        Assert.That(CombatReaperActionPolicy.MarkWeaponskill(model, 24373, otherTarget!, 5), Is.Null);
        Assert.That(CombatReaperActionPolicy.MarkWeaponskill(model, 24373, otherTarget!, 30)?.ActionId, Is.EqualTo(24378u));
        Assert.That(Pick(otherTarget!)?.ActionId, Is.EqualTo(24378u));
        Assert.That(Pick(target)?.ActionId, Is.EqualTo(24373u));
        model.Advance(28, false);
        Assert.That(Pick(target)?.ActionId, Is.EqualTo(24378u));
    }

    [Test]
    public void ReaperUsesReadyGluttonyInTheSameSoulWeaveAcrossTargets()
    {
        var model = PlayerPolicyModel("RPR", new ObserveTransport(transport), level: 100,
            rotationProfile: CombatReaperActionPolicy.Level100);
        var gain = model.Actions(24380).Single(action => action.ActionId == 24380 && action.Ready);
        AcceptPlayerPolicyAction(model, gain, 20);
        model.Advance(3, false);
        Assert.That(CombatReaperActionPolicy.CanSpendLastSoul(model, null), Is.False);
        Assert.That(CombatReaperActionPolicy.CanSpendLastSoul(model, 4), Is.False);
        Assert.That(CombatReaperActionPolicy.CanSpendLastSoul(model, .95), Is.False);
        Assert.That(CombatReaperActionPolicy.CanSpendLastSoul(model, 1.1), Is.True);
        var basic = model.Actions(24389).FirstOrDefault(action => action.ActionId == 24389 && action.Ready);
        Assert.That(basic, Is.Not.Null);
        var spender = CombatReaperActionPolicy.ResolveAttack(model, 24389, basic);
        Assert.That(spender?.ActionId, Is.EqualTo(24393u));
        var other = game.World.SpawnEnemy(new(enemy.BNpcBaseId, Targetable: true, IsHostile: true,
            MaxHealth: 1000000, InitialHealth: 1000000))!;
        other.SetPosition(enemy.Position);
        Assert.That(transport.TryBind(other, out var secondTarget), Is.True);
        Assert.That(model.Press(spender!.Key, "gluttony-return", [secondTarget!], deferNative: true, nativeSequence: 21), Is.True);
        Assert.That(model.CompleteInput("gluttony-return"), Is.True);
        // Gluttony's sourced application delay is 1.06 s after the confirmed input.
        model.Advance(1, false);
        Assert.That(results.Any(hit => hit.ActionId == 24393), Is.False);
        model.Advance(.1, false);
        Assert.That(results.Count(hit => hit.ActionId == 24393 && hit.TargetEntityId == other.EntityId && hit.AppliedDelta > 0), Is.EqualTo(1));
        Assert.That(model.Resource("EXECUTIONER"), Is.EqualTo(2));
        Assert.That(model.Resource("SOUL"), Is.Zero);
        Assert.That(CombatReaperActionPolicy.CanSpendLastSoul(model, 1.1), Is.False);
        Assert.That(CombatReaperActionPolicy.ResolveAttack(model, 24389, null), Is.Null);
        var earned = CombatReaperActionPolicy.EarnedWeaponskill(model, 24373)!;
        Assert.That(CombatJobActionPolicy.RecoverAttackGcd(model, earned.ActionId, earned,
            id => id is 24388 or 24386, _ => true), Is.Null);
        Assert.That(model.Resource("EXECUTIONER"), Is.EqualTo(2));
        model.Advance(2, false);
        AcceptPlayerPolicyAction(model, earned, 22);
        model.Advance(3, false);
        Assert.That(model.Resource("EXECUTIONER"), Is.EqualTo(1));
        Assert.That(model.Resource("SHROUD"), Is.EqualTo(10));
    }

    [TestCase(90)]
    [TestCase(100)]
    public void SharedAttackRecoveryRequiresAnExplicitLevelContract(int level)
    {
        const uint melee = 3617;
        var untouched = PlayerPolicyModel("DRK", new ObserveTransport(transport), level: level);
        Assert.That(CombatJobActionPolicy.RecoverAttackGcd(untouched, melee, null, _ => true, _ => true), Is.Null);
        Assert.That(CombatJobActionPolicy.CurrentComboButton(untouched, 3632), Is.EqualTo(3632u));
    }

    [TestCase(0, 1, false)]
    [TestCase(1, 1, true)]
    [TestCase(1, 0, false)]
    [TestCase(2, 1, false)]
    [TestCase(2, 2, true)]
    public void ScholarReservesFlowForEachAssignedHealBeforeRefill(int flow, int assignments, bool reserved) =>
        Assert.That(CombatScholarActionPolicy.ReserveHealingStacks(flow, assignments), Is.EqualTo(reserved));
}
