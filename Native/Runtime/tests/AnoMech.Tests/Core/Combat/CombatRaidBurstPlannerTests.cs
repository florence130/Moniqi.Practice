using AnoMech.Core.Combat;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Core.Game.Party;
namespace AnoMech.Tests;
public sealed class CombatRaidBurstPlannerTests
{
    [TestCase(14, 45, 25, 30, true)]
    [TestCase(14, 50, 25, 30, false)] // A second gauge-funded use remains.
    [TestCase(14, 50, null, 30, true)]
    [TestCase(14, 50, null, 12, false)] // The original disappears before Wildfire.
    [TestCase(14, 45, 10, 30, false)] // Spend the charge before it expires.
    [TestCase(14, 95, null, 30, false)]
    [TestCase(25, 50, null, 45, false)]
    public void MachinistReservesOnlyItsLastAvailableHeatWindow(int wildfire, int heat, int? freeCharge, int horizon, bool hold) =>
        Assert.That(CombatJobActionPolicy.ReserveHypercharge(wildfire, heat, freeCharge, horizon), Is.EqualTo(hold));

    [Test]
    public void ASecondArenaCanUseTheSameBurstClockAcrossUntargetableTransitions()
    {
        var profile = FruPartyProfile.Instance;
        static byte? BardParty(PartyRole seat) => seat == PartyRole.PhysRangedDps ? (byte)23 : FruRecordedParty.JobFor(seat);
        var joint = profile.PartyBurstWindows(EdenPhase.Both, profile.Inputs(EdenPhase.Both), BardParty);
        Assert.That(joint[0], Is.EqualTo(26.785f).Within(.001));
        Assert.That(joint[1], Is.EqualTo(250.412f).Within(.001));
        var nearTransition = CombatRaidBurstPlanner.WindowState(joint, 152);
        Assert.That(CombatRaidBurstPlanner.ReserveForWindow(nearTransition, 120), Is.True);
        Assert.That(CombatRaidBurstPlanner.ReserveForWindow(nearTransition, 60), Is.False);
        var inputs = profile.Inputs(EdenPhase.Pandora);
        var final = profile.PartyBurstWindows(EdenPhase.Pandora, inputs, BardParty);
        var dancer = profile.PartyBurstWindows(EdenPhase.Pandora, inputs, seat => FruRecordedParty.JobFor(seat));
        Assert.That(dancer, Is.EqualTo(new[] { 5.302f, 125.611f, 246.926f }).Within(.001));
        Assert.That(final, Is.EqualTo(new[] { 5.302f, 126.503f, 247.195f }).Within(.001));
        Assert.That(CombatRaidBurstPlanner.ReserveForWindow(CombatRaidBurstPlanner.WindowState(final, 6), 120), Is.False);
        Assert.That(CombatRaidBurstPlanner.ReserveForWindow(CombatRaidBurstPlanner.WindowState(final, 265), 120), Is.False);
    }

    [TestCase((byte)27)]
    [TestCase((byte)42)]
    [TestCase((byte)25)]
    public void ReplacedCasterContributesOnlyAnAvailablePartyBuff(byte caster)
    {
        var profile = FruPartyProfile.Instance;
        var times = profile.PartyBurstWindows(EdenPhase.Pandora,
            [new(12000, PartyRole.CasterDps, 7520, 0, 0), new(30000, PartyRole.CasterDps, 7521, 0, 0)],
            seat => seat == PartyRole.CasterDps ? caster : FruRecordedParty.JobFor(seat));
        Assert.That(times, Is.EqualTo(caster == 25 ? Array.Empty<float>() : new[] { 12f }));
    }

    [TestCase(PartyRole.MeleeDpsA, (byte)20, 36957u, true)]
    [TestCase(PartyRole.MeleeDpsA, (byte)22, 36957u, true)]
    [TestCase(PartyRole.MeleeDpsA, (byte)34, 36957u, false)]
    [TestCase(PartyRole.ShieldHealer, (byte)33, 7436u, true)]
    [TestCase(PartyRole.ShieldHealer, (byte)40, 7436u, false)]
    public void ReplacedMeleeAndHealerSeatsContributeBurstAnchorOnlyForTeamBuffProviders(
        PartyRole seat, byte job, uint recordedAnchor, bool expected)
    {
        var profile = FruPartyProfile.Instance;
        var times = profile.PartyBurstWindows(EdenPhase.Pandora,
            [new(12000, seat, recordedAnchor, 0, 0)],
            s => s == seat ? job : FruRecordedParty.JobFor(s));
        Assert.That(times, Is.EqualTo(expected ? new[] { 12f } : System.Array.Empty<float>()));
    }

    [Test] public void FreshRaidUsesOneOpening() => Assert.That(CombatRaidBurstPlanner.First(217.78, [0,0,0,0]), Is.EqualTo(2.5));
    [Test] public void CarriedCooldownsAlignWithoutLosingUses() => Assert.That(CombatRaidBurstPlanner.First(217.78, [10,30,70,65]), Is.EqualTo(70));
    [Test] public void LateOutlierCannotCostThreeProvidersAUse() => Assert.That(CombatRaidBurstPlanner.First(217.78, [0,0,0,100]), Is.EqualTo(2.5));
    [Test] public void FutureReadyTimeIsNotReplacedByReferenceTimestamp() => Assert.That(CombatRaidBurstPlanner.First(217.78, [110,120,130,140]), Is.EqualTo(140));
    [Test] public void NoLegalUseReturnsNoAnchor() => Assert.That(CombatRaidBurstPlanner.First(10, [11,20]), Is.EqualTo(double.PositiveInfinity));
}
