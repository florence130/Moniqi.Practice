using System.Linq;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.Combat.Player.Kits;
using NUnit.Framework;

namespace AnoMech.Tests.Core.Combat.Player;

// Retail level-100 damage entries carry the combo/positional bonus percentage in Param2; the kit's
// potencies must reproduce every value seen in a recorded rotation.
public sealed class DragoonKitTests
{
    private static readonly DragoonKit Kit = new();

    [TestCase(36954u, true, false, 61)]
    [TestCase(25771u, true, false, 65)]
    [TestCase(3554u, true, true, 58)]
    [TestCase(3554u, true, false, 53)]
    [TestCase(3554u, false, false, 0)]
    [TestCase(3556u, false, true, 22)]
    [TestCase(3556u, true, true, 58)]
    [TestCase(36955u, true, false, 53)]
    [TestCase(25772u, true, true, 58)]
    [TestCase(25772u, true, false, 53)]
    [TestCase(7397u, true, false, 16)]
    [TestCase(16477u, true, false, 33)]
    [TestCase(75u, false, false, 0)]
    [TestCase(16479u, false, false, 0)]
    [TestCase(36952u, true, false, 0)]
    public void Level100BonusPercentMatchesRetail(uint actionId, bool combo, bool positional, int expected)
    {
        var potency = Kit.Find(actionId, 100)!.PotencyAt(100)!.Value;
        Assert.That(potency.BonusPercent(potency.Resolve(combo, positional)), Is.EqualTo(expected));
    }

    [Test]
    public void ComboTreeFollowsRetailOrder()
    {
        Assert.That(Kit.Find(36954, 100)!.ComboFrom, Does.Contain(75u).And.Contain(16479u));
        Assert.That(Kit.Find(25771, 100)!.ComboFrom, Does.Contain(36954u));
        Assert.That(Kit.Find(3554, 100)!.ComboFrom, Does.Contain(25771u));
        Assert.That(Kit.Find(25772, 100)!.ComboFrom, Does.Contain(36955u));
        Assert.That(Kit.Find(3556, 100)!.ComboFrom, Does.Contain(25772u));
        Assert.That(Kit.Find(36952, 100)!.ComboFrom, Does.Contain(3554u).And.Contain(3556u));
        Assert.That(Kit.Find(16477, 100)!.ComboFrom, Does.Contain(7397u));
    }

    [TestCase(96u, 0.8f)]
    [TestCase(16478u, 0.8f)]
    [TestCase(16480u, 1.5f)]
    [TestCase(94u, 0.8f)]
    [TestCase(75u, 0.6f)]
    [TestCase(3557u, 0.6f)]
    public void ServerLockMatchesRetail(uint actionId, float expected)
        => Assert.That(Kit.Find(actionId, 100)!.Lock, Is.EqualTo(expected));

    // Retail shows these at once (remaining = -duration) and confirms them later; the rest only
    // appear when the server's status list arrives.
    [TestCase(36955u, 2720, true)]
    [TestCase(16477u, 1863, true)]
    [TestCase(16478u, 1243, true)]
    [TestCase(96u, 3845, true)]
    [TestCase(3555u, 3844, true)]
    [TestCase(16480u, 3846, true)]
    [TestCase(83u, 116, true)]
    [TestCase(7546u, 1250, true)]
    [TestCase(94u, 1870, true)]
    [TestCase(85u, 1864, false)]
    [TestCase(3557u, 786, false)]
    [TestCase(25772u, 2719, false)]
    [TestCase(7542u, 84, false)]
    [TestCase(7548u, 1209, false)]
    [TestCase(7549u, 1195, false)]
    public void PredictedStatusesMatchRetail(uint actionId, int statusId, bool predicted)
        => Assert.That(Kit.Find(actionId, 100)!.Grants.Single(g => g.StatusId == statusId).Predicted, Is.EqualTo(predicted));

    // Target at the origin facing south (+Z); the caster's position is the one at request time.
    [TestCase(Positional.Rear, 0f, -3f, false, true)]
    [TestCase(Positional.Rear, 3f, 0f, false, false)]
    [TestCase(Positional.Flank, 3f, 0f, false, true)]
    [TestCase(Positional.Flank, 0f, 3f, false, false)]
    [TestCase(Positional.Rear, 0f, 3f, true, true)]
    public void PositionalUsesRequestPose(Positional wanted, float x, float z, bool trueNorth, bool expected)
        => Assert.That(PlayerTargeting.PositionalHit(wanted,
            new PlayerTargeting.Pose(new System.Numerics.Vector3(x, 0, z), System.Numerics.Vector3.Zero, 0f, trueNorth)), Is.EqualTo(expected));

    [Test]
    public void Level90HasNoLevel92PlusActions()
    {
        Assert.That(Kit.Find(36955, 90), Is.Null);
        Assert.That(Kit.Find(36954, 90), Is.Null);
        Assert.That(Kit.Find(36953, 90), Is.Null);
        Assert.That(Kit.Find(36956, 90), Is.Null);
        Assert.That(Kit.Find(87, 90), Is.Not.Null);
        Assert.That(Kit.Find(25773, 90), Is.Not.Null);
    }

    [Test]
    public void Level90UsesPreMeleeMasteryPotency()
    {
        Assert.That(Kit.Find(25771, 90)!.PotencyAt(90)!.Value.Combo, Is.EqualTo(400));
        Assert.That(Kit.Find(16480, 90)!.PotencyAt(90)!.Value.Base, Is.EqualTo(720));
        Assert.That(Kit.Find(36952, 90)!.PotencyAt(90)!.Value.Base, Is.EqualTo(400));
    }
}
