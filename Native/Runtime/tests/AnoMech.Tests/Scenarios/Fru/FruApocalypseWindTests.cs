using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruApocalypseWindTests
{
    [TestCase(123799, 52458, 0, false)]
    [TestCase(124300, 52458, 0, true)]
    [TestCase(126600, 52458, 75000, false)]
    [TestCase(128900, 54100, 0, true)]
    [TestCase(128900, 0, 0, false)]
    [TestCase(129000, 54100, 0, false)]
    public void EastBaitReturnsBeforeSecondWater(int milliseconds, int hp, int shield, bool expected)
    {
        Assert.That(FruPartyCombat.NeedsApocalypseWind(EdenPhase.Oracle, milliseconds, (uint)hp, (uint)shield, 164271), Is.EqualTo(expected));
        Assert.That(FruPartyCombat.NeedsApocalypseWind(EdenPhase.Both, milliseconds, (uint)hp, (uint)shield, 164271), Is.False);
    }

    [TestCase(23u)]
    [TestCase(31u)]
    public void RangedReplacementsCanUseSecondWind(uint job)
    {
        var wind = new FruPartyProfile.Input(124300, PartyRole.PhysRangedDps, 7541, -7, 0);
        Assert.That(FruPartyCombat.AcceptsAlternateRecording(wind, job), Is.True);
        Assert.That(FruPartyCombat.AcceptsAlternateRecording(wind with { Action = 16015 }, job), Is.False);
    }
}
