using System.Linq;

namespace AnoMech.Core.Combat;

internal static class CombatWhiteMageActionPolicy
{
    internal const string Level100 = "cn-2026.10.06-whm-rotation100-v1";

    internal static uint RescueButton(CombatJobModelBridge model, uint health, uint maximum, uint shield, uint incoming)
    {
        if (model.JobRotationProfile != Level100 || health == 0 || health >= maximum || (ulong)health + shield > incoming) return 0;
        foreach (uint button in RescuePriority)
            if (model.Actions(button).Any(a => a.ActionId == button && a.Ready)) return button;
        return 0;
    }

    private static readonly uint[] RescuePriority = [140, 3570, 16531, 135];

    internal static bool CanBloomForMisery(CombatJobModelBridge model) =>
        model.JobRotationProfile == Level100 && model.Resource("BLOOD_LILY") == 2 && model.Resource("LILLIES") > 0 &&
        model.Actions(16534).Any(action => action.ActionId == 16534 && action.Ready);

    internal static uint AttackButton(CombatJobModelBridge model, uint planned)
    {
        if (model.JobRotationProfile != Level100 || planned is not (25859 or 37009)) return planned;
        if (model.Resource("BLOOD_LILY") == 3 && model.Actions(16535).Any(a => a.ActionId == 16535 && a.Ready)) return 16535;
        // Presence grants three Glare IV casts. The job model owns their duration and consumption.
        if (model.Resource("SACRED_SIGHT") <= 0) return 25859;
        return model.Actions(37009).Any(action => action.ActionId == 37009 && action.Ready) ? 37009u : planned;
    }
}
