using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P7DragonKing;

namespace AnoMech.Tests;

public sealed class DragonsongP7AssizeTests
{
    private const float CastAt = 210.75f;
    private const float FirstTower = CastAt + DragonsongP7State.FirstSwordDelay;

    [TestCase(CastAt)]
    [TestCase(CastAt + 5.363f)] // 2411: Assize ready at 02:58:46.667, cast began at 02:58:41.304.
    [TestCase(FirstTower - .81f)]
    public void ReadyAssizeNeedsLiveSwordsAndTimeToLand(float now)
    {
        Assert.That(DragonsongFight.PartyPlanHold("P7", now, "RegenHealer", 24, 3571, 40), Is.True);
        Assert.That(DragonsongFight.PartyPlanHold("P7", now, "RegenHealer", 24, 3571, 40, CastAt), Is.False);
        Assert.That(DragonsongFight.PartyPlanHold("P7", now, "RegenHealer", 24, 3571, null, CastAt), Is.True);
    }

    [TestCase(1.3f, false)]
    [TestCase(42.7f, false)]
    [TestCase(84f, false)]
    [TestCase(124.5f, false)]
    [TestCase(166.4f, false)]
    [TestCase(192.4f, false)]
    [TestCase(192.41f, true)]
    [TestCase(CastAt - .01f, true)]
    [TestCase(FirstTower - .8f, true)]
    [TestCase(FirstTower, true)]
    [TestCase(FirstTower + .1f, true)]
    public void EarlierSlotsAndFirstTowerKeepOriginalHold(float now, bool held)
        => Assert.That(DragonsongFight.PartyPlanHold("P7", now, "RegenHealer", 24, 3571, 40, CastAt), Is.EqualTo(held));

    [Test]
    public void OtherReservationsStayClosed()
    {
        Assert.That(DragonsongFight.PartyPlanHold("P7", CastAt, "RegenHealer", 24, 136, 120, CastAt), Is.True);
        Assert.That(DragonsongFight.PartyPlanHold("P7", CastAt, "ShieldHealer", 28, 7436, 120, CastAt), Is.True);
        Assert.That(DragonsongFight.PartyPlanHold("P6", CastAt, "RegenHealer", 24, 3571, 40, CastAt), Is.True);
    }
}
