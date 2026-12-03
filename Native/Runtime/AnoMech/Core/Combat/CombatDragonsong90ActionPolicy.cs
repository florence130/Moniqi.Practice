#nullable enable
using System;

namespace AnoMech.Core.Combat;

public static class CombatDragonsong90ActionPolicy
{
    public const string Profile90 = "cn-2026.10.06-dragonsong-party-and-player-actions90-v1";

    internal static bool ScholarMovementPhase(string? phase) => phase is "P2" or "P3" or "P4" or "P4.5" or "P5" or "P6" or "P7";

    internal static bool SourceCanAct(CombatJobModelBridge model)
        => model.Snapshot.GetProperty("sourceCanAct").GetBoolean();

    public static CombatJobModelAction? Select(string profile, CombatJobModelBridge model,
        CombatActorToken target, Func<uint, CombatJobActionMetadata?> metadata,
        Func<CombatJobModelAction, bool>? held = null, bool movementRequired = false, bool? moving = null)
    {
        var state = model.Snapshot;
        var job = state.GetProperty("job").GetString()!;
        if (profile != Profile90 || state.GetProperty("level").GetInt32() != 90)
            throw new InvalidOperationException("This encounter policy requires its explicit level90 contract.");
        if (!SourceCanAct(model)) return null;
        var callerHeld = held;
        if (job == "DRG")
            held = action => action.ActionId == 90 || action.Key == "PIERCING_TALON" ||
                movementRequired && action.Key is "HIGH_JUMP" or "DRAGONFIRE_DIVE" or "STARDIVER" || callerHeld?.Invoke(action) == true;
        if (job == "SCH" && moving == true && ScholarMovementPhase(model.BossModWindow?.Phase))
        {
            var beforeMovement = held;
            held = action => action.CastSeconds > 0 || beforeMovement?.Invoke(action) == true;
        }
        return job switch
        {
            "NIN" => CombatNinja90Rotation.Select(CombatNinja90Rotation.Profile90, model, target, metadata, held),
            "BRD" => CombatBard90SongPolicy.Select(CombatBard90SongPolicy.Profile90, model, target, metadata, held),
            "BLM" => CombatBlackMage90Rotation.Select(CombatBlackMage90Rotation.Profile90, model, target, metadata, held, movementRequired: movementRequired, moving: moving ?? movementRequired),
            _ => CombatJobActionPolicy.Select(job, model, target, metadata, held, shortCircuitAdmission: true,
                actionQueryProfile: CombatJobModelBridge.PriorityQuery90, gcdAware: true, moving: moving ?? movementRequired)
        };
    }
}
