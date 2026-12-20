using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public class DragonsongFixedDpsReplayTests
{
    private static IEnumerable<TestCaseData> PracticeCases()
    {
        foreach (var job in CombatJobCatalog.Jobs.Where(j => LocalPartyProvider.IsPracticeDps(j.JobId)))
        foreach (var seat in Enum.GetValues<PartyRole>().Where(s => s.IsDps()))
        foreach (var (seed, fps) in new[] { (2026, 10), (1, 30) })
            yield return new TestCaseData((byte)job.JobId, seat, seed, fps)
                .SetName($"FixedRoute_{job.Key}_{seat}_seed{seed}_{fps}fps");
    }

    [TestCaseSource(nameof(PracticeCases))]
    public void ContinuousMechanics(byte job, PartyRole seat, int seed, int fps)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.PreloadedActors.Add(DragonsongConstants.BNpcBaseId.DragonKingThordan);
        fake.BattleCharas.Player.ClassJob = job;
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = false });
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        var run = new DragonsongRun();
        var failures = new List<string>();
        game.PartyMemberKilled += (r, why, _, _) => failures.Add($"{game.Events.Elapsed:F2} {run.Current.Name} {r}: {why}");
        game.MechanicFailed += why => failures.Add($"{game.Events.Elapsed:F2} {run.Current.Name}: {why}");
        DebugBotControl.Enabled = PerRole.ForceSeats = true;
        try
        {
            game.ZoneIn(run.Phase.Zone, SessionMode.Local);
            game.StartScenario(new(run, new LocalPartyProvider { RoleOverride = seat, FixedDpsParty = true }, 0, 0, seed));
            var visited = new List<int>();
            for (var i = 0; i < fps * 1800; i++)
            {
                fake.Frame(1f / fps, game.Tick);
                if (visited.Count == 0 || visited[^1] != run.BlockIndex) visited.Add(run.BlockIndex);
                if (failures.Count != 0 || i > 2 && game.Status != SessionStatus.Running) break;
            }
            if (failures.Count > 0)
                TestContext.Out.WriteLine(string.Join("\n", game.World.Children.OfType<SimEnemy>()
                    .Where(e => e.BNpcBaseId == DragonsongConstants.BNpcBaseId.HolyComet)
                    .Select(e => $"comet {e.Position.X:F2}, {e.Position.Z:F2}")));
            Assert.That(failures, Is.Empty, string.Join("\n", failures));
            Assert.That(game.Status, Is.EqualTo(SessionStatus.Succeeded), $"{run.Current.Name} at {game.Events.Elapsed:F2}s");
            Assert.That(visited, Is.EqualTo(Enumerable.Range(0, 15)));
            Assert.That(game.Player?.Role, Is.EqualTo(seat));
            Assert.That(game.Player?.Proxy?.ClassJob, Is.EqualTo(job));
            var home = new LocalPartyProvider { FixedDpsParty = true }.Roster(job).OfType<PlayerSlot>().Single().JobSeat;
            Assert.That(DragonsongFight.PartyPlanSeatOf(game.World, game.Player!), Is.EqualTo(home.ToString()));
            Assert.That(game.GodMode, Is.False);
        }
        finally { DebugBotControl.Enabled = PerRole.ForceSeats = false; }
    }
}
