using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class SourceRecastMirrorRecoveryTests
{
    private const string Session = "recast-recovery";
    private EmbeddedJobEngine engine = null!;

    [SetUp] public void Start() => engine = new();
    [TearDown] public void End() => engine.Dispose();

    private JsonElement Press(string action, string sequence)
    {
        var result = engine.Dispatch(new { op = "press", id = Session, action, sequence });
        Assert.That(result.GetProperty("accepted").GetBoolean(), Is.True, sequence);
        return result.GetProperty("state");
    }

    private JsonElement Advance(double seconds) => engine.Dispatch(new { op = "advance", id = Session, seconds });

    private static JsonElement Cooldown(JsonElement state, string key) => state.GetProperty("cooldowns")
        .EnumerateArray().Single(row => row.GetProperty("key").ValueEquals(key));

    [TestCase(90)]
    [TestCase(100)]
    public void ConsolationTracksItsTwoChargesSeparatelyFromTheCommandLock(int level)
    {
        engine.Dispatch(new { op = "create", id = Session, job = "SCH", level });
        var action = engine.Dispatch(new { op = "actions", id = Session }).GetProperty("actions")
            .EnumerateArray().Single(row => row.GetProperty("key").ValueEquals("CONSOLATION"));
        var button = new CombatJobModelAction("CONSOLATION", action.GetProperty("id").GetUInt32(), false, 0, 1, 0, default,
            Kind: "ability", CooldownKey: action.GetProperty("cdName").GetString(),
            SecondaryCooldownKey: action.GetProperty("secondaryCdName").GetString());
        // CN action 16546 has sheet groups 11/71, exposed as native indices 10/70.
        var (bindings, warnings) = SourceRecastMirror.Bind([button],
            id => id == 16546 ? new NativeRecastGroups(10, 70, 2, 2) : null, party100: level == 100);
        var destination = new RecastDetail[80];
        void Check(JsonElement state, float elapsed, float lockElapsed, bool full = false)
        {
            var plan = SourceRecastMirror.Project(28, state, bindings, destination, warnings, party100: level == 100);
            Assert.That(plan.Unsupported, Is.Empty);
            Assert.That(plan.Mapped, Is.EquivalentTo(new[] { 10, 70 }));
            SourceRecastMirror.ApplyFixture(destination, plan);
            Assert.That(destination[10].IsActive, Is.EqualTo(!full));
            Assert.That(destination[10].Total, Is.EqualTo(full ? 0 : 60));
            Assert.That(destination[10].Elapsed, Is.EqualTo(elapsed).Within(.00001));
            Assert.That(destination[70].IsActive, Is.EqualTo(lockElapsed > 0));
            Assert.That(destination[70].Total, Is.EqualTo(lockElapsed > 0 ? 1 : 0));
            Assert.That(destination[70].Elapsed, Is.EqualTo(lockElapsed).Within(.00001));
        }

        Press("SUMMON_SERAPH", "summon");
        Advance(1);
        Press("CONSOLATION", "first");
        Check(Advance(.25), 30.25f, .25f);
        Check(Advance(.75), 31, 0);
        Press("CONSOLATION", "second");
        Check(Advance(.25), 1.25f, .25f);
        Check(Advance(28.75), 30, 0);
        Check(Advance(30), 0, 0, full: true);
    }

    [TestCase(90)]
    [TestCase(100)]
    public void ImmediateSoulSliceAfterSplitTickRecoveryKeepsRecastAndGcdActive(int level)
    {
        engine.Dispatch(new { op = "create", id = Session, job = "RPR", level });
        Press("SOUL_SLICE", "first");
        Advance(3);
        Press("SOUL_SLICE", "second");
        Advance(26.9999995);
        var state = Press("SOUL_SLICE", "recovered");
        var row = Cooldown(state, "cd_SOUL_SLICE");
        Assert.That(row.GetProperty("stacks").GetInt32(), Is.Zero);
        Assert.That(row.GetProperty("nextStack").GetDouble(), Is.GreaterThan(30));
        SourceRecastBinding[] bindings = [new(24380, "cd_SOUL_SLICE", 8, 2, 2), new(24380, "cd_GCD", 57, 1, 1)];
        var plan = SourceRecastMirror.Project(39, state, bindings, new RecastDetail[80], party100: level == 100);
        Assert.That(plan.After[8].IsActive, Is.True);
        Assert.That(plan.After[8].Elapsed, Is.Zero);
        Assert.That(plan.After[57].IsActive, Is.True);
        var later = SourceRecastMirror.Project(39, Advance(1), bindings, plan.After, party100: level == 100);
        Assert.That(later.After[8].Elapsed, Is.EqualTo(1).Within(.00001));
        Assert.That(later.After[57].Elapsed, Is.EqualTo(1).Within(.00001));
    }

    [TestCase(90, 2)]
    [TestCase(100, 3)]
    public void EssentialDignityDoesNotRoundUpBeforeTheLevelSpecificLastCharge(int level, int charges)
    {
        engine.Dispatch(new { op = "create", id = Session, job = "AST", level });
        Press("ESSENTIAL_DIGNITY", "heal");
        Advance(10);
        var state = Advance(29.9999985);
        var row = Cooldown(state, "cd_ESSENTIAL_DIGNITY");
        Assert.That(row.GetProperty("stacks").GetInt32(), Is.EqualTo(charges - 1));
        Assert.That(row.GetProperty("nextStack").GetDouble(), Is.Positive);
        SourceRecastBinding[] bindings = [new(3614, "cd_ESSENTIAL_DIGNITY", 10, charges, 3)];
        var plan = SourceRecastMirror.Project(33, state, bindings, new RecastDetail[80], party100: level == 100);
        Assert.That(plan.After[10].IsActive, Is.True);
        Assert.That(plan.After[10].Total, Is.EqualTo(120));
        Assert.That(plan.After[10].Elapsed, Is.EqualTo(MathF.BitDecrement(charges * 40f)));
        var ready = SourceRecastMirror.Project(33, Advance(.0000015), bindings, plan.After, party100: level == 100);
        Assert.That(ready.After[10].IsActive, Is.False);
        Assert.That(ready.After[10].Total, Is.Zero);
        Assert.That(ready.After[10].Elapsed, Is.Zero);
    }

    [Test]
    public void RemainingTimeOutsideTheSourceToleranceIsStillRejected()
    {
        var state = JsonSerializer.SerializeToElement(new
        {
            job = "RPR", level = 90, ruleProfile = "cn-2026.10.06-shell7.5-additions-v1",
            cooldowns = new[] { new { key = "cd_SOUL_SLICE", currentStackCd = 30, maxStacks = 2, stacks = 0, value = 0, nextStack = 30.001 } }
        });
        Assert.Throws<InvalidOperationException>(() => SourceRecastMirror.Project(39, state,
            [new(24380, "cd_SOUL_SLICE", 8, 2, 2)], new RecastDetail[80]));
    }
}
