#nullable enable
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    // Lifecycle events own their completion and exception handling. Only ordinary
    // effect handlers contribute to the bridge's applied-event counter here.
    private bool DeliverLifecycleEvent(JsonElement emitted, string? kind)
    {
        switch (kind)
        {
            case "deathProtectionApplication":
                ApplyDeathProtectionApplication(emitted);
                return true;
            case "deathProtectionExpired":
                ApplyDeathExpiry(emitted);
                return true;
            case "groundFieldApplication":
                ApplyFieldApplication(emitted);
                return true;
            default:
                return false;
        }
    }

    private bool DeliverEffect(JsonElement emitted, string? kind, bool bunshin)
    {
        try
        {
            // A recognized event with no eligible recipient is still fully handled.
            bool? applied = bunshin ? ApplyBunshin(emitted) : kind switch
            {
                "utilityApplication" => ApplyManualUtility(emitted),
                "meleeControl" => ApplyMeleeControl(emitted),
                "auraApplication" => ApplyAuraApplication(emitted),
                "vitalApplication" => ApplyVitalApplication(emitted),
                "resurrection" => ApplyResurrection(emitted),
                "dispel" => ApplyDispel(emitted),
                "petApplication" => ApplyPetCommandApplication(emitted),
                "healingPayload" => ApplyHealingPayloadApplication(emitted),
                "friendlyLink" => ApplyFriendlyLinkSelection(emitted),
                "absoluteHealing" => ApplyAbsoluteHealing(emitted),
                _ => null
            };
            if (applied == true)
                AppliedEvents++;
            return applied.HasValue;
        }
        catch (Exception error)
        {
            FailDelivery(error);
            return true;
        }
    }
}
