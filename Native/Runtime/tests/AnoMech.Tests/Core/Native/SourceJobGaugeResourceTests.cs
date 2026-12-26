using System.Text.Json;
using System.Text.Json.Nodes;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Gauge;

namespace AnoMech.Tests;

public sealed unsafe class SourceJobGaugeResourceTests
{
    private const string Id = "manual-gauge-resources";
    private EmbeddedJobEngine engine = null!;
    private JobGaugeManager gauge;
    private uint jobId;
    private string? profile;
    private int sequence;

    [SetUp]
    public void Start()
    {
        engine = new();
        gauge = default;
        sequence = 0;
    }

    [TearDown]
    public void Stop() => engine.Dispose();

    private JsonElement Create(string job, int level)
    {
        jobId = CombatJobCatalog.Jobs.Single(j => j.Key == job).JobId;
        profile = level == 100 ? CombatJobActionPolicy.Level100GaugeProfile(job) : null;
        return Project(engine.Dispatch(new { op = "create", id = Id, job, level }));
    }

    private JsonElement Project(JsonElement state)
    {
        fixed (JobGaugeManager* destination = &gauge)
            SourceJobGaugeMirror.Project(destination, jobId, state, localGaugeProfile: profile);
        return state;
    }

    private JsonElement Advance(double seconds) => Project(engine.Dispatch(new { op = "advance", id = Id, seconds }));

    private JsonElement Press(string action, double seconds = 3)
    {
        var result = engine.Dispatch(new { op = "press", id = Id, action, sequence = (++sequence).ToString() });
        Assert.That(result.GetProperty("accepted").GetBoolean(), Is.True, action);
        return Advance(seconds);
    }

    private static JsonObject Resource(JsonNode state, string key) =>
        state["resources"]!.AsArray().Single(r => r!["key"]!.GetValue<string>() == key)!.AsObject();

    [TestCase(90, true)] [TestCase(90, false)] [TestCase(100, true)] [TestCase(100, false)]
    public void ManualPaladinLosesBothRouteFieldsOnBreakOrTimeout(int level, bool broken)
    {
        Create("PLD", level);
        Press(level == 90 ? "REQUIESCAT" : "IMPERATOR");
        Press("CONFITEOR");
        Assert.That(gauge.Paladin.ConfiteorComboStep, Is.EqualTo(1));
        Assert.That(gauge.Paladin.ConfiteorComboTimer, Is.Positive);
        if (broken) Press("FAST_BLADE"); else Advance(27.1);
        Assert.That(gauge.Paladin.ConfiteorComboStep, Is.Zero);
        Assert.That(gauge.Paladin.ConfiteorComboTimer, Is.Zero);
    }

    [Test]
    public void ManualDeliriumCannotShowAContinuationAfterTheBuffExpires()
    {
        Create("DRK", 100);
        Press("DELIRIUM");
        Press("SCARLET_DELIRIUM");
        Assert.That(gauge.DarkKnight.DeliriumStep, Is.EqualTo(1));
        Advance(9.1);
        Assert.That(gauge.DarkKnight.DeliriumStep, Is.Zero);
    }

    [TestCase(90)] [TestCase(100)]
    public void ManualMonkTracksFurySeparatelyFromBlitzSlots(int level)
    {
        Create("MNK", level);
        Press("DRAGON_KICK");
        Press("TWIN_SNAKES");
        Press("DEMOLISH");
        Assert.That((gauge.Monk.OpoOpoStacks, gauge.Monk.RaptorStacks, gauge.Monk.CoeurlStacks), Is.EqualTo((1, 1, 2)));
        Assert.That(gauge.Monk.BeastChakra1, Is.EqualTo(BeastChakraType.None));
        Press("PERFECT_BALANCE");
        Press(level == 90 ? "BOOTSHINE" : "LEAPING_OPO");
        Assert.That(gauge.Monk.BeastChakra1, Is.EqualTo(BeastChakraType.OpoOpo));
        Assert.That((gauge.Monk.OpoOpoStacks, gauge.Monk.RaptorStacks, gauge.Monk.CoeurlStacks), Is.EqualTo((0, 1, 2)));
    }

    [TestCase(90)] [TestCase(100)]
    public void PolyglotClockNeedsEnochianButDoesNotNeedAStack(int level)
    {
        gauge.BlackMage.EnochianTimer = 1234;
        Create("BLM", level);
        Assert.That(gauge.BlackMage.EnochianTimer, Is.Zero);
        var state = Press("BLIZZARD_III");
        Assert.That(gauge.BlackMage.EnochianActive, Is.True);
        Assert.That(gauge.BlackMage.PolyglotStacks, Is.Zero);
        Assert.That(gauge.BlackMage.EnochianTimer, Is.InRange(29000, 30000));
        var disabled = JsonNode.Parse(state.GetRawText())!;
        Resource(disabled, "POLYGLOT")["enabled"] = false;
        Project(JsonSerializer.SerializeToElement(disabled));
        Assert.That(gauge.BlackMage.EnochianTimer, Is.Zero);
    }

    [TestCase(90, false)] [TestCase(90, true)]
    [TestCase(100, false)] [TestCase(100, true)]
    public void ShroudStacksEndWithCommunioOrTimeout(int level, bool timeout)
    {
        Create("RPR", level);
        Press("ARCANE_CIRCLE");
        Press("SLICE", 4);
        Press("PLENTIFUL_HARVEST");
        Press("ENSHROUD");
        Press("VOID_REAPING");
        Press("CROSS_REAPING");
        Assert.That(gauge.Reaper.LemureShroud, Is.EqualTo(3));
        Assert.That(gauge.Reaper.VoidShroud, Is.EqualTo(2));
        Assert.That(gauge.Reaper.EnshroudedTimeRemaining, Is.Positive);
        if (timeout) Advance(28);
        else Press("COMMUNIO");
        Assert.That(gauge.Reaper.LemureShroud, Is.Zero);
        Assert.That(gauge.Reaper.VoidShroud, Is.Zero);
        Assert.That(gauge.Reaper.EnshroudedTimeRemaining, Is.Zero);
    }

    [TestCase(90)] [TestCase(100)]
    public void BardSpentCodaEndsAfterFinaleAndAnyEncoreWindow(int level)
    {
        Create("BRD", level);
        Press("BURST_SHOT");
        Press("WANDERERS_MINUET");
        var ballad = Press("MAGES_BALLAD");
        var stale = JsonNode.Parse(ballad.GetRawText())!;
        Resource(stale, "ARMYS_PAEON")["remaining"] = 45;
        Resource(stale, "REPERTOIRE")["value"] = 4;
        Project(JsonSerializer.SerializeToElement(stale));
        Assert.That(gauge.Bard.SongTimer, Is.EqualTo(42000).Within(1));
        Assert.That(gauge.Bard.Repertoire, Is.Zero);
        Press("RADIANT_FINALE");
        Assert.That(gauge.Bard.SongFlags, Is.EqualTo(SongFlags.MagesBallad));
        Assert.That(gauge.Bard.RadiantFinaleCoda, Is.EqualTo(2));
        Advance(18);
        Assert.That(gauge.Bard.RadiantFinaleCoda, Is.EqualTo(level == 100 ? 2 : 0));
        Advance(11);
        Assert.That(gauge.Bard.RadiantFinaleCoda, Is.Zero);
    }

    [TestCase(90)] [TestCase(100)]
    public void HeatedShotsUseTheSheetPredecessorsWithoutChangingDamage(int level)
    {
        Create("MCH", level);
        static int Step(JsonElement state) => state.GetProperty("resources").EnumerateArray()
            .Single(r => r.GetProperty("key").GetString() == "HEAT_COMBO").GetProperty("value").GetInt32();
        Assert.That(Step(Press("HEATED_SPLIT_SHOT")), Is.EqualTo(1));
        Assert.That(BattleCharaProxy.LocalComboMarker(7411, ActionEffectEntry.ActionMarker(7411)), Is.EqualTo(2866));
        Assert.That(Step(Press("HEATED_SLUG_SHOT")), Is.EqualTo(2));
        Assert.That(BattleCharaProxy.LocalComboMarker(7412, ActionEffectEntry.ActionMarker(7412, true)), Is.EqualTo(2868));
        Assert.That(BattleCharaProxy.LocalComboMarker(7412, new(3, 0, 0, 0, 0, 0, 7412)), Is.EqualTo(7412));
        Assert.That(Step(Press("HEATED_CLEAN_SHOT")), Is.Zero);
        Press("HEATED_SPLIT_SHOT");
        Assert.That(Step(Advance(10)), Is.EqualTo(1));
    }

    [TestCase(90, 50)] [TestCase(100, 70)]
    public void QueenAndOverheatHaveIndependentFlagsAndExpiry(int level, int battery)
    {
        gauge.Machinist.TimerActive = 0x83;
        gauge.Machinist.SummonTimeRemaining = 1234;
        Create("MCH", level);
        Assert.That(gauge.Machinist.TimerActive, Is.EqualTo(0x80));
        Assert.That(gauge.Machinist.SummonTimeRemaining, Is.Zero);
        Press("AIR_ANCHOR");
        Press("CHAIN_SAW");
        if (level == 100) Press("EXCAVATOR");
        Press("HEATED_SPLIT_SHOT");
        Press("HEATED_SLUG_SHOT");
        Press("HEATED_CLEAN_SHOT");
        Assert.That(gauge.Machinist.Battery, Is.EqualTo(battery));
        Press("AUTOMATON_QUEEN");
        Assert.That(gauge.Machinist.SummonTimeRemaining, Is.EqualTo(9000).Within(1));
        Assert.That(gauge.Machinist.TimerActive, Is.EqualTo(0x82));
        Assert.That(gauge.Machinist.Battery, Is.Zero);
        Assert.That(gauge.Machinist.LastSummonBatteryPower, Is.EqualTo(battery));
        Press("BARREL_STABILIZER");
        Press("HYPERCHARGE");
        Assert.That(gauge.Machinist.TimerActive, Is.EqualTo(0x83));
        Assert.That(gauge.Machinist.OverheatTimeRemaining, Is.EqualTo(7000).Within(1));
        Assert.That(gauge.Machinist.SummonTimeRemaining, Is.EqualTo(3000).Within(1));
        Advance(3.1);
        Assert.That(gauge.Machinist.SummonTimeRemaining, Is.Zero);
        Assert.That(gauge.Machinist.TimerActive, Is.EqualTo(0x81));
        Assert.That(gauge.Machinist.OverheatTimeRemaining, Is.EqualTo(3900).Within(1));
        Advance(4.9);
        Assert.That(gauge.Machinist.OverheatTimeRemaining, Is.Zero);
        Assert.That(gauge.Machinist.LastSummonBatteryPower, Is.Zero);
        Assert.That(gauge.Machinist.TimerActive, Is.EqualTo(0x80));
        Advance(8);
        Assert.That(gauge.Machinist.TimerActive, Is.EqualTo(0x80));
    }

    [TestCase(90)] [TestCase(100)]
    public void OverdriveEndsQueenClockBeforeThePetLockoutExpires(int level)
    {
        Create("MCH", level);
        Press("AIR_ANCHOR");
        Press("CHAIN_SAW");
        Press("HEATED_SPLIT_SHOT");
        Press("HEATED_SLUG_SHOT");
        Press("HEATED_CLEAN_SHOT");
        Press("AUTOMATON_QUEEN");
        Assert.That(gauge.Machinist.SummonTimeRemaining, Is.Positive);
        Press("QUEEN_OVERDRIVE", 0.1);
        Assert.That(gauge.Machinist.SummonTimeRemaining, Is.Zero);
        Assert.That(gauge.Machinist.TimerActive & 2, Is.Zero);
        Assert.That(gauge.Machinist.LastSummonBatteryPower, Is.Zero);
    }

    [TestCase(90)] [TestCase(100)]
    public void SpendingTheLastOverheatStackEndsTheClockEarly(int level)
    {
        Create("MCH", level);
        Press("HEATED_SPLIT_SHOT", 1.6);
        Press("BARREL_STABILIZER", 1.6);
        Press("HYPERCHARGE", 1.6);
        for (var i = 0; i < 4; i++) Press("BLAZING_SHOT", 1.6);
        Assert.That(gauge.Machinist.TimerActive, Is.EqualTo(1));
        Assert.That(gauge.Machinist.OverheatTimeRemaining, Is.Positive);
        Press("BLAZING_SHOT", 1.6);
        Assert.That(gauge.Machinist.TimerActive, Is.Zero);
        Assert.That(gauge.Machinist.OverheatTimeRemaining, Is.Zero);
    }

    [TestCase(90)] [TestCase(100)]
    public void GunbreakerUsesFullDurationOfTheSelectedCombo(int level)
    {
        Create("GNB", level);
        Press("BLOODFEST");
        if (level == 100)
        {
            Press("REIGN_OF_BEASTS");
            Assert.That(gauge.Gunbreaker.AmmoComboStep, Is.EqualTo(3));
            Assert.That(gauge.Gunbreaker.MaxTimerDuration, Is.EqualTo(30000));
            Press("NOBLE_BLOOD");
            Assert.That(gauge.Gunbreaker.AmmoComboStep, Is.EqualTo(4));
            Press("LION_HEART");
            Assert.That(gauge.Gunbreaker.MaxTimerDuration, Is.Zero);
        }
        Press("GNASHING_FANG");
        Assert.That(gauge.Gunbreaker.AmmoComboStep, Is.EqualTo(1));
        Assert.That(gauge.Gunbreaker.MaxTimerDuration, Is.EqualTo(30000));
        Press("SAVAGE_CLAW");
        Assert.That(gauge.Gunbreaker.AmmoComboStep, Is.EqualTo(2));
        Press("WICKED_TALON");
        Assert.That(gauge.Gunbreaker.AmmoComboStep, Is.Zero);
        Assert.That(gauge.Gunbreaker.MaxTimerDuration, Is.Zero);
    }

    [TestCase("PLD", "PLD_CONFITEOR_COMBO_TRACKER")]
    [TestCase("DRK", "DARKSIDE")]
    [TestCase("SCH", "SERAPH_SUMMON_TIMER")]
    [TestCase("MNK", "BEAST_CHAKRA_3")]
    [TestCase("VPR", "REAWAKENED")]
    [TestCase("SMN", "ACTIVE_DEMI")]
    public void PendingEventsCannotKeepDisabledOrConsumedStatusesOnTheGauge(string job, string key)
    {
        int Timer() => job switch
        {
            "PLD" => gauge.Paladin.ConfiteorComboTimer,
            "DRK" => gauge.DarkKnight.DarksideTimer,
            "SCH" => gauge.Scholar.SeraphTimer,
            "MNK" => gauge.Monk.BlitzTimeRemaining,
            "VPR" => gauge.Viper.ReawakenedTimer,
            "SMN" => gauge.Summoner.SummonTimer,
            _ => throw new ArgumentOutOfRangeException(nameof(job)),
        };
        var state = JsonNode.Parse(Create(job, 100).GetRawText())!;
        var status = Resource(state, key);
        status["value"] = 1;
        status["remaining"] = 9.25;
        if (job == "VPR") Resource(state, "ANGUINE_TRIBUTE")["value"] = 5;
        Project(JsonSerializer.SerializeToElement(state));
        Assert.That(Timer(), Is.EqualTo(9250));
        if (job == "VPR") Assert.That(gauge.Viper.AnguineTribute, Is.EqualTo(5));
        status["enabled"] = false;
        Project(JsonSerializer.SerializeToElement(state));
        Assert.That(Timer(), Is.Zero);
        if (job == "VPR") Assert.That(gauge.Viper.AnguineTribute, Is.Zero);
        status["enabled"] = true;
        status["value"] = 0;
        Project(JsonSerializer.SerializeToElement(state));
        Assert.That(Timer(), Is.Zero);
    }

    [TestCase(90)] [TestCase(100)]
    public void LivingShadowTimerIsIndependentOfAttackCount(int level)
    {
        gauge.DarkKnight.ShadowTimer = 1234;
        Create("DRK", level);
        Assert.That(gauge.DarkKnight.ShadowTimer, Is.Zero);
        Press("HARD_SLASH");
        Press("EDGE_OF_SHADOW");
        Press("LIVING_SHADOW");
        Assert.That(gauge.DarkKnight.DarksideTimer, Is.EqualTo(24000).Within(1));
        Assert.That(gauge.DarkKnight.ShadowTimer, Is.EqualTo(19000).Within(1));
        Advance(18.5);
        Assert.That(gauge.DarkKnight.ShadowTimer, Is.EqualTo(500).Within(1));
        Advance(0.6);
        Assert.That(gauge.DarkKnight.ShadowTimer, Is.Zero);
        Assert.That(gauge.DarkKnight.DarksideTimer, Is.EqualTo(4900).Within(1));
    }

    [Test]
    public void InvalidVoidShroudCannotCommitAnEarlierSoulWrite()
    {
        var state = JsonNode.Parse(Create("RPR", 90).GetRawText())!;
        Resource(state, "SOUL")["value"] = 80;
        Resource(state, "VOID_SHROUD")["value"] = 6;
        gauge.Reaper.Soul = 20;
        Assert.Throws<InvalidOperationException>(() => Project(JsonSerializer.SerializeToElement(state)));
        Assert.That(gauge.Reaper.Soul, Is.EqualTo(20));
    }
}
