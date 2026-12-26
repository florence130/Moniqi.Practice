using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using Lumina;
using Lumina.Data;
using Lumina.Excel.Sheets;

namespace AnoMech.Tests;

public sealed class RoomEmoteTests
{
    [Test]
    public void PoseCapabilityBindsOnlyWhenTheLoadedSdkProvidesIt()
    {
        var api = typeof(FFXIVClientStructs.FFXIV.Client.Game.Control.EmoteController);
        var signature = api.GetMethods().Any(m => m.Name == "SetPose" && !m.IsStatic &&
            m.GetParameters() is [var type, var index, var option] && type.ParameterType.IsEnum &&
            index.ParameterType == typeof(byte) && option.ParameterType.IsPointer);
        Assert.That(BattleCharas.HasRoomPoseSetter, Is.EqualTo(signature));
    }

    [Test, Category("InstalledClientIntegration")]
    public void InstalledCnRowsSeparateGesturesLoopsExpressionsAndPoses()
    {
        var path = Environment.GetEnvironmentVariable("MONIQI_INSTALLED_CN_SQPACK");
        if (!Directory.Exists(path)) Assert.Ignore("Set MONIQI_INSTALLED_CN_SQPACK for emote validation.");
        using var data = new Lumina.GameData(path!, new LuminaOptions { DefaultExcelLanguage = Language.ChineseSimplified });
        var catalog = new RoomEmoteCatalog(data.GetExcelSheet<Emote>()!);
        Assert.That(catalog.NeutralExpression, Is.EqualTo(68));
        Assert.That(catalog.Resolve(CharacterModes.Normal, 0, 5, [0, 694, 605], out var slot),
            Is.EqualTo(new RoomEmotes(0, 0, 69, 5)));
        Assert.That(slot, Is.EqualTo(1));
        Assert.That(catalog.Resolve(CharacterModes.Normal, 0, 0, [0, 696, 604], out _),
            Is.EqualTo(new RoomEmotes(0, 0, 0, 7)));
        Assert.That(catalog.Resolve(CharacterModes.Normal, 0, 0, [700], out _),
            Is.EqualTo(new RoomEmotes(0, 0, 0, 11)));
        var seated = new RoomEmotes(52, 97, 69, 7);
        Assert.That(catalog.Resolve(CharacterModes.InPositionLoop, 1, 7, [3136, 656, 605], out _), Is.EqualTo(seated));
        Assert.That(catalog.Supports(seated), Is.True);
        Assert.That(catalog.EndOf(52), Is.EqualTo(53));
        Assert.That(catalog.EndOf(50), Is.EqualTo(51));
        Assert.That(catalog.Resolve(CharacterModes.Normal, 0, 0, [3123], out _).Pose, Is.EqualTo(91));
        foreach (ushort id in new ushort[] { 569, 570 })
            Assert.That(catalog.Resolve(CharacterModes.EmoteLoop, 4, 101, [id], out _),
                Is.EqualTo(new RoomEmotes(101, 0, 0, 0)));
        Assert.That(catalog.Resolve(CharacterModes.EmoteLoop, 4, 0, [], out _).Loop, Is.EqualTo(101));
        Assert.That(catalog.Resolve(CharacterModes.Normal, 0, 5, [644, 655, 7344, 8063, 65535], out _), Is.EqualTo(default(RoomEmotes)));
        foreach (var invalid in new RoomEmotes[] { new(694, 0, 0, 0), new(53, 0, 0, 0), new(0, 97, 0, 0),
            new(0, 0, 5, 0), new(101, 91, 0, 0), new(0, 0, 0, 69), new(0, 0, 0, 237), new(0, 0, 0, ushort.MaxValue) })
            Assert.That(catalog.Supports(invalid), Is.False, invalid.ToString());
    }
}
