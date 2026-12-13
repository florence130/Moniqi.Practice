using AnoMech.Core.Game;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

internal static class FruTestPull
{
    internal static float FinishCountdown(FakeGame fake, Game game, FruEncounterScenario scenario)
    {
        fake.Frame(.04f, game.Tick);
        for (int i = 0; scenario.PartyPreparation && i < 500; i++) fake.Frame(.04f, game.Tick);
        Assert.That(scenario.PartyPreparation, Is.False, "The phase must enter combat after its countdown.");
        return game.Events.Elapsed;
    }
}
