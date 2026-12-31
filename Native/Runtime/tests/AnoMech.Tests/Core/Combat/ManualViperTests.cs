namespace AnoMech.Tests;

[NonParallelizable]
public sealed class ManualViperTests
{
    [TestCase(90)]
    [TestCase(100)]
    public void ReawakenOffersEachGenerationInOrder(int level)
    {
        using var p = new ManualJobPractice(level, 41);
        p.Press(34606, p.Dummy, 3);
        p.Press(34647, p.Player, 1.5);
        p.Press(34626, p.Dummy, 2.6);
        for (int step = 1; step <= 4; ++step)
        {
            var expected = (uint)(34626 + step);
            Assert.That(p.Model.Resource("REAWAKEN_COMBO"), Is.EqualTo(step));
            var generators = p.Model.Actions().Where(a => a.ActionId is >= 34627 and <= 34630).ToArray();
            Assert.That(generators.Where(a => a.ComboReady && a.HasCombo).Select(a => a.ActionId).Distinct(),
                Is.EquivalentTo(new[] { expected }), () => string.Join(", ", generators.Select(a =>
                    $"{a.ActionId} {a.Key} combo {a.HasCombo}/{a.ComboReady}")));
            p.Press(expected, p.Dummy, 2.2);
        }
        Assert.That(p.Model.Resource("REAWAKEN_COMBO"), Is.Zero);
    }
}
