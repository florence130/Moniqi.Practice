using System.Linq;
using AnoMech.Core.Combat;

namespace AnoMech.Tests;

// The bot Black Mage's log script (Tools/dsr-timeline/blm-script.js from the tVrc Black Mage's casts).
public class CombatBlmLogScriptTests
{
    private const uint FireIII = 152, FireIV = 3577, Transpose = 149, Paradox = 25797;

    [Test]
    public void EveryDragonsongPhaseHasAScriptOfKnownActionsInCastOrder()
    {
        foreach (var phase in new[] { "P2", "P3", "P4", "P4.5", "P5", "P6", "P7" })
        {
            Assert.That(BlmLogScriptData.Phases.TryGetValue(phase, out var script), Is.True, phase);
            Assert.That(script!.Length, Is.GreaterThan(15), phase);
            Assert.That(script.Select(e => e.At), Is.Ordered, phase);
            Assert.That(script.All(e => e.Action > 0 && e.At >= 0), Is.True, phase);
        }
    }

    // P2: the kills' BLM opens with Fire III and runs Fire IV, Paradox and Transpose cycles (8 Transposes in P2, ours 2-6).
    [Test]
    public void P2OpensWithFireIIIAndCarriesTheTransposeParadoxCycles()
    {
        var p2 = BlmLogScriptData.Phases["P2"];
        Assert.That(p2[0].Action, Is.EqualTo(FireIII));
        Assert.That(p2.Count(e => e.Action == FireIV), Is.GreaterThan(15));
        Assert.That(p2.Count(e => e.Action == Transpose), Is.GreaterThanOrEqualTo(6));
        Assert.That(p2.Count(e => e.Action == Paradox), Is.GreaterThanOrEqualTo(6));
    }
}
