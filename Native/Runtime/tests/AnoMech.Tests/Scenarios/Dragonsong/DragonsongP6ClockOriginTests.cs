using System.Text.Json;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public sealed class DragonsongP6ClockOriginTests
{
    [TestCase("P6", true, .05f)] [TestCase("P6", true, .2f)]
    [TestCase("P6", false, .05f)] [TestCase("P6", false, .2f)]
    [TestCase("P5", true, .05f)] [TestCase("P5", true, .2f)]
    [TestCase("P5", false, .05f)] [TestCase("P5", false, .2f)]
    public void OnlySelectedP6UsesTheSameOriginAsAlreadyScheduledMechanics(string phase, bool selected, float firstFrame)
    {
        var fake = FakeGame.Install();
        using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        var probe = new DragonsongPlannedActionsTests.Probe(DragonsongZone.Thordan);
        game.ZoneIn(probe.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(probe, new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsA }, null, 0, 7));
        fake.Frame(.05f, game.Tick);
        game.World.Numbers = DragonsongNumbers.For(phase);
        var fight = DragonsongFight.Of(game.World)!;
        fight.SourceOwnsActions = true;
        fight.SourceOwnsP6Healing = selected;
        var scheduledAt = game.Events.Elapsed;
        DragonsongFight.Clock(game.World, 10);
        float? mechanicClock = null;
        game.Events.Add(1, () => mechanicClock = fight.LogTime(game.World));
        fake.Frame(firstFrame, game.Tick);
        var clock = JsonSerializer.SerializeToElement(fight.LogClockSnapshot);
        Assert.That(clock.GetProperty("RequestedAt").GetSingle(), Is.EqualTo(scheduledAt));
        Assert.That(clock.GetProperty("CallbackAt").GetSingle(), Is.EqualTo(scheduledAt + firstFrame).Within(.0001));
        var corrected = selected && phase == "P6";
        Assert.That(fight.LogTime(game.World), Is.EqualTo(10 + (corrected ? firstFrame : 0)).Within(.0001));
        while (game.Events.Elapsed < scheduledAt + 1.01f) fake.Frame(.01f, game.Tick);
        Assert.That(mechanicClock, Is.EqualTo(11 - (corrected ? 0 : firstFrame)).Within(.015),
            "Only selected P6 corrects the real first-frame mismatch; legacy and other phases retain their prior anchor");
        fight.SourceOwnsP6Healing = false;
        Assert.That(fight.LogTime(game.World), Is.EqualTo(game.Events.Elapsed - scheduledAt - firstFrame + 10).Within(.0001));
    }
}
