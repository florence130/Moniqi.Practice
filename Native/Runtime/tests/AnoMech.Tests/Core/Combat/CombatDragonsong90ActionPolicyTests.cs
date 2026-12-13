using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using Lumina;
using Lumina.Data;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    private GameData? playerPolicySheets;

    [TearDown]
    public void DisposePlayerPolicySheets()
    {
        playerPolicySheets?.Dispose();
        playerPolicySheets = null;
    }

    private CombatJobModelBridge PlayerPolicyModel(string job, ICombatResolutionTransport observed, int level = 90, string procMode = "Never", string? rotationProfile = null)
    {
        var sqpack = Environment.GetEnvironmentVariable("MONIQI_INSTALLED_CN_SQPACK");
        if (string.IsNullOrWhiteSpace(sqpack) || !Directory.Exists(sqpack))
            Assert.Ignore("Set MONIQI_INSTALLED_CN_SQPACK for native action/weapon metadata.");
        playerPolicySheets ??= new(sqpack!, new LuminaOptions { DefaultExcelLanguage = Language.ChineseSimplified });
        var id = CombatJobCatalog.Jobs.Single(j => j.Key == job).JobId;
        fake.BattleCharas.Player.ClassJob = (byte)id;
        game.Player!.SetPosition(enemy.Position);
        Assert.That(transport.TryBind(game.Player, out var player), Is.True);
        NpcCombatPresets.TryGet(id, out var preset);
        var data = CombatJobNativeData.LoadEmbedded();
        var weapon = AllJobPartyPresets.All.First(p => p.Member.ClassJob == id).Member.MainHand;
        CombatJobActionMetadata? Metadata(uint action)
        {
            if (data.Action(action) is not { } known) return null;
            var row = playerPolicySheets.GetExcelSheet<Lumina.Excel.Sheets.Action>()!.GetRow(action);
            int range = row.Range == -1 ? playerPolicySheets.GetExcelSheet<Lumina.Excel.Sheets.Item>()!.GetRow(weapon).Unknown3 : row.Range;
            return known with { Range = range, AttackType = row.AttackType.RowId is >= 1 and <= 6 ? (byte)row.AttackType.RowId : (byte)1 };
        }
        var numeric = rotationProfile == null ? preset!.Profile with { Level = level } :
            CombatAttributeProfile.Compose(AnoMech.Tests.Core.Combat.CombatAttributeProfileTests.Request(id) with { Profile = CombatAttributeProfile.Unsynced100 }).Numeric;
        var model = new CombatJobModelBridge(engine.Dispatch, observed, Metadata, results.Add,
            "selected-player-" + job, job, player!, numeric, preset!.Action.Formula,
            new { procMode, randomSeed = "moniqi-rotation-preflight-v1" }, data, localPlayer: true, jobRotationProfile: rotationProfile);
        model.SetFriendlyParty([player!]);
        bridges.Add(model);
        return model;
    }

    private CombatJobModelAction? PlayerPolicyAction(CombatJobModelBridge model, Func<CombatJobModelAction, bool>? denied = null)
        => CombatDragonsong90ActionPolicy.Select(CombatDragonsong90ActionPolicy.Profile90, model, target, model.NativeMetadata, denied);

    private void AcceptPlayerPolicyAction(CombatJobModelBridge model, CombatJobModelAction action, ushort request)
    {
        transport.TryBind(game.Player!, out var player);
        var metadata = model.NativeMetadata(action.ActionId)!;
        var hostile = action.DamagePotency > 0 || action.OverTime.EnumerateArray().Any(e => !e.GetProperty("healing").GetBoolean())
            || metadata.CanTargetHostile && !metadata.CanTargetSelf && !metadata.CanTargetParty && !metadata.CanTargetAlly;
        var sequence = "player-policy-" + request;
        Assert.That(model.Press(action.Key, sequence, [hostile ? target : player!], !hostile, true,
            [player!], request), Is.True, action.Key);
        Assert.That(model.CompleteInput(sequence), Is.True, action.Key);
        Assert.That(model.CompleteInput(sequence), Is.True, "A duplicate acknowledgement must be idempotent.");
    }

    [TestCase("NIN", 90)][TestCase("BRD", 130)]
    public void DragonsongPlayerPolicyRunsItsSelectedRotationThroughOwnedNativeRequestSequences(string job, int duration)
    {
        var observed = new ObserveTransport(transport);
        var model = PlayerPolicyModel(job, observed);
        var inputs = new List<(double Time, string Key, uint Action, ushort Request)>();
        var hp = enemy.Health;
        ushort sequence = 0;
        for (var step = 0; step < duration * 10; step++)
        {
            if (PlayerPolicyAction(model) is { } action)
            {
                inputs.Add((step / 10d, action.Key, action.ActionId, ++sequence));
                AcceptPlayerPolicyAction(model, action, sequence);
            }
            model.Advance(.1, false);
            Assert.That(model.Faulted, Is.False, model.Failure);
            if (job == "NIN") Assert.That(model.Resource("BUNNY"), Is.Zero);
        }
        model.Advance(3, false);
        Assert.That(enemy.Health, Is.LessThan(hp));
        Assert.That(inputs.Count, Is.GreaterThan(40));
        foreach (var input in inputs)
            Assert.That(observed.Emitted.Count(e => e.SourceSequence == input.Request && e.ActionId == input.Action),
                Is.EqualTo(1), input.Key + " request " + input.Request);
        if (job == "NIN")
        {
            Assert.That(inputs.Take(4).Select(i => i.Key), Is.EqualTo(new[] { "TEN", "CHI", "JIN", "SUITON" }));
            foreach (var key in new[] { "TRICK_ATTACK", "HYOSHO_RANRYU", "TEN_CHI_JIN", "SUITON_JIN", "AEOLIAN_EDGE", "ARMOR_CRUSH" })
                Assert.That(inputs.Select(i => i.Key), Does.Contain(key));
        }
        else
        {
            var songs = inputs.Where(i => i.Key is "WANDERERS_MINUET" or "MAGES_BALLAD" or "ARMYS_PAEON").ToArray();
            Assert.That(songs.Select(i => i.Key), Is.EqualTo(new[] { "WANDERERS_MINUET", "MAGES_BALLAD", "ARMYS_PAEON", "WANDERERS_MINUET" }));
            Assert.That(songs[1].Time - songs[0].Time, Is.InRange(44.9, 46));
            Assert.That(songs[2].Time - songs[1].Time, Is.InRange(44.9, 46));
            Assert.That(songs[3].Time - songs[0].Time, Is.InRange(119.9, 122));
        }
    }

    [Test]
    public void DragonsongPlayerPolicyWaitsForDeniedMudraWithoutSpendingOrBreakingTheChain()
    {
        var observed = new ObserveTransport(transport);
        var model = PlayerPolicyModel("NIN", observed);
        var before = model.Snapshot.GetRawText();
        Assert.That(PlayerPolicyAction(model, _ => true), Is.Null);
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
        AcceptPlayerPolicyAction(model, PlayerPolicyAction(model)!, 1);
        model.Advance(.6, false);
        Assert.That(PlayerPolicyAction(model)!.Key, Is.EqualTo("CHI"));
        before = model.Snapshot.GetRawText();
        for (var i = 0; i < 3; i++) Assert.That(PlayerPolicyAction(model, a => a.Key == "CHI"), Is.Null);
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
        Assert.That(observed.Emitted.Count, Is.EqualTo(1));
        AcceptPlayerPolicyAction(model, PlayerPolicyAction(model)!, 2);
        model.Advance(.6, false);
        Assert.That(PlayerPolicyAction(model)!.Key, Is.EqualTo("JIN"));
        Assert.That(model.Resource("BUNNY"), Is.Zero);
    }

    [TestCase("NIN", 70)][TestCase("NIN", 80)][TestCase("NIN", 100)]
    [TestCase("BRD", 70)][TestCase("BRD", 80)][TestCase("BRD", 100)]
    public void DragonsongPlayerPolicyRejectsUnselectedLevelsAndProfiles(string job, int level)
    {
        var model = PlayerPolicyModel(job, new ObserveTransport(transport), level);
        Assert.Throws<InvalidOperationException>(() => PlayerPolicyAction(model));
        Assert.Throws<InvalidOperationException>(() => CombatDragonsong90ActionPolicy.Select("unselected", model, target, model.NativeMetadata));
        Assert.That(CombatJobActionPolicy.Select(job, model, target, model.NativeMetadata), Is.Not.Null);
    }

    [Test]
    public void DragonsongPlayerPolicyRetainsTheOtherEighteenJobsAndTheirCallerAdmission()
    {
        foreach (var job in CombatJobCatalog.Jobs.Where(j => j.Key is not ("NIN" or "BRD" or "BLM")))
        {
            var model = PlayerPolicyModel(job.Key, new ObserveTransport(transport));
            Assert.That(PlayerPolicyAction(model)?.Key,
                Is.EqualTo(CombatJobActionPolicy.Select(job.Key, model, target, model.NativeMetadata,
                    shortCircuitAdmission: true, actionQueryProfile: CombatJobModelBridge.PriorityQuery90, gcdAware: true)?.Key), job.Key);
            var before = model.Snapshot.GetRawText();
            Assert.That(PlayerPolicyAction(model, _ => true), Is.Null, job.Key);
            Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
        }
    }

    [TestCase("WHM", "AFFLATUS_MISERY")]
    [TestCase("SCH", "BIOLYSIS")]
    [TestCase("PLD", "FAST_BLADE")]
    [TestCase("WAR", "HEAVY_SWING")]
    public void Selected90GenericPolicyAdmitsAReadyGcdBeforeAnyWeave(string job, string expected)
    {
        var model = PlayerPolicyModel(job, new ObserveTransport(transport));
        var selected = CombatDragonsong90ActionPolicy.Select(CombatDragonsong90ActionPolicy.Profile90,
            model, target, model.NativeMetadata);
        Assert.That(selected?.Key, Is.EqualTo(expected), job);
        Assert.That(selected?.Kind, Is.Not.EqualTo("ability"), job);
    }

    [Test]
    public void Selected90GenericPolicyPrioritizesP7TeamBuffOverPersonalBuff()
    {
        var model = PlayerPolicyModel("BRD", new ObserveTransport(transport));
        model.BossModWindow = new(Phase: "P7", RaidBuffsLeft: 15);
        var action = CombatJobActionPolicy.Select("BRD", model, target, model.NativeMetadata,
            a => a.Kind != "ability" || a.Key is "WANDERERS_MINUET" or "MAGES_BALLAD" or "ARMYS_PAEON");
        Assert.That(action?.Key, Is.EqualTo("BATTLE_VOICE"));
    }

    [TestCase("P2", true, 0f, "RUIN_II")]
    [TestCase("P3", false, .4f, "RUIN_II")]
    [TestCase("P3", false, 1.2f, "BROIL_IV")]
    [TestCase("P4", true, 0f, "RUIN_II")]
    [TestCase("P4.5", true, 0f, "RUIN_II")]
    [TestCase("P5", true, 0f, "RUIN_II")]
    [TestCase("P6", true, 0f, "RUIN_II")]
    [TestCase("P7", true, 0f, "RUIN_II")]
    [TestCase("P7", false, 5f, "BROIL_IV")]
    public void Selected90ScholarUsesSlidecastBudgetBeforeInstantFallback(string phase, bool moving, float castBudget, string expected)
    {
        var model = PlayerPolicyModel("SCH", new ObserveTransport(transport));
        model.BossModWindow = new(Phase: phase, MaxCastTime: castBudget);
        AcceptPlayerPolicyAction(model, model.Actions().Single(a => a.Key == "BIOLYSIS"), 1);
        model.Advance(3, false);
        var selected = CombatDragonsong90ActionPolicy.Select(CombatDragonsong90ActionPolicy.Profile90,
            model, target, model.NativeMetadata, movementRequired: moving, moving: moving);
        Assert.That(selected?.Key, Is.EqualTo(expected));
        Assert.That(selected?.Kind, Is.Not.EqualTo("ability"));
    }

    [Test]
    public void ActiveBurstDoesNotPushDamageAheadOfItsEnablingBuff()
    {
        var model = PlayerPolicyModel("PLD", new ObserveTransport(transport));
        AcceptPlayerPolicyAction(model, model.Actions().Single(a => a.Key == "FAST_BLADE"), 1);
        model.Advance(.8, false);
        model.BossModWindow = new(RaidBuffsLeft: 15);
        var action = PlayerPolicyAction(model);
        Assert.That(action?.Key, Is.EqualTo("FIGHT_OR_FLIGHT"));
    }

    [Test]
    public void Selected90GenericPolicyReservesAHighPotencyWeaveForAnOpeningBurstWindow()
    {
        var high = new CombatJobModelAction("ASSIZE", 3571, true, 0, 40, 0, default,
            Kind: "ability", DamagePotency: 400);
        Assert.That(CombatJobActionPolicy.ReserveForBurst(high,
            new CombatBossModWindow(DowntimeIn: 10f, RaidBuffsIn: 1.2f), 1.4), Is.True);
        Assert.That(CombatJobActionPolicy.ReserveForBurst(high,
            new CombatBossModWindow(DowntimeIn: 10f, RaidBuffsLeft: 5f, RaidBuffsIn: 1.2f), 1.4), Is.False);
        Assert.That(CombatJobActionPolicy.ReserveForBurst(high,
            new CombatBossModWindow(DowntimeIn: .1f, RaidBuffsIn: 1.2f), 1.4), Is.False,
            "Do not reserve an action when the boss leaves before the burst opens.");
        Assert.That(CombatJobActionPolicy.ReserveForBurst(high,
            new CombatBossModWindow(DowntimeIn: 41f, RaidBuffsIn: 1.2f), 1.4), Is.False,
            "A second use at 40 seconds must not be lost to a 1.2 second hold.");
        Assert.That(CombatJobActionPolicy.ReserveForBurst(high,
            new CombatBossModWindow(RaidBuffsIn: 1.2f), 1.4), Is.False,
            "An unknown horizon cannot establish count-preserving delay.");
    }

    [TestCase(false)][TestCase(true)]
    public void DragonsongPlayerPolicyStopsNativeChecksAfterTheFirstAdmittedPriority(bool denyFirst)
    {
        var model = PlayerPolicyModel("DRG", new ObserveTransport(transport));
        var eagerChecks = new List<string>();
        var selectedChecks = new List<string>();
        bool Denied(CombatJobModelAction action) => denyFirst && action.Key == "LANCE_CHARGE";
        var eager = CombatJobActionPolicy.Select("DRG", model, target, model.NativeMetadata,
            action => { eagerChecks.Add(action.Key); return Denied(action); }, shortCircuitAdmission: true,
            actionQueryProfile: CombatJobModelBridge.PriorityQuery90, gcdAware: true);
        var before = model.Snapshot.GetRawText();
        var selected = PlayerPolicyAction(model, action => { selectedChecks.Add(action.Key); return Denied(action); });
        Assert.That(selected!.Key, Is.EqualTo(eager!.Key));
        Assert.That(selectedChecks.Count, Is.EqualTo(1), "GCD-first selection should stop after the admitted GCD and never probe a later weave.");
        Assert.That(eagerChecks.Count, Is.EqualTo(selectedChecks.Count));
        Assert.That(selectedChecks.Distinct().Count(), Is.EqualTo(selectedChecks.Count));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
        TestContext.Progress.WriteLine($"DRG admission checks: {eagerChecks.Count} -> {selectedChecks.Count}; selected {selected.Key}");
    }

    [TestCase(false)][TestCase(true)]
    public void SelectedPolicySkipsAllSourceActionQueriesWhileItsOriginalAnimationLockIsActive(bool casting)
    {
        var model = PlayerPolicyModel(casting ? "WHM" : "DRG", new ObserveTransport(transport));
        var key = casting ? "GLARE_III" : "LANCE_CHARGE";
        AcceptPlayerPolicyAction(model, model.Actions().Single(a => a.Key == key), 1);
        Assert.That(CombatDragonsong90ActionPolicy.SourceCanAct(model), Is.False);
        var revision = engine.DispatchRevision;
        var before = model.Snapshot.GetRawText();
        for (var i = 0; i < 30; i++) Assert.That(PlayerPolicyAction(model), Is.Null);
        Assert.That(engine.DispatchRevision, Is.EqualTo(revision), "A locked source should not regenerate its entire skill catalog.");
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
        model.Advance(casting ? 3 : 1, false);
        Assert.That(CombatDragonsong90ActionPolicy.SourceCanAct(model), Is.True);
        Assert.That(PlayerPolicyAction(model), Is.Not.Null);
    }

    [TestCase(false)][TestCase(true)]
    public void DragonsongPlayerPolicyPreservesBlackMageFallbackWhenFireFourIsNativelyDenied(bool denyFireFour)
    {
        var model = PlayerPolicyModel("BLM", new ObserveTransport(transport));
        AcceptPlayerPolicyAction(model, model.Actions().Single(a => a.Key == "FIRE_III"), 1);
        model.Advance(4, false);
        bool Denied(CombatJobModelAction action) => action.Key is not ("FIRE" or "FIRE_IV") || denyFireFour && action.Key == "FIRE_IV";
        var eager = CombatJobActionPolicy.Select("BLM", model, target, model.NativeMetadata, Denied);
        var checkedKeys = new List<string>();
        var selected = PlayerPolicyAction(model, action => { checkedKeys.Add(action.Key); return Denied(action); });
        Assert.That(selected?.Key, Is.EqualTo(denyFireFour ? "FIRE" : "FIRE_IV"));
        Assert.That(selected?.Key, Is.EqualTo(eager?.Key));
        Assert.That(checkedKeys.Distinct().Count(), Is.EqualTo(checkedKeys.Count));
    }
}
