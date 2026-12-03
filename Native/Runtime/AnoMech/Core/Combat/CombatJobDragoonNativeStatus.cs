#nullable enable
using System.Text.Json;
namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private string? dsrDragoonGeirSequence;
    public string? DsrDragoonNativeStatusProfile => nativeData?.DsrDragoonStatusProfile;

    private void CaptureDsrDragoonNativeInput(CombatJobModelAction action, string sequence)
    {
        if (DsrDragoonNativeStatusProfile != null && action.ActionId == CombatDsrDragoonNativeRules.GeirskogulAction)
            dsrDragoonGeirSequence = sequence;
    }

    private bool DsrDragoonNativeResourceUnconfirmed(JsonElement resource)
        => DsrDragoonNativeStatusProfile != null && resource.GetProperty("key").GetString() == CombatDsrDragoonNativeRules.NastrondReady &&
            (dsrDragoonGeirSequence == null || !confirmedInputs.Contains(dsrDragoonGeirSequence) ||
                pendingInputs.Contains(dsrDragoonGeirSequence) || cancelledInputs.Contains(dsrDragoonGeirSequence));
}
