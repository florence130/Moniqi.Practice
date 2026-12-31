using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Multiplayer;
using AnoMech.Scenarios;

namespace AnoMech.Tests.Compatibility;

[NonParallelizable]
public sealed class Release106ContractTests
{
    [Test]
    public void MenuPreservesOrderAndStrategies() => Check("Menu", ScenarioCatalog.Create().Scenarios.Select(Scenario));

    [Test]
    public void JobsPreserveIdentitiesAndRoles() => Check("Jobs", CombatJobCatalog.Jobs.Select(job =>
        Row(job.JobId, job.Key, job.Role)));

    [Test]
    public void RoomFactoriesPreserveWireIdsAndVisibility()
    {
        var entries = ProjectRoomDuty.All;
        Assert.That(entries.Select(entry => entry.Id), Is.Unique);
        Assert.That(entries.Select(entry => entry.WireId), Is.Unique);
        Assert.That(ProjectRoomDuty.ListedDuties, Is.EqualTo(entries.Where(entry => entry.Listed)));
        Check("Rooms", entries.Select(entry =>
        {
            Assert.That(ProjectRoomDuty.FromWire(entry.WireId), Is.SameAs(entry));
            var scenario = entry.Create();
            Assert.That(entry.Create(), Is.Not.SameAs(scenario), entry.Id);
            var combat = scenario as IRoomCombatScenario;
            return Row(entry.WireId, entry.Id, entry.Title, entry.Listed, combat?.RequiredLevel,
                combat?.AllowsJobOverride, Scenario(scenario));
        }));
    }

    [Test]
    public void LocalPreservesDutiesAndPhaseOptions()
    {
        using var host = new ActionLabHost();
        var registry = DutyRegistry.Local(host.Game);
        Check("Local", registry.Describe().SelectMany(duty =>
            new[] { Row(duty.id, duty.name, duty.available, duty.validation) }.Concat(duty.phases.Select(phase =>
                Row(duty.id, phase.id, phase.name, phase.available, phase.validation, phase.strategy, phase.resumePhaseId)))));
    }

    private static string Scenario(IScenario scenario) => Row(scenario.GetType().Name, scenario.Phase.Zone.TerritoryId,
        scenario.Phase.Name, scenario.Name, scenario.PreparationPhase.Name, scenario.SupportsSolo,
        scenario.SupportsMultiplayer, scenario.IncludesPullCountdown,
        string.Join("|", scenario.AiStrats.Select(strat => strat.Name)));

    private static string Row(params object?[] fields) => string.Join("\t", fields.Select(field =>
        field?.ToString() is { Length: > 0 } value ? value.Replace("\r", "\\r").Replace("\n", "\\n") : "-"));

    private static void Check(string name, IEnumerable<string> current)
    {
        using var snapshot = typeof(Release106ContractTests).Assembly
            .GetManifestResourceStream($"Moniqi.Tests.Release106.{name}.tsv")
            ?? throw new InvalidOperationException($"Missing 1.0.6 contract for {name}.");
        using var reader = new StreamReader(snapshot);
        var expected = new List<string>();
        while (reader.ReadLine() is { } line) expected.Add(line);
        Assert.That(current.ToArray(), Is.EqualTo(expected), name);
    }
}
