using System;
using AnoMech.Core.Game;
using AnoMech.Scenarios.Tea;

namespace AnoMech.Control;

public sealed partial class GameRuntimeControlAdapter
{
    private uint? teaJob;

    private void RetireTeaEquipment(ScenarioSession ending)
    {
        if (ending.Scenario.Phase.Zone != TeaZone.Instance || game.Mode != SessionMode.Local || !practiceJob.Active) return;
        teaJob = (uint)practiceJob.SelectedJob;
        practiceJob.Restore();
    }

    private bool PrepareTeaEquipment(Action<ControlOutcome> done, Action resume)
        => PreparePartyEquipment("tea", "绝亚", 80, teaJob,
            job => TeaControlDuty.Matches(practiceJob.ConfirmedEquipment80, job, TeaControlDuty.PartyJobs(game, job)), done, resume);
}
