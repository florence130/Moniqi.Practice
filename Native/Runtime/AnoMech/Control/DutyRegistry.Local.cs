#nullable enable
using System;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Scenarios;

namespace AnoMech.Control;

// The control bridge also compiles the registry without the game or any scenarios.
public sealed partial class DutyRegistry
{
    private static readonly LocalDutyRegistration[] LocalDuties =
        ScenarioFamilies.Local();

    // The original entry gate follows the command ID even for a substituted duty implementation.
    internal static bool RequiresEquipped100(string? id, string? phase) =>
        LocalDuties.FirstOrDefault(entry => entry.Id == id)?.RequiresEquipped100?.Invoke(phase) == true;

    internal static DutyRegistry Local(Game game)
    {
        var registry = new DutyRegistry();
        foreach (var registration in LocalDuties)
        {
            var duty = registration.Create(game);
            registry.Register(duty);
            if (!ReferenceEquals(registry.Find(registration.Id), duty))
                throw new InvalidOperationException($"Unexpected local duty ID for {registration.Id}.");
        }
        return registry;
    }

    internal (string Id, string Name)[] PanelEntries() => Describe()
        .Where(duty => duty.available)
        .Join(LocalDuties.Where(entry => entry.Visible), duty => duty.id, entry => entry.Id,
            (duty, entry) => (duty, entry), StringComparer.Ordinal)
        .OrderBy(item => item.entry.Last)
        .Select(item => (item.duty.id, item.entry.PanelName ?? item.duty.name)).ToArray();
}
