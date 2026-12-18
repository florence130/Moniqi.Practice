using AnoMech.Core.Native.Implementations;
using FFXIVClientStructs.FFXIV.Client.UI.Arrays;

namespace AnoMech.Tests;

public sealed class PartyEnmityRowsTests
{
    [Test]
    public void NativeOrderIsIndependentOfSeatsAndRestoredAfterEachUpdate()
    {
        var data = new PartyListNumberArray { PartyListCount = 4, EnmityLeaderIndex = -1, HideEnmityLeader = true };
        var rows = new PartyEnmityRows();
        for (var i = 0; i < 4; i++) data.PartyMembers[i].EntityId = (uint)(20 + i);
        data.PartyMembers[0].EnmityLevel = 5;
        data.PartyMembers[0].EnmityPercent = 38;
        rows.Apply(ref data, [22, 20, 23]);
        Assert.That(data.EnmityLeaderIndex, Is.EqualTo(2));
        Assert.That(data.HideEnmityLeader, Is.False);
        Assert.That(data.PartyMembers[2].EnmityPercent, Is.EqualTo(100));
        Assert.That(data.PartyMembers[0].EnmityPercent, Is.Zero);
        Assert.That(data.PartyMembers[..4].ToArray().Select(row => row.EnmityLevel), Is.EqualTo(new[] { 2, 0, 1, 3 }));
        rows.Restore(ref data);
        Assert.That(data.EnmityLeaderIndex, Is.EqualTo(-1));
        Assert.That(data.HideEnmityLeader, Is.True);
        Assert.That(data.PartyMembers[0].EnmityLevel, Is.EqualTo(5));
        Assert.That(data.PartyMembers[0].EnmityPercent, Is.EqualTo(38));
        Assert.That(data.PartyMembers[2].EnmityPercent, Is.Zero);
        rows.Apply(ref data, [99, 22]);
        Assert.That(data.EnmityLeaderIndex, Is.EqualTo(-1));
        Assert.That(data.PartyMembers[0].EnmityLevel, Is.EqualTo(5));
    }
}
