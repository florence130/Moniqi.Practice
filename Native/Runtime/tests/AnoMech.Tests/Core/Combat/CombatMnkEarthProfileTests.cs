using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class CombatMnkEarthProfileTests
{
    private static JsonElement Action(EmbeddedJobEngine engine, string id, string key) =>
        engine.Dispatch(new { op = "actions", id }).GetProperty("actions").EnumerateArray()
            .Single(a => a.GetProperty("key").GetString() == key);

    [TestCase(70)]
    [TestCase(80)]
    [TestCase(90)]
    public void OwnedCorrectionDoesNotMutateSharedSkillsOrOriginalCooldowns(int level)
    {
        using var engine = new EmbeddedJobEngine();
        engine.Dispatch(new { op = "create", id = "owned", job = "MNK", level, ownedMnkEarth = true });
        engine.Dispatch(new { op = "create", id = "original", job = "MNK", level });
        var original = Action(engine, "original", "RIDDLE_OF_EARTH");
        var owned = Action(engine, "owned", "RIDDLE_OF_EARTH");
        Assert.That(original.GetProperty("healingPotency").GetDecimal(), Is.EqualTo(100));
        Assert.That(owned.GetProperty("healingPotency").GetDecimal(), Is.Zero);
        Assert.That(owned.GetProperty("availability").GetRawText(),
            Is.EqualTo(original.GetProperty("availability").GetRawText()));
        Assert.That(Action(engine, "owned", "SECOND_WIND").GetProperty("healingPotency").GetDecimal(),
            Is.EqualTo(Action(engine, "original", "SECOND_WIND").GetProperty("healingPotency").GetDecimal()));
        var ownedPress = engine.Dispatch(new { op = "press", id = "owned", action = "RIDDLE_OF_EARTH", sequence = "riddle" });
        var originalPress = engine.Dispatch(new { op = "press", id = "original", action = "RIDDLE_OF_EARTH", sequence = "riddle" });
        Assert.That(ownedPress.GetProperty("accepted").GetBoolean(), Is.True);
        Assert.That(originalPress.GetProperty("accepted").GetBoolean(), Is.True);
        var ownedState = engine.Dispatch(new { op = "advance", id = "owned", seconds = .1 });
        var originalState = engine.Dispatch(new { op = "advance", id = "original", seconds = .1 });
        Assert.That(ownedState.GetProperty("cooldowns").GetRawText(),
            Is.EqualTo(originalState.GetProperty("cooldowns").GetRawText()));
        Assert.That(ownedPress.GetProperty("state").GetProperty("events").EnumerateArray()
            .Concat(ownedState.GetProperty("events").EnumerateArray()).Any(e => e.GetProperty("kind").GetString() == "healing"), Is.False);
        Assert.That(originalPress.GetProperty("state").GetProperty("events").EnumerateArray()
            .Concat(originalState.GetProperty("events").EnumerateArray()).Any(e => e.GetProperty("kind").GetString() == "healing"), Is.True);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Level100RetainsExplicitOriginalSourceBehavior(bool requestOwnedCorrection)
    {
        using var engine = new EmbeddedJobEngine();
        engine.Dispatch(new { op = "create", id = "native90", job = "MNK", level = 90, ownedMnkEarth = true });
        engine.Dispatch(new { op = "create", id = "source100", job = "MNK", level = 100, ownedMnkEarth = requestOwnedCorrection });
        Assert.That(Action(engine, "source100", "RIDDLE_OF_EARTH").GetProperty("healingPotency").GetDecimal(), Is.EqualTo(100));
        Assert.That(Action(engine, "native90", "RIDDLE_OF_EARTH").GetProperty("healingPotency").GetDecimal(), Is.Zero);
    }

    [Test]
    public void RawNativeCatalogDoesNotGainAnUnscopedEarthStatusMapping()
    {
        var raw = CombatJobNativeData.LoadEmbedded();
        Assert.That(raw.Status("MNK", "RIDDLE_OF_EARTH"), Is.Null);
        Assert.That(raw.Status("MNK", "EARTHS_RESOLVE"), Is.Null);
    }
}
