#nullable enable
using System.Numerics;
using AnoMech.Core.Combat;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    internal string? DsrLeyLinesProfileFor(string job, int level, bool numerical) =>
        (UsesNumericalDsrSupport90(level, numerical) ||
            SelectBossModTraining(game.Zone == Scenarios.Training.TrainingZone.Instance, numerical, job, level)) &&
            CombatDsrLeyLinesRules.Supports(job, level)
            ? CombatDsrLeyLinesRules.Profile90 : null;

    private bool IsPlayerLeyLines(CombatJobModelAction action) =>
        playerModel?.IsSelectedLeyLines(action, ModelActionMetadata(action.ActionId)) == true ||
        playerModelJob == 42 && action.ActionId == 34675 && playerModel?.Snapshot.GetProperty("level").GetInt32() == 90;

    private unsafe bool PlayerLeyLinesReady(CombatJobModelAction action, out Vector3 point)
    {
        point = default;
        if (!IsPlayerLeyLines(action) || !action.Ready || playerModelActor?.Proxy is not { Exists: true } player ||
            !Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRow(action.ActionId).TargetArea ||
            ActionManager.Addresses.GetActionStatus.Value == 0 || ActionManager.Addresses.UseActionLocation.Value == 0) return false;
        var manager = ActionManager.Instance();
        var native = (GameObject*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
        if (manager == null || native == null || native->EntityId != player.EntityId || native->GetGameObjectId().Id != player.GameObjectId.Id) return false;
        point = new(native->Position.X, native->Position.Y, native->Position.Z);
        return CombatDsrLeyLinesRules.Inside(point, point) &&
            manager->GetActionStatus(ActionType.Action, action.ActionId, CombatDsrLeyLinesRules.GroundTarget) == 0;
    }

    private unsafe (bool Accepted, ushort Before, ushort After)? SubmitPlayerLeyLines(CombatJobModelAction action)
    {
        if (!PlayerLeyLinesReady(action, out var point)) return null;
        var manager = ActionManager.Instance();
        var before = manager->LastUsedActionSequence;
        var accepted = manager->UseActionLocation(ActionType.Action, action.ActionId, CombatDsrLeyLinesRules.GroundTarget, &point);
        if (accepted && manager->LastUsedActionSequence != before)
            lastPlayerAiRequest = (action.ActionId, CombatDsrLeyLinesRules.GroundTarget, manager->LastUsedActionSequence);
        return (accepted, before, manager->LastUsedActionSequence);
    }
}
