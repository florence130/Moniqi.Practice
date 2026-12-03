using AnoMech.Core.EnemyActions;

namespace AnoMech.Scenarios.Dsr;

public interface IDsrEncounterIncomingResolver
{
    void PrepareEncounterIncoming(DsrScenario scenario, Rules.Cue cue, EnemyActionContext context);
}
