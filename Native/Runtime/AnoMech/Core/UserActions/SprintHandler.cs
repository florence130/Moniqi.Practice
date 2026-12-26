using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Core.UserActions;

// Sprint's status, which the server would grant on use. Runs even when the module is disabled.
internal sealed class SprintHandler : IUserActionHandler
{
    private const uint SprintActionId = 3;
    public const ushort SprintStatusId = 50;
    private const float SprintDuration = 10f;
    internal const ushort SprintStatusParam = 30; // speed magnitude, carried in Status.Param

    public bool RunsWhenDisabled => true;

    public void OnAction(ActionType actionType, uint actionId)
    {
        // Effect lands on the scenario's SimPlayer (null off-scenario, so this no-ops).
        if (actionType == ActionType.Action && actionId == SprintActionId)
            if (Plugin.Game?.Player is { } player) Apply(player, SprintDuration);
    }

    // A queued input can be owned before it is released. Only the model's confirmed
    // status response grants movement. It already handled the action and cooldown.
    internal static void ApplyConfirmed(SimPlayer player, PlayerAction action, CombatJobModelBridge model, string sequence)
    {
        if (action is not { Step: PlayerActionStep.Resolved, ActionType: ActionType.Action, ActionId: SprintActionId } ||
            model.Faulted || !model.HasConfirmedPlannedInput(sequence) ||
            !player.IsActive || player.Dead || player.ResurrectionActionLocked || player.Proxy is not { Exists: true, Health: > 0 } ||
            model.SourceActor.GameObjectId != player.GameObjectId.Id || player.HasStatus(SprintStatusId)) return;
        Grant(player, SprintDuration);
    }

    public static void Apply(SimCharacter character, float duration)
    {
        if (!character.IsActive || character.Dead || character.ResurrectionActionLocked || character.Proxy is not { Exists: true, Health: > 0 }) return;
        character.ObserveActionBegin(SprintActionId);
        Grant(character, duration);
    }

    private static void Grant(SimCharacter character, float duration)
    {
        // Movement checks use HasStatus(50), which looks up the default source.
        if (character.AddStatus(SprintStatusId, duration, SprintStatusParam) == null) return;
        if (character is ISimPartyMember member) HostReport.RoleStatus([member.Role], SprintStatusId, duration, SprintStatusParam);
    }
}
