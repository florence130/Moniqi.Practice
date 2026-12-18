using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Scenarios.Fru.Encounter;
using static AnoMech.Scenarios.Fru.Encounter.FruDragoonPlayer;

namespace AnoMech.Tests;

public sealed class EdenDragoonHighJumpTests
{
    private static uint Choose(double remaining, double? jump = 0, bool mirage = false, bool canJump = true,
        double? lance = 35, double? geir = 36, uint combo = 16479) =>
        ClientCombatRuntime.PandoraFocusWeave(Window(EdenPhase.Pandora, false, null, null), combo,
            remaining, jump, mirage, canJump, lance, geir);

    [Test]
    public void AdvanceHighJumpAfterRaidenOnlyBetweenBursts()
    {
        // Pull 2411, 05:02:51.683. High Jump was ready but went out at 05:02:54.523.
        Assert.That(Choose(1.726), Is.EqualTo(16478u));
        // 05:00:17.519 looked similar, but Lance and Geirskogul were about to return.
        Assert.That(Choose(1.822, lance: 1.39, geir: 3.87), Is.EqualTo(25773u));
        Assert.That(Choose(1.8, lance: null), Is.EqualTo(25773u));
        Assert.That(Choose(1.8, geir: 4), Is.EqualTo(25773u));
    }

    [Test]
    public void ShortSecondSlotAfterHighJumpUsesMirageThenReturnsToWind()
    {
        Assert.That(Choose(.81, jump: 29, mirage: true), Is.EqualTo(7399u));
        Assert.That(Choose(1.8, jump: 26, combo: 36954), Is.EqualTo(25773u));
        Assert.That(Choose(.81, jump: 27, mirage: true), Is.EqualTo(25773u));
        Assert.That(Choose(.81, jump: 29, mirage: false), Is.EqualTo(25773u));
    }

    [Test]
    public void KeepWindForTightWeavesPendingMirageOrUncertainCooldown()
    {
        Assert.That(Choose(1.6), Is.EqualTo(25773u));
        Assert.That(Choose(1.8, mirage: true), Is.EqualTo(25773u));
        Assert.That(Choose(1.8, jump: .01), Is.EqualTo(25773u));
        Assert.That(Choose(1.8, jump: null), Is.EqualTo(25773u));
        Assert.That(Choose(1.8, combo: 3554), Is.EqualTo(25773u));
        bool crosses = CombatNavigationActions.DragoonJumpCrossesDeparture("HIGH_JUMP", 10.8f, 10);
        Assert.That(Choose(1.8, canJump: !crosses), Is.EqualTo(25773u));
    }

    [Test]
    public void PreserveOtherPhasesAndEntireParadiseLostCast()
    {
        foreach (var window in new[]
        {
            Window(EdenPhase.Fatebreaker, false, null, null),
            Window(EdenPhase.Usurper, true, null, null),
            Window(EdenPhase.Both, false, null, null, reserveForPandora: true),
            Window(EdenPhase.Pandora, false, null, 21.2),
            Window(EdenPhase.Pandora, false, null, 2.5)
        })
            Assert.That(ClientCombatRuntime.PandoraFocusWeave(window, 16479, 1.8, 0, false, true, 35, 36), Is.EqualTo(25773u));
    }
}
