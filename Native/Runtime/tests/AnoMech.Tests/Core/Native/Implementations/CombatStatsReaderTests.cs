using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Component.Text;
using FFXIVClientStructs.STD;

namespace AnoMech.Tests.Core.Native.Implementations;

public unsafe class CombatStatsReaderTests
{
    [Test]
    public void DefenseReadsPinnedTypedAttributeFieldsRatherThanWeaponDamageOrDerivedValues()
    {
        Assert.That((int)PlayerAttribute.Defense, Is.EqualTo(21));
        Assert.That((int)PlayerAttribute.MagicDefense, Is.EqualTo(24));
        var state = new PlayerState();
        Assert.That(state.Attributes.Length, Is.EqualTo(74));
        state.Attributes[(int)PlayerAttribute.Defense] = 1234;
        state.Attributes[(int)PlayerAttribute.MagicDefense] = 5678;
        state.Attributes[(int)PlayerAttribute.PhysicalDamage] = 99999;
        state.Attributes[(int)PlayerAttribute.MagicDamage] = 88888;
        Assert.That(CombatStatsReader.TryCopyDefenses(state.Attributes, out var physical, out var magical, out _), Is.True);
        Assert.That(physical, Is.EqualTo(1234)); Assert.That(magical, Is.EqualTo(5678));
    }

    [Test]
    public void DefenseBoundsPreserveActualZeroAndKeepInvalidOrAbsentFieldsUnknown()
    {
        var attributes = new int[74];
        Assert.That(CombatStatsReader.TryCopyDefenses(attributes, out var physical, out var magical, out _), Is.True);
        Assert.That(physical, Is.Zero); Assert.That(magical, Is.Zero);
        attributes[(int)PlayerAttribute.Defense] = -1; attributes[(int)PlayerAttribute.MagicDefense] = 2345;
        Assert.That(CombatStatsReader.TryCopyDefenses(attributes, out physical, out magical, out _), Is.False);
        Assert.That(physical, Is.Null); Assert.That(magical, Is.EqualTo(2345));
        attributes[(int)PlayerAttribute.Defense] = 100000; attributes[(int)PlayerAttribute.MagicDefense] = 100001;
        Assert.That(CombatStatsReader.TryCopyDefenses(attributes, out physical, out magical, out _), Is.False);
        Assert.That(physical, Is.EqualTo(100000)); Assert.That(magical, Is.Null);
        Assert.That(CombatStatsReader.TryCopyDefenses(attributes.AsSpan(0, 24), out physical, out magical, out _), Is.False);
        Assert.That(physical, Is.Null); Assert.That(magical, Is.Null);
    }

    [Test]
    public void HistoricalSnapshotMissingDefenseDoesNotDeserializeAsZeroOrProjectedDefense()
    {
        var legacy = System.Text.Json.JsonSerializer.Deserialize<CombatStatsSnapshot>("{\"EntityId\":7}")!;
        Assert.That(legacy.PhysicalDefense, Is.Null); Assert.That(legacy.MagicalDefense, Is.Null);
        Assert.That(legacy.DefenseSource, Is.Empty);
        var current = legacy with { PhysicalDefense = 1234, MagicalDefense = 5678, DefenseSource = "actual current native fixture" };
        var roundtrip = System.Text.Json.JsonSerializer.Deserialize<CombatStatsSnapshot>(System.Text.Json.JsonSerializer.Serialize(current))!;
        Assert.That(roundtrip.PhysicalDefense, Is.EqualTo(1234)); Assert.That(roundtrip.MagicalDefense, Is.EqualTo(5678));
    }

    [Test]
    public void MacroNumbersUseOneBasedIndicesAndActualIntegerValues()
    {
        var entries = stackalloc TextParameter[128];
        var map = stackalloc TextParameter*[128];
        for (var i = 0; i < 128; i++) { map[i] = &entries[i]; entries[i].Type = TextParameterType.Uninitialized; }
        entries[67] = new() { Type = TextParameterType.Integer, IntValue = 28 };
        entries[71] = new() { Type = TextParameterType.Integer, IntValue = 90 };
        var globals = new StdDeque<TextParameter> { Map = map, MapSize = 128, MySize = 110 };
        Assert.That(CombatStatsReader.TryCopyGlobalNumber(in globals, 68, out var job, out _), Is.True);
        Assert.That(job, Is.EqualTo(28));
        Assert.That(CombatStatsReader.TryCopyGlobalNumber(in globals, 72, out var level, out _), Is.True);
        Assert.That(level, Is.EqualTo(90));
        Assert.That(CombatStatsReader.TryCopyGlobalNumber(in globals, 67, out _, out _), Is.False);
        entries[67].IntValue = -1;
        Assert.That(CombatStatsReader.TryCopyGlobalNumber(in globals, 68, out var bits, out _), Is.True);
        Assert.That(bits, Is.EqualTo(uint.MaxValue));
    }

    [Test]
    public void MacroNumbersRespectWrappedDequeOriginAndRejectNonInteger()
    {
        var entries = stackalloc TextParameter[8]; var map = stackalloc TextParameter*[8];
        for (var i = 0; i < 8; i++) { map[i] = &entries[i]; entries[i].Type = TextParameterType.Uninitialized; }
        entries[0] = new() { Type = TextParameterType.Integer, IntValue = 42 };
        var globals = new StdDeque<TextParameter> { Map = map, MapSize = 8, MySize = 2, MyOff = 7 };
        Assert.That(CombatStatsReader.TryCopyGlobalNumber(in globals, 2, out var value, out _), Is.True);
        Assert.That(value, Is.EqualTo(42));
        entries[0].Type = TextParameterType.String;
        Assert.That(CombatStatsReader.TryCopyGlobalNumber(in globals, 2, out _, out _), Is.False);
    }

    [Test]
    public void InvalidMacroDequeAndMissingParametersFailWithoutFallback()
    {
        var entries = stackalloc TextParameter[8]; var map = stackalloc TextParameter*[8];
        for (var i = 0; i < 8; i++) map[i] = null;
        var globals = new StdDeque<TextParameter> { Map = map, MapSize = 8, MySize = 4 };
        foreach (var index in new[] { 0, -1, 5, 257 }) Assert.That(CombatStatsReader.TryCopyGlobalNumber(in globals, index, out _, out _), Is.False);
        Assert.That(CombatStatsReader.TryCopyGlobalNumber(in globals, 1, out _, out _), Is.False);
        map[0] = entries; globals.MapSize = 7;
        Assert.That(CombatStatsReader.TryCopyGlobalNumber(in globals, 1, out _, out _), Is.False);
        globals.MapSize = 8; globals.MyOff = ulong.MaxValue;
        Assert.That(CombatStatsReader.TryCopyGlobalNumber(in globals, 2, out _, out _), Is.False);
    }
}
