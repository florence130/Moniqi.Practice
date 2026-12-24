using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed unsafe class SourceDragoonGaugeMirrorTests
{
    private static void Apply(ref JobGaugeManager gauge, JsonElement state, string? profile = CombatDsrDragoonNativeRules.Profile90)
    { fixed (JobGaugeManager* native = &gauge) SourceJobGaugeMirror.Project(native, 22, state, dragoon90Profile: profile); }

    [TestCase(0, true, 0)] [TestCase(1, true, 2)] [TestCase(1, false, 0)]
    public void OriginalDragoonBooleanUsesTheActualNativeLifeEnum(int life, bool enabled, int expected)
    {
        var state = JsonSerializer.SerializeToElement(new { job = "DRG", level = 90,
            ruleProfile = "cn-2026.10.06-shell7.5-additions-v1", resources = new[] {
                new { key = "LIFE_OF_THE_DRAGON", value = life, enabled, remaining = life == 1 ? 9.316035d : 0 },
                new { key = "FIRSTMINDS_FOCUS", value = 2, enabled = true, remaining = 0d } } });
        var before = state.GetRawText(); var native = new JobGaugeManager();
        Apply(ref native, state);
        Assert.That(native.Dragoon.LotdState, Is.EqualTo(expected));
        Assert.That(native.Dragoon.LotdTimer, Is.EqualTo(life == 1 ? 9316 : 0));
        Assert.That(native.Dragoon.FirstmindsFocusCount, Is.EqualTo(2));
        Assert.That(state.GetRawText(), Is.EqualTo(before));
    }

    [Test]
    public void Level80LifeUsesTheActiveNativeEnumUntilExpiry()
    {
        using var engine = new EmbeddedJobEngine();
        const string id = "synced-drg-gauge";
        engine.Dispatch(new { op = "create", id, job = "DRG", level = 80, ownedParty = true, numericProfile = CombatHitSettlement.Level80 });
        Assert.That(engine.Dispatch(new { op = "press", id, action = "GEIRSKOGUL", sequence = "geir" })
            .GetProperty("accepted").GetBoolean(), Is.True);
        var native = new JobGaugeManager();
        SourceJobGaugeMirror.Project(&native, 22, engine.Dispatch(new { op = "advance", id, seconds = .8 }), synced80: true);
        Assert.That(native.Dragoon.LotdState, Is.EqualTo(2));
        Assert.That(native.Dragoon.LotdTimer, Is.Positive);
        SourceJobGaugeMirror.Project(&native, 22, engine.Dispatch(new { op = "advance", id, seconds = 21 }), synced80: true);
        Assert.That(native.Dragoon.LotdState, Is.Zero);
    }

    [Test]
    public void ActualOriginalGeirskogulAndExpiryDriveNativeLifeWithoutChangingSourceRules()
    {
        using var engine = new EmbeddedJobEngine();
        const string id = "original-drg-gauge";
        var initial = engine.Dispatch(new { op = "create", id, job = "DRG", level = 90 });
        var native = new JobGaugeManager(); Apply(ref native, initial);
        Assert.That(native.Dragoon.LotdState, Is.Zero);
        Assert.That(engine.Dispatch(new { op = "press", id, action = "GEIRSKOGUL", sequence = "actual-geir" })
            .GetProperty("accepted").GetBoolean(), Is.True);
        var active = engine.Dispatch(new { op = "advance", id, seconds = .8 });
        var before = active.GetRawText(); Apply(ref native, active);
        var life = active.GetProperty("resources").EnumerateArray().Single(r => r.GetProperty("key").GetString() == "LIFE_OF_THE_DRAGON");
        Assert.That(life.GetProperty("value").GetInt32(), Is.EqualTo(1));
        Assert.That(native.Dragoon.LotdState, Is.EqualTo(2));
        Assert.That(native.Dragoon.LotdTimer, Is.EqualTo((int)Math.Floor(life.GetProperty("remaining").GetDouble() * 1000)));
        Assert.That(active.GetRawText(), Is.EqualTo(before));
        var expired = engine.Dispatch(new { op = "advance", id, seconds = 20 }); Apply(ref native, expired);
        Assert.That(native.Dragoon.LotdState, Is.Zero);
        Assert.That(native.Dragoon.LotdTimer, Is.Zero);
    }

    [TestCase(70)] [TestCase(80)] [TestCase(100)]
    public void UnownedNon90SnapshotsRemainRejectedWithoutPartialNativeMutation(int level)
    {
        var state = JsonSerializer.SerializeToElement(new { job = "DRG", level,
            ruleProfile = "cn-2026.10.06-shell7.5-additions-v1", resources = Array.Empty<object>() });
        var native = new JobGaugeManager(); native.Dragoon.LotdState = 7; native.Dragoon.LotdTimer = 123;
        Assert.Throws<InvalidOperationException>(() => Apply(ref native, state));
        Assert.That(native.Dragoon.LotdState, Is.EqualTo(7));
        Assert.That(native.Dragoon.LotdTimer, Is.EqualTo(123));
    }
    [Test]
    public void UnselectedDragoon90KeepsItsPreviousGaugeProjection()
    {
        using var engine = new EmbeddedJobEngine();
        const string id = "unselected-drg-gauge";
        engine.Dispatch(new { op = "create", id, job = "DRG", level = 90 });
        Assert.That(engine.Dispatch(new { op = "press", id, action = "GEIRSKOGUL", sequence = "geir" })
            .GetProperty("accepted").GetBoolean(), Is.True);
        var state = engine.Dispatch(new { op = "advance", id, seconds = .8 });
        var native = new JobGaugeManager(); Apply(ref native, state, null);
        Assert.That(native.Dragoon.LotdState, Is.EqualTo(1));
        var previousTimer = native.Dragoon.LotdTimer;
        Apply(ref native, state);
        Assert.That(native.Dragoon.LotdState, Is.EqualTo(2));
        Assert.That(native.Dragoon.LotdTimer, Is.EqualTo(previousTimer));
    }

    [Test]
    public void UnknownDragoonProfileFailsBeforeAnyNativeMutation()
    {
        var state = JsonSerializer.SerializeToElement(new { job = "DRG", level = 90,
            ruleProfile = "cn-2026.10.06-shell7.5-additions-v1", resources = Array.Empty<object>() });
        var native = new JobGaugeManager(); native.Dragoon.LotdState = 7;
        Assert.Throws<InvalidOperationException>(() => Apply(ref native, state, "unknown"));
        Assert.That(native.Dragoon.LotdState, Is.EqualTo(7));
    }

}
