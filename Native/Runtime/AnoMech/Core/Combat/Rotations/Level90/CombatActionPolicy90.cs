#nullable enable
using System;

namespace AnoMech.Core.Combat;

public static class CombatActionPolicy90
{
    public const string Profile90 = "cn-2026.10.06-dragonsong-party-and-player-actions90-v1";

    public static CombatJobModelAction? Select(string profile, CombatJobModelBridge model,
        CombatActorToken target, Func<uint, CombatJobActionMetadata?> metadata,
        Func<CombatJobModelAction, bool>? held = null, bool movementRequired = false, bool? moving = null)
    {
        var job = model.JobKey;
        if (profile != Profile90 || model.Level != 90)
            throw new InvalidOperationException("This encounter policy requires its explicit level90 contract.");
        if (!model.SourceCanAct) return null;
        var callerHeld = held;
        if (job == "DRG")
            held = action => CombatDragoonCombo.BlocksMeleeChoice(action, movementRequired) || callerHeld?.Invoke(action) == true;
        else if (job == "SCH" && moving == true && model.BossModWindow?.Plan.SustainedCombat == true)
            held = action => action.CastSeconds > 0 || callerHeld?.Invoke(action) == true;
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
