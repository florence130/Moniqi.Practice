using AnoMech.Core.Combat;
using AnoMech.Core.Combat.ActionCombat;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Tests;

public sealed class ActionLabPvpRuleTests
{
    [Test]
    public void ReplacementsStayInTheirOwnJobLoadout()
    {
        foreach (var job in CombatJobCatalog.Jobs)
        {
            var loadout = ActionLoadout.For(job.Key);
            foreach (var id in loadout.JobActions)
                foreach (var step in PvpActionRules.Followups(id))
                {
                    if (step.Button is { } root)
                        Assert.That(loadout.Buttons, Does.Contain(root), $"{job.Key} {id} replacement root");
                    Assert.That(loadout.JobActions, Does.Contain(step.Action), $"{job.Key} {id} follow-up");
                    Assert.That(step.Seconds, Is.Positive);
                    Assert.That(step.Uses, Is.Positive);
                }
        }
    }

    [Test]
    public void MissedAttackCannotArmEitherButtonOrConsumeReadyFollowup()
    {
        var rotation = new PvpRotation(ActionLoadout.For("PLD"));
        var move = Attack(41431, 41431);
        rotation.Complete(move, 0, false);
        Assert.That(rotation.Current(41431, 1), Is.EqualTo(41431u));
        Assert.That(rotation.Current(29058, 1), Is.EqualTo(29058u));
        rotation.Complete(move, 2, true);
        Assert.That(rotation.Current(41431, 3), Is.EqualTo(42194u));
        Assert.That(rotation.Current(29058, 3), Is.EqualTo(29061u));
        rotation.Complete(Attack(29058, 29061), 4, false);
        Assert.That(rotation.Current(29058, 5), Is.EqualTo(29061u));
        Assert.That(rotation.Current(29058, 17), Is.EqualTo(29058u));
        Assert.That(rotation.Current(41431, 17), Is.EqualTo(41431u));
    }

    [Test]
    public void MultiUseReplacementLeavesTheOtherButtonArmed()
    {
        var rotation = new PvpRotation(ActionLoadout.For("WHM"));
        rotation.Complete(Attack(29229, 29229), 3, true);
        for (var i = 0; i < 3; i++)
        {
            Assert.That(rotation.Current(29223, 4 + i), Is.EqualTo(41499u));
            rotation.Complete(Attack(29223, 41499), 4 + i, true);
        }
        Assert.That(rotation.Current(29223, 7), Is.EqualTo(29223u));
        Assert.That(rotation.Current(29224, 7), Is.EqualTo(29225u));
        Assert.That(rotation.Current(29224, 18), Is.EqualTo(29224u));
    }

    [Test]
    public void ImpactOrderAndSecondaryPulseSourceStayExplicit()
    {
        Assert.That(PvpActionRules.Effects(29485).ToArray(), Is.EqualTo(new PvpActionRules.Effect[]
        {
            new PvpActionRules.Mark(1343, 2), new PvpActionRules.Dot(3174, 160, 6)
        }));
        Assert.That(PvpActionRules.Effects(29678).ToArray(), Is.EqualTo(new PvpActionRules.Effect[]
        {
            new PvpActionRules.Buff(3229, 20), new PvpActionRules.Field(160, 15, 20, 5, 29681)
        }));
        Assert.That(PvpActionRules.Effects(0).IsEmpty, Is.True);
        Assert.That(PvpActionRules.Followups(0).IsEmpty, Is.True);
    }

    private static ActionMove Attack(uint root, uint action) =>
        new(ActionButton.Light, root, action, "attack", 1, 0, 0, CastType.SingleTarget, 25, 0, 0, true, 0, false, true, false, false);
}
