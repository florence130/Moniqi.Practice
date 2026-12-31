#nullable enable
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    internal static (SimCharacter Target, bool SelfCentered) SelectModelCastGeometry(SimPartyNpc source,
        SimCharacter requested, CombatJobModelAction action, CombatJobActionMetadata metadata, bool healing)
    {
        var selfCentered = healing && action.AoeHeal && action.DamagePotency == 0 &&
            !CombatAttackTarget.HasDamagingOverTime(action.OverTime) &&
            metadata is { HasTargetPermissions: true, CanTargetSelf: true, Range: 0 } &&
            (action.PetCommandEffectActionId != 0 || metadata is { CastType: 2, EffectRange: > 0 });
        return (selfCentered ? source : requested, selfCentered);
    }
}
