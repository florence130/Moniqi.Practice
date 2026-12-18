using System.Globalization;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using AnoMech.Scenarios.Dragonsong.P7DragonKing;

namespace AnoMech.Tests;

// The speech boxes against video 2: each line's InstanceContentTextData row at the moment its box
// appears (block clock).
public class DragonsongSpeechTests
{
    [TestCase(typeof(DragonsongP3DiveFromGraceScenario), new[] { 32607u, 32608u, 32614u, 32602u },
        new[] { 0.4f, 7.0f, DragonsongP3DiveFromGraceState.RevengeOfTheHordeAt, DragonsongP3DiveFromGraceState.NidhoggFallsAt })]
    [TestCase(typeof(DragonsongP6WyrmsbreathScenario), new[] { 32610u, 32611u }, new[] { 0.1f + DragonsongP6State.DescentLead, 26.5f + DragonsongP6State.DescentLead })]
    // The allies' NpcYell lines are balloons, not boxes (DragonsongPhaseEndingTests).
    [TestCase(typeof(DragonsongP6TouchdownScenario), new[] { 32612u, 32615u, 32626u }, new[] { 64.8f, 86.2f, 113.5f })]
    [TestCase(typeof(DragonsongP7Scenario), new[] { 32617u, 32618u, 32619u }, new[] { 3.1f, 24.3f, 48.9f })]
    public void LinesShowWhenTheirBoxesDoInRetail(Type type, uint[] rows, float[] at)
    {
        var run = ScenarioRun.Execute(type, 0, 2026);
        Assert.That(run.Passed, Is.True, run.ToString);
        var talks = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows.Where(r => r["kind"] == "battletalk").ToList();
        Assert.That(talks.Select(r => uint.Parse(r["id"])), Is.EqualTo(rows));
        Assert.That(talks.Select(r => float.Parse(r["t"], CultureInfo.InvariantCulture)), Is.EqualTo(at).Within(0.05f));
    }
}
