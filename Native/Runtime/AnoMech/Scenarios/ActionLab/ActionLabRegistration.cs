namespace AnoMech.Scenarios.ActionLab;

internal static class ActionLabRegistration
{
    internal static LocalDutyRegistration Local => new(ActionLabDuty.Id, game => new ActionLabDuty(game), Visible: false);
}
