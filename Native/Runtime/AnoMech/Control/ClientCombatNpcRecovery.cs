#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    internal static bool HasRecoveryPayload(CombatJobModelAction action) => action.HealingPotency > 0 ||
        action.OverTime.ValueKind == JsonValueKind.Array && action.OverTime.EnumerateArray()
            .Any(effect => effect.TryGetProperty("healing", out var healing) && healing.ValueKind == JsonValueKind.True);

    internal static bool NeedsSelfRecoverySupport(SimCharacter source)
        => source.IsActive && !source.Dead && source.Proxy is { Exists: true } && source.MaxHealth > 0 &&
            source.Health / (decimal)source.MaxHealth < .7m;

    internal static CombatJobModelAction? SelectSelfRecoverySupportAction(SimCharacter source,
        IReadOnlyList<CombatJobModelAction> actions, Func<uint, CombatJobActionMetadata?> metadata,
        Func<CombatJobModelAction, bool> active)
    {
        if (!NeedsSelfRecoverySupport(source)) return null;
        return actions.FirstOrDefault(action => action.Ready && action.ComboReady && action.Kind == "ability" &&
            action.DamagePotency == 0 && !action.MultiCenterHealing && !action.ExplicitHealingPayload && !action.DynamicAuraHealing && !action.ExplicitHitRecovery && (HasRecoveryPayload(action)||action.HitRecovery) &&
            metadata(action.ActionId) is { HasTargetPermissions: true, CanTargetSelf: true } && !active(action));
    }
}
