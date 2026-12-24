using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Tests;

public sealed class EncounterCastWindowTests
{
    [Test]
    public void ArrivalRequiresARealStopAndEnoughTimeForTheHit()
    {
        const float none = float.MaxValue;
        Assert.That(ClientCombatRuntime.CastTimeAtStop(.5f, none, 3, .5f), Is.EqualTo(1.85f).Within(.001));
        Assert.That(ClientCombatRuntime.CastTimeAtStop(.5f, none, none, .5f), Is.Zero);
        Assert.That(ClientCombatRuntime.CastTimeAtStop(.5f, 3, 1, .5f), Is.Zero);
        Assert.That(ClientCombatRuntime.CastTimeAtStop(.5f, .6f, 5, .5f), Is.Zero);
        Assert.That(ClientCombatRuntime.CastTimeAtStop(.5f, 1.6f, 5, .5f), Is.EqualTo(1.5f).Within(.001));
        Assert.That(ClientCombatRuntime.CastTimeAtStop(.5f, 1.6f, 5, 0), Is.EqualTo(1f).Within(.001));
        var window = new CombatBossModWindow(MaxCastTime: 1f, SlideSeconds: .5f);
        Assert.That(window.CastFits(1.5), Is.True);
        Assert.That((window with { SlideSeconds = 0 }).CastFits(1.5), Is.False);
    }
}

public sealed partial class CombatJobModelBridgeTests
{
    [TestCase("DRG", "BATTLE_LITANY", true)]
    [TestCase("DRG", "DRAGONFIRE_DIVE", true)]
    [TestCase("DRG", "LANCE_CHARGE", false)]
    [TestCase("DRG", "GEIRSKOGUL", false)]
    [TestCase("BRD", "BATTLE_VOICE", true)]
    [TestCase("BRD", "RADIANT_FINALE", true)]
    [TestCase("SCH", "CHAIN_STRATAGEM", true)]
    [TestCase("SAM", "IKISHOTEN", true)]
    [TestCase("SAM", "HISSATSU_SENEI", true)]
    [TestCase("SAM", "HISSATSU_GUREN", true)]
    [TestCase("DNC", "TECHNICAL_STEP", true)]
    [TestCase("DNC", "STANDARD_STEP", false)]
    public void EncounterReopenerReservesLongRecastsOnlyAcrossAnAnnouncedGap(string job, string key, bool hold)
    {
        var model = PlayerPolicyModel(job, new ObserveTransport(transport), level: 90);
        var action = model.ActionByKey(key)!;
        Assert.That(action, Is.Not.Null);
        var window = new CombatBossModWindow(HasMovementPlan: true, DowntimeIn: 32);
        bool Held(CombatBossModWindow plan)
        {
            model.BossModWindow = plan;
            return CombatRaidBurstPlanner.ReserveForReturn(action, model);
        }
        Assert.That(Held(window), Is.False);
        Assert.That(Held(window with { RaidBuffsIn = 31 }), Is.False);
        Assert.That(Held(window with { RaidBuffsIn = 140 }), Is.False);
        Assert.That(Held(window with { RaidBuffsIn = 65, HasMovementPlan = false }), Is.False);
        Assert.That(Held(window with { RaidBuffsIn = 65 }), Is.EqualTo(hold));
    }

    [Test]
    public void EncounterSamuraiCanSpendKenkiWhenConfirmedDamagePredictsAMissedKill()
    {
        var model = PlayerPolicyModel("SAM", new ObserveTransport(transport), level: 90);
        var shinten = model.ActionByKey("HISSATSU_SHINTEN")!;
        var senei = model.ActionByKey("HISSATSU_SENEI")!;
        var plan = new CombatBossModWindow(HasMovementPlan: true, DowntimeIn: 8,
            UntargetableDuration: 33, RaidBuffsIn: 41);
        model.BossModWindow = plan;
        Assert.That(CombatRaidBurstPlanner.ReserveForReturn(shinten, model), Is.True);
        model.BossModWindow = plan with { ProjectedKillMargin = 3 };
        Assert.That(CombatRaidBurstPlanner.ReserveForReturn(shinten, model), Is.True);
        model.BossModWindow = plan with { ProjectedKillMargin = -1 };
        Assert.That(CombatRaidBurstPlanner.ReserveForReturn(shinten, model), Is.False);
        Assert.That(CombatRaidBurstPlanner.ReserveForReturn(senei, model), Is.True);
        Assert.That(CombatRaidBurstPlanner.ReserveForReturn(model.ActionByKey("IKISHOTEN")!, model), Is.True);
    }

    [Test]
    public void EncounterDragoonPreparesTheShortBuffForCleaveButKeepsTheLastOneMinuteUse()
    {
        var model = PlayerPolicyModel("DRG", new ObserveTransport(transport), level: 90);
        var lance = model.ActionByKey("LANCE_CHARGE")!;
        model.BossModWindow = new(HasMovementPlan: true, DowntimeIn: 9, RaidBuffsIn: 12, SecondTargetIn: 12);
        Assert.That(CombatRaidBurstPlanner.ReserveForReturn(lance, model), Is.True);
        model.BossModWindow = new(HasMovementPlan: true, DowntimeIn: 28, RaidBuffsIn: 61);
        Assert.That(CombatRaidBurstPlanner.ReserveForReturn(lance, model), Is.False);
        Assert.That(CombatRaidBurstPlanner.PrepareCleave(model, 4), Is.Null);
        Assert.That(CombatRaidBurstPlanner.PrepareCleave(model, 2)?.Key, Is.EqualTo("BATTLE_LITANY"));
        Assert.That(CombatRaidBurstPlanner.PrepareCleave(model, .3f), Is.Null);
        var dive = model.ActionByKey("DRAGONFIRE_DIVE")!;
        var litany = model.ActionByKey("BATTLE_LITANY")!;
        var lastTarget = new CombatBossModWindow(HasMovementPlan: true, DowntimeIn: 10,
            UntargetableDuration: 33, RaidBuffsIn: 43);
        model.BossModWindow = lastTarget;
        Assert.That(CombatRaidBurstPlanner.ReserveForReturn(dive, model), Is.True);
        model.BossModWindow = lastTarget with { ProjectedKillMargin = -2 };
        Assert.That(CombatRaidBurstPlanner.ReserveForReturn(dive, model), Is.False);
        Assert.That(CombatRaidBurstPlanner.ReserveForReturn(litany, model), Is.True);
    }

    [Test]
    public void EncounterScholarWaitsOnlyWhenBroilFitsAfterTheLastStep()
    {
        var model = PlayerPolicyModel("SCH", new ObserveTransport(transport), level: 90);
        AcceptPlayerPolicyAction(model, model.Actions().Single(a => a.Key == "BIOLYSIS"), 5600);
        model.Advance(3, false);
        var cast = model.Actions().Single(a => a.Key == "BROIL_IV").CastSeconds;
        CombatJobModelAction? Pick(float stop, float uptime, bool moving = true)
        {
            model.BossModWindow = new(MaxCastTime: moving ? 0 : 2, HasMovementPlan: true,
                CastWindowAfterArrival: stop, DowntimeIn: uptime);
            return CombatDragonsong90ActionPolicy.Select(CombatDragonsong90ActionPolicy.Profile90,
                model, target, model.NativeMetadata, a => a.Kind == "ability", movementRequired: moving, moving: moving);
        }
        Assert.That(Pick(0, 8)?.Key, Is.EqualTo("RUIN_II"));
        Assert.That(Pick(cast - .01f, 8)?.Key, Is.EqualTo("RUIN_II"));
        Assert.That(Pick(cast, cast + .4f)?.Key, Is.EqualTo("RUIN_II"));
        Assert.That(Pick(cast, 8), Is.Null);
        Assert.That(Pick(0, 8, false)?.Key, Is.EqualTo("BROIL_IV"));
    }

    [Test]
    public void EncounterSamuraiClipsOnlyForAnAvailableOgiReturnThatCanStillLand()
    {
        var model = PlayerPolicyModel("SAM", new ObserveTransport(transport));
        ushort sequence = 5690;
        void Use(string key, double? wait = null)
        {
            var action = model.Actions().Single(a => a.Key == key && a.Ready);
            AcceptPlayerPolicyAction(model, action, ++sequence);
            model.Advance(wait ?? CombatJobActionPolicy.GcdRemaining(model) - .55, false);
        }
        string? Select(float seconds)
        {
            model.BossModWindow = new(HasMovementPlan: true, DowntimeIn: seconds);
            return PlayerPolicyAction(model, a => a.Key != "HISSATSU_SENEI")?.Key;
        }
        Use("HAKAZE", 3);
        Use("IKISHOTEN", 1);
        Use("JINPU");
        Assert.That(Select(2), Is.Null, "A normal weaponskill does not guarantee an instant return.");
        model.Advance(1, false);
        Use("OGI_NAMIKIRI");
        Assert.That(model.Resource("KAESHI_OGI_READY"), Is.EqualTo(1));
        var before = model.Snapshot.GetRawText();
        Assert.That(Select(1.1f), Is.Null);
        Assert.That(Select(5), Is.Null);
        Assert.That(Select(2), Is.EqualTo("HISSATSU_SENEI"));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
        Use("HISSATSU_SENEI", .8);
        Assert.That(model.Actions().Any(a => a.Key == "KAESHI_NAMIKIRI" && a.Ready), Is.True);
    }

    [Test]
    public void EncounterBardOnlyRestartsAnExpiredSongDuringKnownDowntime()
    {
        var model = BardWithPitchStacks(0, 2);
        CombatJobModelAction? Select(double left) => CombatBard90SongPolicy.PrepareReturn(model, left, model.NativeMetadata);
        Assert.That(Select(6), Is.Null);
        model.Advance(3, false);
        var before = model.Snapshot.GetRawText();
        Assert.That(Select(.7), Is.Null);
        Assert.That(Select(double.PositiveInfinity), Is.Null);
        var next = Select(6);
        Assert.That(next?.Key, Is.EqualTo("MAGES_BALLAD"));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
        AcceptPlayerPolicyAction(model, next!, 5510);
        model.Advance(1, false);
        Assert.That(model.Resource("MAGES_BALLAD"), Is.Positive);
        Assert.That(Select(5), Is.Null);
    }

    [Test]
    public void EncounterWhiteMageSavesAnOptionalLilyUnlessMiseryOrTheReturnFits()
    {
        var model = PlayerPolicyModel("WHM", new ObserveTransport(transport), level: 90);
        CombatJobModelAction? Select(float? left, bool moving = true, float? gap = null) =>
            CombatWhiteMageActionPolicy.OptionalLily90(model, moving, left, gap);
        Assert.That(Select(90), Is.Null, "The initial Blood Lily is ready.");
        AcceptPlayerPolicyAction(model, model.ActionByKey("AFFLATUS_MISERY")!, 5520);
        model.Advance(3, false);
        var before = model.Snapshot.GetRawText();
        Assert.That(Select(null, gap: 1), Is.Null);
        Assert.That(Select(null), Is.Null);
        Assert.That(Select(null, gap: 3)?.Key, Is.EqualTo("AFFLATUS_RAPTURE"));
        Assert.That(Select(7), Is.Null);
        Assert.That(Select(10, moving: false)?.Key, Is.EqualTo("AFFLATUS_RAPTURE"));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
        AcceptPlayerPolicyAction(model, Select(10)!, 5521);
        model.Advance(3, false);
        Assert.That(Select(30, moving: false), Is.Null);
        AcceptPlayerPolicyAction(model, Select(30)!, 5522);
        model.Advance(3, false);
        Assert.That(Select(2.7f), Is.Null);
        Assert.That(Select(4)?.Key, Is.EqualTo("AFFLATUS_RAPTURE"));
        AcceptPlayerPolicyAction(model, Select(4)!, 5523);
        model.Advance(3, false);
        AcceptPlayerPolicyAction(model, model.ActionByKey("AFFLATUS_MISERY")!, 5524);
        model.Advance(12, false);
        Assert.That(model.Resource("LILLIES"), Is.EqualTo(1));
        Assert.That(Select(25), Is.Null, "The third lily cannot recharge before the deadline.");
        Assert.That(Select(50)?.Key, Is.EqualTo("AFFLATUS_RAPTURE"));
    }

    [Test]
    public void EncounterSamuraiPreparesOnlyReadyActionsBeforeAConfirmedReturn()
    {
        var model = PlayerPolicyModel("SAM", new ObserveTransport(transport), level: 90);
        CombatJobModelAction? Prepare(double seconds, bool hold = false) =>
            CombatJobActionPolicy.PrepareTargetReturn(model, seconds, _ => hold);
        var fresh = model.Snapshot.GetRawText();
        Assert.That(Prepare(6), Is.Null, "Ikishoten needs combat.");
        Assert.That(Prepare(.1), Is.Null, "A late ability would clip the first weaponskill.");
        Assert.That(Prepare(4, hold: true), Is.Null);
        Assert.That(Prepare(4)?.Key, Is.EqualTo("MEIKYO_SHISUI"));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(fresh));
        AcceptPlayerPolicyAction(model, model.Actions(7477).Single(a => a.Ready), 5390);
        model.Advance(3, false);
        Assert.That(Prepare(16), Is.Null);
        Assert.That(Prepare(12)?.Key, Is.EqualTo("IKISHOTEN"));
        AcceptPlayerPolicyAction(model, Prepare(12)!, 5391);
        model.Advance(1, false);
        Assert.That(model.Resource("OGI_READY"), Is.EqualTo(1));
        Assert.That(Prepare(10), Is.Null);
        Assert.That(Prepare(4)?.Key, Is.EqualTo("MEIKYO_SHISUI"));
        AcceptPlayerPolicyAction(model, Prepare(4)!, 5392);
        model.Advance(1, false);
        Assert.That(model.Resource("MEIKYO_SHISUI"), Is.EqualTo(3));
        Assert.That(Prepare(3), Is.Null);
    }

    [Test]
    public void EncounterBurstClockExcludesSustainedSongsDanceAndOtherTargets()
    {
        var model = PlayerPolicyModel("SAM", new ObserveTransport(transport), level: 90);
        var other = target with { InstanceId = Guid.NewGuid() };
        var now = model.Snapshot.GetProperty("time").GetDouble();
        model.SetPartyEffects([
            new(2216, 1, now, now + 45, null), new(2217, 1, now, now + 45, null),
            new(2218, 1, now, now + 45, null), new(2105, 2, now, now + 60, null),
            new(1221, 1, now, now + 20, other), new(1822, 1, now - 3, now, null),
            new(1878, 1, now + 1, now + 12, null), new(1221, 1, now + 2, now + 14, target)
        ]);
        Assert.That(model.ActiveBurstSeconds(target), Is.Zero);
        Assert.That(model.HasActiveBurstEffect(target), Is.False);
        Assert.That(model.ActiveBurstSeconds(other), Is.EqualTo(20).Within(.001));
        model.Advance(1, false);
        Assert.That(model.ActiveBurstSeconds(target), Is.EqualTo(11).Within(.001));
        model.Advance(1, false);
        Assert.That(model.ActiveBurstSeconds(target), Is.EqualTo(12).Within(.001));
        model.Advance(12, false);
        Assert.That(model.ActiveBurstSeconds(target), Is.Zero);
        Assert.That(model.HasActiveBurstEffect(other), Is.True);
    }

    [Test]
    public void EncounterSamuraiCanConvertBlockedSenOnlyAfterRepeatedEnpi()
    {
        var model = PlayerPolicyModel("SAM", new ObserveTransport(transport), level: 90);
        ushort sequence = 5600;
        void Use(uint id, double wait)
        {
            AcceptPlayerPolicyAction(model, model.Actions(id).Single(a => a.ActionId == id && a.Ready), ++sequence);
            model.Advance(wait, false);
        }
        foreach (var id in new uint[] { 7499, 7481, 7482, 7480 }) Use(id, 3);
        CombatJobModelAction? DuringTravel(float stop = 0)
        {
            model.BossModWindow = new(MaxCastTime: 0, HasMovementPlan: true, CastWindowAfterArrival: stop);
            return CombatDragonsong90ActionPolicy.Select(CombatDragonsong90ActionPolicy.Profile90,
                model, target, model.NativeMetadata, a => a.Key != "HAGAKURE", movementRequired: true, moving: true);
        }
        Use(7486, .95);
        Assert.That(DuringTravel(), Is.Null);
        model.Advance(1.6, false);
        Use(7486, .95);
        Assert.That(DuringTravel(2), Is.Null);
        var kenki = model.Resource("KENKI");
        var selected = DuringTravel();
        Assert.That(selected?.ActionId, Is.EqualTo(7495));
        AcceptPlayerPolicyAction(model, selected!, ++sequence);
        model.Advance(1, false);
        Assert.That(model.Resource("KENKI"), Is.EqualTo(kenki + 30));
        Assert.That(model.Resource("GETSU") + model.Resource("KA_SEN") + model.Resource("SETSU"), Is.Zero);
    }

    [Test]
    public void EncounterSamuraiKeepsBuildingSenWhenTheHiganbanaCastCannotFit()
    {
        var model = PlayerPolicyModel("SAM", new ObserveTransport(transport), level: 90);
        ushort sequence = 5420;
        foreach (var id in new uint[] { 7499, 7481 })
        {
            AcceptPlayerPolicyAction(model, model.Actions(id).Single(a => a.ActionId == id && a.Ready), ++sequence);
            model.Advance(3, false);
        }
        Assert.That(model.Resource("GETSU"), Is.EqualTo(1));
        Assert.That(model.Resource("FUGETSU"), Is.Positive);
        CombatJobModelAction? Pick(float budget)
        {
            model.BossModWindow = new(MaxCastTime: budget, HasMovementPlan: true, DowntimeIn: 80);
            return CombatDragonsong90ActionPolicy.Select(CombatDragonsong90ActionPolicy.Profile90,
                model, target, model.NativeMetadata, a => a.Kind == "ability",
                movementRequired: budget == 0, moving: budget == 0);
        }
        Assert.That(Pick(2)?.Key, Is.EqualTo("HIGANBANA"));
        Assert.That(Pick(0)?.Key, Is.AnyOf("KASHA", "YUKIKAZE"));
        Assert.That(model.Resource("MEIKYO_SHISUI"), Is.EqualTo(2));
    }

    [Test]
    public void EncounterSamuraiWaitsForASafeStopWithoutSpendingSenOrMeikyo()
    {
        var model = PlayerPolicyModel("SAM", new ObserveTransport(transport), level: 90);
        ushort sequence = 5400;
        foreach (var id in new uint[] { 7499, 7481, 7482, 7480, 7499 })
        {
            AcceptPlayerPolicyAction(model, model.Actions(id).Single(a => a.ActionId == id && a.Ready), ++sequence);
            model.Advance(3, false);
        }
        var midare = model.Actions().Single(a => a.Key == "MIDARE_SETSUGEKKA");
        var before = model.Snapshot.GetRawText();
        CombatJobModelAction? Select(bool travelling, float afterArrival)
        {
            model.BossModWindow = new(MaxCastTime: travelling ? 0 : 2, HasMovementPlan: true,
                CastWindowAfterArrival: afterArrival);
            return CombatDragonsong90ActionPolicy.Select(CombatDragonsong90ActionPolicy.Profile90,
                model, target, model.NativeMetadata, a => a.Kind == "ability",
                movementRequired: travelling, moving: travelling);
        }
        Assert.That(Select(true, 0)?.Key, Is.EqualTo("ENPI"));
        Assert.That(Select(true, midare.CastSeconds - .01f)?.Key, Is.EqualTo("ENPI"));
        Assert.That(Select(true, midare.CastSeconds), Is.Null);
        Assert.That(Select(false, 0)?.Key, Is.EqualTo("MIDARE_SETSUGEKKA"));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
        Assert.That(model.Resource("MEIKYO_SHISUI"), Is.EqualTo(3));
    }

    [TestCase(2f, "PITCH_PERFECT")]
    [TestCase(25f, null)]
    public void EncounterBardSpendsPartialPitchOnlyBeforeTheTargetLeaves(float uptime, string? expected)
    {
        var model = BardWithPitchStacks(1, 30);
        AcceptPlayerPolicyAction(model, model.Actions().Single(a => a.Key == "BURST_SHOT"), 5500);
        model.Advance(.8, false);
        model.BossModWindow = new(DowntimeIn: uptime, HasMovementPlan: true);
        var before = model.Snapshot.GetRawText();
        var selected = CombatBard90SongPolicy.Select(CombatBard90SongPolicy.Profile90, model, target,
            model.NativeMetadata, a => a.Key is not ("PITCH_PERFECT" or "BURST_SHOT"));
        Assert.That(selected?.Key, Is.EqualTo(expected));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
    }

    [Test]
    public void EncounterChainFollowsAConfirmedTargetChangeButNeverWaitsAtTheLastDeadline()
    {
        var model = PlayerPolicyModel("SCH", new ObserveTransport(transport), level: 90);
        AcceptPlayerPolicyAction(model, model.ActionByKey("BIOLYSIS")!, 5460);
        model.Advance(.8, false);
        string? Select(float remaining, bool changes)
        {
            model.BossModWindow = new(DowntimeIn: remaining, HasMovementPlan: true, TargetWillChange: changes);
            return CombatDragonsong90ActionPolicy.Select(CombatDragonsong90ActionPolicy.Profile90,
                model, target, model.NativeMetadata, a => a.Key != "CHAIN_STRATAGEM")?.Key;
        }
        var before = model.Snapshot.GetRawText();
        Assert.That(Select(4, false), Is.EqualTo("CHAIN_STRATAGEM"));
        Assert.That(Select(4, true), Is.Null);
        Assert.That(Select(10, true), Is.EqualTo("CHAIN_STRATAGEM"));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
    }

    [Test]
    public void EncounterAssizeWaitsForANewTargetOnlyWhenTheCurrentOneIsAboutToFall()
    {
        var model = PlayerPolicyModel("WHM", new ObserveTransport(transport), level: 90);
        AcceptPlayerPolicyAction(model, model.ActionByKey("DIA")!, 5461);
        model.Advance(.8, false);
        string? Select(float remaining, bool changes)
        {
            model.BossModWindow = new(DowntimeIn: remaining, HasMovementPlan: true, TargetWillChange: changes);
            return CombatDragonsong90ActionPolicy.Select(CombatDragonsong90ActionPolicy.Profile90,
                model, target, model.NativeMetadata, a => a.Key != "ASSIZE")?.Key;
        }
        var before = model.Snapshot.GetRawText();
        Assert.That(Select(1.4f, true), Is.Null);
        Assert.That(Select(1.4f, false), Is.EqualTo("ASSIZE"));
        Assert.That(Select(3, true), Is.EqualTo("ASSIZE"));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
    }

    [Test]
    public void EncounterWhiteMageDistinguishesAShortStopFromAnUninterruptedRun()
    {
        var model = PlayerPolicyModel("WHM", new ObserveTransport(transport), level: 90);
        AcceptPlayerPolicyAction(model, model.ActionByKey("DIA")!, 5461);
        model.Advance(3, false);
        var glare = model.ActionByKey("GLARE_III")!;
        string? Select(bool moving, float available, float stop = 0)
        {
            model.BossModWindow = new(DowntimeIn: 20, HasMovementPlan: true, MaxCastTime: available,
                CastWindowAfterArrival: stop);
            return CombatDragonsongP1Offense.Select(CombatDragonsongP1Offense.Profile90, model, target,
                model.NativeMetadata, a => a.Key is "GLARE_III" or "DIA" && (!moving || a.CastSeconds == 0),
                moving: moving, movementRequired: moving, ordinaryEncounter: true)?.Key;
        }
        var before = model.Snapshot.GetRawText();
        Assert.That(Select(false, 2), Is.EqualTo("GLARE_III"));
        Assert.That(Select(false, .1f), Is.Null);
        Assert.That(Select(true, 0), Is.EqualTo("DIA"));
        Assert.That(Select(true, 0, glare.CastSeconds), Is.Null);
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
    }

    [Test]
    public void EncounterBardSharesVoiceInAnOpenWeaveBeforePersonalAttacks()
    {
        var model = BardWithPitchStacks(1, 30);
        AcceptPlayerPolicyAction(model, model.ActionByKey("BURST_SHOT")!, 5462);
        model.Advance(.8, false);
        model.BossModWindow = new(DowntimeIn: 30, HasMovementPlan: true);
        var before = model.Snapshot.GetRawText();
        var selected = CombatBard90SongPolicy.Select(CombatBard90SongPolicy.Profile90, model, target,
            model.NativeMetadata, a => a.Key is not ("EMYPREAL_ARROW" or "RAGING_STRIKES" or "BATTLE_VOICE"));
        Assert.That(selected?.Key, Is.EqualTo("BATTLE_VOICE"));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
    }

    [Test]
    public void EncounterBardCompletesTheThirdCodaBeforeSpendingFinale()
    {
        var model = BardWithPitchStacks(0, 40);
        ushort sequence = 5540;
        void Press(string key, double wait)
        {
            AcceptPlayerPolicyAction(model, model.ActionByKey(key)!, ++sequence);
            for (; wait > 0; wait -= 20) model.Advance(Math.Min(20, wait), false);
        }
        Press("RADIANT_FINALE", 42);
        Press("MAGES_BALLAD", 42);
        Press("ARMYS_PAEON", 34);
        Press("BURST_SHOT", .8);
        model.BossModWindow = new(DowntimeIn: 30, HasMovementPlan: true);
        Assert.That(model.Resource("WANDERERS_CODA"), Is.Zero);
        Assert.That(model.Resource("MAGES_CODA") + model.Resource("ARMYS_CODA"), Is.EqualTo(2));
        Assert.That(model.ActionByKey("RADIANT_FINALE")!.Ready, Is.True);
        var before = model.Snapshot.GetRawText();
        var selected = CombatBard90SongPolicy.Select(CombatBard90SongPolicy.Profile90, model, target, model.NativeMetadata);
        Assert.That(selected?.Key, Is.EqualTo("WANDERERS_MINUET"));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
    }

    [Test]
    public void EncounterBardWaitsForBattleVoiceOnlyWhenTheFullWindowWillFit()
    {
        var model = BardWithPitchStacks(0, 40);
        AcceptPlayerPolicyAction(model, model.ActionByKey("BATTLE_VOICE")!, 5501);
        var cooldown = model.SecondsToNextCharge("cd_BATTLE_VOICE");
        Assert.That(cooldown, Is.InRange(110, 120));
        for (var left = cooldown - 8; left > 0; left -= 20) model.Advance(Math.Min(20, left), false);
        AcceptPlayerPolicyAction(model, model.ActionByKey("BURST_SHOT")!, 5502);
        model.Advance(.8, false);
        Assert.That(model.SecondsToNextCharge("cd_BATTLE_VOICE"), Is.InRange(6, 8));
        CombatJobModelAction? Select(float uptime)
        {
            model.BossModWindow = new(DowntimeIn: uptime, HasMovementPlan: true);
            return CombatBard90SongPolicy.Select(CombatBard90SongPolicy.Profile90, model, target,
                model.NativeMetadata, a => a.Key != "RAGING_STRIKES");
        }
        var before = model.Snapshot.GetRawText();
        Assert.That(Select(40), Is.Null);
        Assert.That(Select(8)?.Key, Is.EqualTo("RAGING_STRIKES"));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
    }
}

public sealed partial class CombatDsrLeyLinesTests
{
    [Test]
    public void EncounterBlackMageCanSpendTheLastTriplecastToFitTwoFireSpells()
    {
        var model = Model();
        var enemy = game.World.Children.OfType<SimEnemy>().First(e => e.SpawnConfig.IsHostile);
        Assert.That(owned.TryBind(enemy, out var target), Is.True);
        Assert.That(model.Press("FIRE_III", "start", [target!], deferNative: true), Is.True);
        Step(model, 4.5);
        Assert.That(model.CompleteInput("start"), Is.True);
        Assert.That(model.Press("TRIPLECAST", "first", [source], true, true), Is.True);
        Assert.That(model.CompleteInput("first"), Is.True);
        Step(model, 1);
        for (var index = 0; index < 3; ++index)
        {
            var sequence = $"fire{index}";
            Assert.That(model.Press("FIRE_IV", sequence, [target!], deferNative: true), Is.True);
            Step(model, 1);
            Assert.That(model.CompleteInput(sequence), Is.True);
            if (index < 2) Step(model, 1.6);
        }
        Assert.That(model.Resource("TRIPLECAST"), Is.Zero);
        var recast = CombatJobActionPolicy.GcdRemaining(model);
        Assert.That(recast, Is.GreaterThan(.85));
        var before = model.Snapshot.GetRawText();
        string? Decide(float left)
        {
            model.BossModWindow = new(DowntimeIn: (float)recast + left, HasMovementPlan: true);
            return CombatBlackMage90Rotation.Select(CombatBlackMage90Rotation.Profile90, model, target!,
                model.NativeMetadata, held: action => action.Kind == "ability" && action.Key != "TRIPLECAST")?.Key;
        }
        Assert.That(Decide(4), Is.EqualTo("TRIPLECAST"));
        Assert.That(Decide(20), Is.Not.EqualTo("TRIPLECAST"));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
    }

    [Test]
    public void EncounterBlackMageUsesTheEarnedInstantFireThreeOnTheLastGcd()
    {
        var model = Model();
        var enemy = game.World.Children.OfType<SimEnemy>().First(e => e.SpawnConfig.IsHostile);
        Assert.That(owned.TryBind(enemy, out var target), Is.True);
        Assert.That(model.Press("FIRE_III", "start", [target!], deferNative: true), Is.True);
        Step(model, 4.5);
        Assert.That(model.CompleteInput("start"), Is.True);
        Assert.That(model.Press("MANAFONT", "font", [source], true, true), Is.True);
        Assert.That(model.CompleteInput("font"), Is.True);
        Step(model, 1);
        Assert.That(model.Press("PARADOX", "proc", [target!], deferNative: true), Is.True);
        Step(model, 1);
        Assert.That(model.CompleteInput("proc"), Is.True);
        Step(model, 2);
        Assert.That(model.Resource("FIRESTARTER"), Is.EqualTo(1));
        model.BossModWindow = new(MaxCastTime: 0, DowntimeIn: 1.5f, HasMovementPlan: true);
        var before = model.Snapshot.GetRawText();
        var selected = CombatBlackMage90Rotation.Select(CombatBlackMage90Rotation.Profile90, model,
            target!, model.NativeMetadata, moving: true);
        Assert.That(selected is { Key: "FIRE_III", CastSeconds: 0 }, Is.True);
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
    }

    [Test]
    public void EncounterBlackMageSpendsIceParadoxBeforeChangingElements()
    {
        var model = Model();
        var enemy = game.World.Children.OfType<SimEnemy>().First(e => e.SpawnConfig.IsHostile);
        Assert.That(owned.TryBind(enemy, out var target), Is.True);
        foreach (var key in new[] { "FIRE_III", "BLIZZARD_III", "BLIZZARD_IV" })
        {
            Assert.That(model.Press(key, key, [target!], deferNative: true), Is.True, model.Failure);
            Step(model, 4.5);
            Assert.That(model.CompleteInput(key), Is.True, model.Failure);
        }
        Assert.That(model.Resource("UMBRAL_HEART"), Is.EqualTo(3));
        Assert.That(model.Resource("PARADOX"), Is.EqualTo(1));
        model.BossModWindow = new(DowntimeIn: 20, HasMovementPlan: true);
        var before = model.Snapshot.GetRawText();
        var selected = CombatBlackMage90Rotation.Select(CombatBlackMage90Rotation.Profile90, model,
            target!, model.NativeMetadata);
        Assert.That(selected?.Key, Is.EqualTo("PARADOX"));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
    }
}
