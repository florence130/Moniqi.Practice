using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P2SanctityMeteors;
using AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard;

namespace AnoMech.Tests;

public class DragonsongRunFromEntryHealthTests
{
    // A run started inside a phase meets the boss with the HP the FFLogs kills show there: from Sanctity II a
    // full-HP Thordan could not be killed before the P2 enrage (game run, 2026-11-13). Strength of the Ward, P2's first
    // block, opens 5.6s into the phase, where the kills had Thordan at 96.5% (median of 7.244M, 7.180M, 7.151M).
    [TestCase(typeof(DragonsongP2SanctityMeteorsScenario), .353f)]
    [TestCase(typeof(DragonsongP2StrengthOfTheWardScenario), .965f)]
    [TestCase(typeof(DragonsongThordanCheckpoint), 1f)]
    public void ThordanEntersWithTheLoggedHpOfTheStartingBlock(Type first, float fraction)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        var entry = (IScenario)Activator.CreateInstance(first)!;
        var run = entry as DragonsongRun ?? new DragonsongRunFrom(entry);
        if (entry is DragonsongThordanCheckpoint) Assert.That(run.BgmSecondsAtStart, Is.Zero);
        game.ZoneIn(run.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(run, new LocalPartyProvider(), 0, 0, 2026));
        SimEnemy? thordan = null;
        DebugBotControl.Enabled = true;
        try
        {
            for (var i = 0; i < 60 * 10 && thordan == null; i++)
            {
                fake.Frame(.1f, game.Tick);
                thordan = game.World.Children.OfType<SimEnemy>().FirstOrDefault(e => e.BNpcBaseId == DragonsongConstants.BNpcBaseId.KingThordan && e.IsActive);
            }
        }
        finally { DebugBotControl.Enabled = false; }
        Assert.That(thordan, Is.Not.Null);
        Assert.That((float)thordan!.Health / thordan.MaxHealth, Is.EqualTo(fraction).Within(.01f));
    }
}
