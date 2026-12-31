using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruRecordingWindowTests
{
    private const int DefaultWindow = 923;

    [TestCase(EdenPhase.Usurper, PartyRole.MeleeDpsB, 24385u, 5500)]
    [TestCase(EdenPhase.Oracle, PartyRole.MeleeDpsB, 24385u, 13000)]
    [TestCase(EdenPhase.Both, PartyRole.MeleeDpsB, 24385u, 13000)]
    [TestCase(EdenPhase.Pandora, PartyRole.MeleeDpsB, 24385u, 13000)]
    [TestCase(EdenPhase.Usurper, PartyRole.MeleeDpsB, 24394u, 5500)]
    [TestCase(EdenPhase.Oracle, PartyRole.MeleeDpsB, 24394u, 15000)]
    [TestCase(EdenPhase.Both, PartyRole.MeleeDpsB, 24394u, 15000)]
    [TestCase(EdenPhase.Pandora, PartyRole.MeleeDpsB, 24394u, 5500)]
    [TestCase(EdenPhase.Usurper, PartyRole.MeleeDpsA, 36960u, 12000)]
    [TestCase(EdenPhase.Oracle, PartyRole.PhysRangedDps, 15999u, 5500)]
    [TestCase(EdenPhase.Pandora, PartyRole.PhysRangedDps, 16002u, 5500)]
    [TestCase(EdenPhase.Both, PartyRole.MainTank, 36932u, 5500)]
    [TestCase(EdenPhase.Ice, PartyRole.MeleeDpsB, 24385u, DefaultWindow)]
    [TestCase(EdenPhase.Usurper, PartyRole.MeleeDpsB, 36960u, DefaultWindow)]
    [TestCase(EdenPhase.Pandora, PartyRole.PhysRangedDps, 16003u, DefaultWindow)]
    [TestCase(EdenPhase.Both, PartyRole.OffTank, 36932u, DefaultWindow)]
    [TestCase(null, PartyRole.MainTank, 36932u, DefaultWindow)]
    public void OnlyMatchingAssignmentsOverrideTheExistingWindow(EdenPhase? phase, PartyRole rotation, uint action, int expected)
    {
        Assert.That(FruPartyCombat.AssignedRetryMs(phase, rotation, action, DefaultWindow), Is.EqualTo(expected));
    }
}
