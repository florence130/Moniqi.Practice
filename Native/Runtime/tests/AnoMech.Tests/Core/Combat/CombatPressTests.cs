using System.Text.Json;
using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    [TestCase(true)]
    [TestCase(false)]
    public void RejectedSourcePressCannotBlockOrReleaseTheNextAction(bool deferNative)
    {
        var calls = 0;
        CombatJobModelBridge? model = null;
        model = Bridge(21, sourceDispatch: input =>
        {
            var request = JsonSerializer.SerializeToElement(input);
            if (request.GetProperty("op").GetString() == "press" && ++calls == 1)
                return JsonSerializer.SerializeToElement(new { accepted = false, state = model!.Snapshot });
            return engine.Dispatch(input);
        });
        var initial = enemy.Health;
        Assert.That(model.Press("HEAVY_SWING", "denied", [target], deferNative: deferNative), Is.False);
        Assert.That(model.AwaitingInputResponse, Is.False);
        Assert.That(model.CompleteInput("denied"), Is.False);
        Assert.That(model.CancelInput("denied"), Is.False);
        Assert.That(model.Press("HEAVY_SWING", "denied", [target], deferNative: deferNative), Is.False);
        Assert.Throws<InvalidOperationException>(() => model.Press("HEAVY_SWING", "denied", [model.SourceActor]));
        Assert.That(calls, Is.EqualTo(1));
        Assert.That(enemy.Health, Is.EqualTo(initial));
        Assert.That(results, Is.Empty);
        Assert.That(model.Press("HEAVY_SWING", "retry", [target], deferNative: true), Is.True);
        Assert.That(model.CompleteInput("retry"), Is.True);
        model.Advance(3);
        Assert.That(enemy.Health, Is.LessThan(initial));
        Assert.That(calls, Is.EqualTo(2));
    }
}
