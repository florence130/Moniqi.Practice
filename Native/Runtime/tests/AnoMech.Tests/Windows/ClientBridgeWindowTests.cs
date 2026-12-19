using System.Numerics;
using AnoMech.Windows;

namespace AnoMech.Tests;

public sealed class ClientBridgeWindowTests
{
    [TestCase(270, "4:30"), TestCase(269.9, "4:30"), TestCase(60, "1:00")]
    [TestCase(9.05, "0:10"), TestCase(.01, "0:01"), TestCase(0, ""), TestCase(-1, "")]
    [TestCase(double.PositiveInfinity, ""), TestCase(double.NaN, "")]
    public void MedicineUsesCeilingUntilReady(double remaining, string expected) =>
        Assert.That(ClientBridgeWindow.CooldownLabel(remaining), Is.EqualTo(expected));

    [Test]
    public void ShrinkingTheGameBringsTheEntirePanelBackIntoView()
    {
        var result = ClientBridgeWindow.VisiblePosition(new(1212, 525), new(354, 350), Vector2.Zero, new(1230, 784));
        Assert.That(result, Is.EqualTo(new Vector2(876, 434)));
    }

    [Test]
    public void DetachedPanelKeepsItsMonitorAndUserPosition()
    {
        var position = new Vector2(-1020, 128);
        Assert.That(ClientBridgeWindow.VisiblePosition(position, new(354, 320), new(-1280, 24), new(1280, 696)), Is.EqualTo(position));
    }

    [Test]
    public void MinimizeDoesNotOverwritePlacementAndSmallWindowsKeepTheTitleReachable()
    {
        var position = new Vector2(200, 150);
        var size = new Vector2(354, 420);
        Assert.That(ClientBridgeWindow.VisiblePosition(position, size, Vector2.Zero, Vector2.Zero), Is.EqualTo(position));
        Assert.That(ClientBridgeWindow.VisiblePosition(position, size, new(20, 25), new(320, 350)), Is.EqualTo(new Vector2(20, 25)));
    }
}
