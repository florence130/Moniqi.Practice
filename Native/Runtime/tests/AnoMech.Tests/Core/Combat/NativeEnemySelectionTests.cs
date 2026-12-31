namespace AnoMech.Tests;

[NonParallelizable]
public sealed class NativeEnemySelectionTests
{
    [TestCase(90)]
    [TestCase(100)]
    public void OnlyHostileButtonsCanDeferMissingSelectionToTheClient(int level)
    {
        using var practice = new ManualJobPractice(level, 24);
        var model = practice.Model;
        const uint glareIII = 25859, raise = 125, cure = 120, asylum = 3569;
        Assert.That(model.RequiresManualTarget(glareIII), Is.True);
        Assert.That(model.AllowsNativeEnemySelection(glareIII), Is.True);
        Assert.That(model.RequiresManualTarget(raise), Is.True);
        Assert.That(model.AllowsNativeEnemySelection(raise), Is.False);
        Assert.That(model.AllowsNativeEnemySelection(cure), Is.False);
        Assert.That(model.AllowsNativeEnemySelection(asylum), Is.False);
    }
}
