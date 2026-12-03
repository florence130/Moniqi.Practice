using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P4Eyes;
using AnoMech.Scenarios.Dragonsong.P5WrathOfTheHeavens;

namespace AnoMech.Tests;

// The burst windows (DragonsongFight.Holds): a bot keeps its burst for the logged window when the
// window is near. The standard party's Dragoon holds Battle Litany (120s) and Lance Charge (60s).
public class DragonsongBurstTests
{
    private static void RunToLog(FakeGame fake, Game game, DragonsongPartyCombat combat, float log)
    {
        while (DragonsongFight.Of(game.World)?.LogTime(game.World) is not { } now || now < log)
            DragonsongTankingTests.RunTo(fake, game, combat, game.Events.Elapsed + 0.1f);
    }

    private static SimPartyNpc Dragoon(Game game)
        => game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(b => b.ClassJob == 22);

    // P5's window opens at 59.7 (log time). At 25 it is 34.7s off: Battle Litany waits for it,
    // Lance Charge goes now and is back by then. In the window both go, and an ordinary weaponskill
    // never waits.
    [Test]
    public void TheDragoonKeepsItsRaidBuffForTheWindow()
    {
        var (fake, game, combat) = DragonsongTankingTests.Start(new DragonsongP5WrathOfTheHeavensScenario(), player: PartyRole.RegenHealer);
        using var _ = game;
        RunToLog(fake, game, combat, 25f);
        var fight = DragonsongFight.Of(game.World)!;
        var dragoon = Dragoon(game);
        Assert.That(fight.Holds(game.World, dragoon, "BATTLE_LITANY", 120f), Is.True);
        Assert.That(fight.Holds(game.World, dragoon, "LANCE_CHARGE", 60f), Is.False);
        Assert.That(fight.Holds(game.World, dragoon, "TRUE_THRUST", 2.5f), Is.False);
        RunToLog(fake, game, combat, 62f);
        Assert.That(fight.Holds(game.World, dragoon, "BATTLE_LITANY", 120f), Is.False);
        Assert.That(fight.Holds(game.World, dragoon, "LANCE_CHARGE", 60f), Is.False);
    }

    // P4 has no window in the logs: nothing waits.
    [Test]
    public void APhaseWithoutAWindowHoldsNothing()
    {
        var (fake, game, combat) = DragonsongTankingTests.Start(new DragonsongP4EyesScenario(), player: PartyRole.RegenHealer);
        using var _ = game;
        RunToLog(fake, game, combat, 5f);
        Assert.That(DragonsongFight.Of(game.World)!.Holds(game.World, Dragoon(game), "BATTLE_LITANY", 120f), Is.False);
    }
}
