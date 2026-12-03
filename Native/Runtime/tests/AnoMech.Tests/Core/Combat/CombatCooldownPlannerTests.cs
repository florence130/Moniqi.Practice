using AnoMech.Core.Combat;
namespace AnoMech.Tests;

public sealed class CombatCooldownPlannerTests
{
    [Test]
    public void NeverSacrificesTheLastUseToEnterABuff()
    {
        var result = CombatCooldownPlanner.Solve(0, 30, 61, .7, 0, [new(0,61)], [new(1.2,10)]);
        Assert.That(result.Uses, Is.EqualTo(3));
        Assert.That(result.First, Is.Zero);
    }
    [Test]
    public void MovesEqualCountUsesIntoBuffsAcrossUntargetableGaps()
    {
        var result = CombatCooldownPlanner.Solve(0,60,180,.7,0,
            [new(0,32),new(64,100),new(152,180)], [new(8,15),new(72,80),new(154,170)]);
        Assert.That(result.Uses, Is.EqualTo(3));
        Assert.That(result.First, Is.EqualTo(8).Within(.001));
        Assert.That(result.BuffOverlap, Is.EqualTo(3));
    }
    [Test]
    public void FreshFinalPhaseCooldownGetsFourUsesInsteadOfCopyingReferenceCarry()
    {
        var buffs = new CombatCooldownPlanner.Window[] {new(2.5,17.5),new(72.5,87.5),new(193.4,208.4)};
        var fresh = CombatCooldownPlanner.Solve(0,60,217.78,.7,20,[new(0,217.78)],buffs);
        var carried = CombatCooldownPlanner.Solve(55,60,217.78,.7,20,[new(55,217.78)],buffs);
        Assert.That(fresh.Uses, Is.EqualTo(4));
        Assert.That(carried.Uses, Is.EqualTo(3));
        Assert.That(fresh.First, Is.LessThanOrEqualTo(2.5));
        Assert.That(carried.First, Is.LessThanOrEqualTo(72.5));
    }
    [Test]
    public void AgreesWithExhaustiveSearchOnSmallWindows()
    {
        for (var cd=1;cd<=4;cd++)
        for (var end=1;end<=10;end++)
        {
            (int Uses,int Reward) Search(int t)
            {
                if(t>=end)return (0,0);
                var wait=Search(t+1);
                if(t==3||t==4)return wait;
                var tail=Search(t+cd);var take=(Uses:1+tail.Uses,Reward:tail.Reward+(t%3==0?1:0));
                return take.Uses>wait.Uses||take.Uses==wait.Uses&&take.Reward>=wait.Reward?take:wait;
            }
            var expected=Search(0);
            var buffs=Enumerable.Range(0,end).Where(t=>t%3==0).Select(t=>new CombatCooldownPlanner.Window(t,t+1)).ToArray();
            var actual=CombatCooldownPlanner.Solve(0,cd,end,.7,0,[new(0,3),new(5,end)],buffs,1);
            Assert.That((actual.Uses,actual.BuffOverlap), Is.EqualTo((expected.Uses,(double)expected.Reward)), $"cd={cd}, end={end}");
        }
    }
}
