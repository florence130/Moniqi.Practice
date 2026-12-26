using System;
using AnoMech.Core.Native.Implementations;

namespace AnoMech.Core.UserActions;

// What the practice opening resets before its countdown: every recast is cleared and the job gauge
// is emptied, then seeded from JobActions.StartingResources. The countdown's later actions are kept.
internal sealed class ResetHandler : IUserActionHandler
{
    private readonly Random rng = new();

    public bool RunsWhenDisabled => true;

    public void OnScenarioStart()
    {
        // A retry can seat the party between restoring the original job and
        // confirming new equipment. That original gauge and its recasts must
        // survive until the override captures them. RefreshPreparedParty will
        // initialize the selected job after the equipment commit.
        if (Plugin.Game?.Opening?.Parameters.Scenario is Combat.ICombatEncounter90 { Sync: not Combat.CombatJobSync.Standalone } &&
            PracticeJobOverride.Current?.Active != true) return;
        RecastTimes.ClearAll();
        ClearGauge();
        bool modelOwnsStart = PracticeJobOverride.Current?.Active == true ||
            Plugin.Game?.CombatSession?.Scenario is Combat.ICombatEncounter100 or
                Combat.ICombatEncounter90 { Sync: not Combat.CombatJobSync.Standalone } or Multiplayer.RoomDragonsongCombatRun or
                Scenarios.Training.TrainingScenario { UsesSelectedProfile: true } ||
            Plugin.Multiplayer?.PeerJobActive == true;
        if (!modelOwnsStart && Plugin.Game?.Player is { } player) JobActions.ApplyStartingResources(player, rng);
    }

    // Its own scope: the seed opens gauge edits of its own.
    private static void ClearGauge()
    {
        using var edit = JobGaugeEdit.Begin();
        edit.Clear();
    }
}
