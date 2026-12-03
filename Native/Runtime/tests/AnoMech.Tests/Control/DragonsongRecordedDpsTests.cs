using System.Numerics;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    private static IEnumerable<TestCaseData> RecordedRoutes()
    {
        foreach (var job in CombatJobCatalog.Jobs.Where(j => LocalPartyProvider.IsPracticeDps(j.JobId)))
        for (var lane = 1; lane <= 4; lane++)
            yield return new TestCaseData(job.Key, job.JobId, lane).SetName($"RecordedP3_{job.Key}_D{lane}");
    }

    [TestCaseSource(nameof(RecordedRoutes))]
    public void RecordedP3Output(string job, uint jobId, int lane)
    {
        var path = Environment.GetEnvironmentVariable("MONIQI_DSR_FIELD_TRACK");
        if (string.IsNullOrEmpty(path)) Assert.Ignore("Set MONIQI_DSR_FIELD_TRACK to export-field-replay.py output.");
        using var archive = JsonDocument.Parse(File.ReadAllBytes(path!));
        var track = archive.RootElement.GetProperty("track").Deserialize<float[][]>()!;
        var end = archive.RootElement.GetProperty("metrics").GetProperty("P3").GetProperty("seconds").GetSingle();
        Assert.That(track[0][0], Is.LessThan(DragonsongP3DiveFromGraceState.NidhoggTargetableAt));
        Assert.That(track[^1][0], Is.GreaterThanOrEqualTo(end));
        var slot = new LocalPartyProvider { FixedDpsParty = true }.Roster(jobId).OfType<PlayerSlot>().Single();
        Start(job, sourceRole: slot.JobSeat!.Value, scenarioOverride: new DragonsongPlannedActionsTests.Probe(
            DragonsongZone.Nidhogg, bossBaseId: DragonsongConstants.BNpcBaseId.Nidhogg));
        game.GodMode = false;
        P6Fight.SourceOwnsActions = P6Fight.SourceOwnsP1Support = true;
        Models().Remove(source); bridge.Dispose();
        typeof(ClientCombatRuntime).GetField("directHitsEnabled", Private)!.SetValue(runtime, true);
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        bridge = (CombatJobModelBridge)typeof(ClientCombatRuntime).GetMethod("Model", Private)!.Invoke(runtime, [source, preset])!;
        var advance = typeof(ClientCombatRuntime).GetMethod("AdvanceEncounterIncomingOwner", Private)!
            .CreateDelegate<Action<CombatJobModelBridge, double>>(runtime);
        resolver.OffenseEnabled = true;
        resolver.SupportEnabled = true;
        DragonsongFight.Clock(game.World, 0);
        Assert.That(P6Fight.Phase, Is.EqualTo("P3"));
        var offset = 3 + (lane - 1) * 2;
        Vector3 Position(float[] row, int i) => new(row[i], 0, row[i + 1]);
        var initial = boss.Health;
        var index = -1;
        var accelerations = 0;
        var gcds = new List<(double At, uint Action)>();
        resolver.OnRelease = plan =>
        {
            if (plan.ActionId == 7518) accelerations++;
            if (!plan.SourceOwnedAbility) gcds.Add((game.World.Events.Elapsed, plan.ActionId));
        };
        for (float time = 0; time < end;)
        {
            while (index + 1 < track.Length && track[index + 1][0] <= time)
            {
                var row = track[++index];
                boss.SetPosition(Position(row, 1));
                var at = Position(row, offset);
                source.SetPosition(at);
                source.StopMoving();
                if (index + 1 < track.Length)
                {
                    var next = Position(track[index + 1], offset);
                    var distance = Vector3.Distance(at, next);
                    if (distance > .05f) source.MovePreciselyTo(next, distance / (track[index + 1][0] - row[0]));
                }
            }
            boss.SetTargetable(time >= DragonsongP3DiveFromGraceState.NidhoggTargetableAt);
            var dt = Math.Min(.1f, end - time);
            fake.Frame(dt, game.Tick);
            advance(bridge, game.World.Events.Elapsed);
            combat.Update(game.World);
            time += dt;
        }
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
        var damage = initial - boss.Health;
        var times = gcds.Select(g => g.At).Prepend(0d).Append(end).ToArray();
        var longest = times.Zip(times.Skip(1), (a, b) => b - a).Max();
        TestContext.Out.WriteLine($"gcds={gcds.Count} longestGap={longest:F2} accelerations={accelerations} actions={string.Join(",", gcds.GroupBy(g => g.Action).Select(g => $"{g.Key}x{g.Count()}"))}");
        TestContext.Out.WriteLine($"job={job} lane=D{lane} seconds={end:F3} damage={damage} dps={damage/end:F1} releases={resolver.Released}");
        if (job == "RDM") Assert.That(accelerations, Is.GreaterThan(0), "The recorded dives must exercise movement preparation.");
        for (int quarter = 0; quarter < 4; quarter++)
            Assert.That(gcds.Any(g => g.At >= quarter * end / 4 && g.At < (quarter + 1) * end / 4), Is.True,
                $"No GCD release in quarter {quarter + 1} of the recorded route");
        Assert.That(damage, Is.GreaterThan(0));
    }
}
