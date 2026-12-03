using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P2SanctityMeteors;

namespace AnoMech.Tests;

public class DragonsongLateSpawnTests
{
    // In game a block's helpers can be created well after they are told to cast: a phase start stalls the
    // client 1.5-3 s and the objects arrive frames later. The cast must still reach them. P2 Sanctity II's AI
    // reads the first towers from their casts; without them it left the party on the ice (console wipe,
    // 2026-11-13). Here the helpers arrive 1.4-1.6 s after spawning, after the towers start casting at 1.35 s.
    [Test]
    public void SanctityTwoTowersStillCastWhenTheirHelpersArriveLate()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.PacketSpawnFrames = (14, 16);
        using var game = new Game();
        var log = TraceLog.Create(() => game.Events.Elapsed);
        DalamudServices.Install(nameof(Plugin.Log), log);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var run = new DragonsongRunFrom(new DragonsongP2SanctityMeteorsScenario());
        game.ZoneIn(run.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(run, new LocalPartyProvider(), 0, 0, 2026));
        DebugBotControl.Enabled = true;
        try
        {
            // 10 fps, as the game runs behind the console.
            for (var i = 0; i < 25 * 10; i++) fake.Frame(.1f, game.Tick);
        }
        finally { DebugBotControl.Enabled = false; }
        var towers = fake.Timeline.Rows.Where(r => r.GetValueOrDefault("kind") == "cast" && r.GetValueOrDefault("id") == "29564").ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(towers, Has.Length.EqualTo(8), "Every first tower shows its cast once its helper exists.");
            Assert.That(game.World.Party.AllMembers().Where(m => !m.IsAlive()), Is.Empty);
        });
    }
}
