using AnoMech.Core.Game;
namespace AnoMech.Tests;

public sealed class ActorControlPeriodicHealthTests
{
    [TestCase(false, "0x0,0x3,0x4D2")]
    [TestCase(true, "0x0,0x4,0x4D2")]
    public void ReferencePresentationEmitsOnlyFloatingTextAndDoesNotMutateHealth(bool healing, string parameters)
    {
        var fake = FakeGame.Install();
        var before = fake.BattleCharas.Player.Health;
        var control = new ActorControl(() => fake.BattleCharas.LocalPlayer);
        control.PeriodicHealthTick(1234, healing);
        var rows = fake.BattleCharas.Timeline.Rows;
        Assert.That(rows.Count, Is.EqualTo(1));
        Assert.That(rows[0]["id"], Is.EqualTo("0x17"));
        Assert.That(rows[0]["p"], Is.EqualTo(parameters));
        Assert.That(rows[0]["kind"], Is.EqualTo("ac_self"));
        Assert.That(fake.BattleCharas.Player.Health, Is.EqualTo(before));
        Assert.That(rows.Any(row => row["kind"] == "ability"), Is.False);
    }

    [Test]
    public void MissingProxyDoesNotSendPresentation()
    {
        var fake = FakeGame.Install();
        new ActorControl(() => null).PeriodicHealthTick(1234, false);
        Assert.That(fake.BattleCharas.Timeline.Rows, Is.Empty);
    }
}
