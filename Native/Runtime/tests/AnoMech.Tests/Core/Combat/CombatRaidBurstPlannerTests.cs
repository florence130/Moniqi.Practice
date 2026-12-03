using AnoMech.Core.Combat;
namespace AnoMech.Tests;
public sealed class CombatRaidBurstPlannerTests
{
    [Test] public void FreshRaidUsesOneOpening() => Assert.That(CombatRaidBurstPlanner.First(217.78, [0,0,0,0]), Is.EqualTo(2.5));
    [Test] public void CarriedCooldownsAlignWithoutLosingUses() => Assert.That(CombatRaidBurstPlanner.First(217.78, [10,30,70,65]), Is.EqualTo(70));
    [Test] public void LateOutlierCannotCostThreeProvidersAUse() => Assert.That(CombatRaidBurstPlanner.First(217.78, [0,0,0,100]), Is.EqualTo(2.5));
    [Test] public void FutureReadyTimeIsNotReplacedByReferenceTimestamp() => Assert.That(CombatRaidBurstPlanner.First(217.78, [110,120,130,140]), Is.EqualTo(140));
    [Test] public void NoLegalUseReturnsNoAnchor() => Assert.That(CombatRaidBurstPlanner.First(10, [11,20]), Is.EqualTo(double.PositiveInfinity));
}
