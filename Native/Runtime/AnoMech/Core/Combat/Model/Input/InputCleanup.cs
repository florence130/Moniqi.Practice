#nullable enable

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    // A refused press has no release, delay or cancellation to send back to the source.
    // Keep its replay receipt, discard only the provisional bindings for this sequence.
    private void DiscardProvisionalInput(string sequence)
    {
        partnerBinding?.DiscardInput(sequence);
        if (detonationOrigin == sequence)
            ClearDetonation();
        RetireDsrLeyLinesInput(sequence);
        leyLineInputs.Remove(sequence);
        pendingGroundPlacements.Remove(sequence);
        auraInputs.Remove(sequence);
        petCommandInputs.Remove(sequence);
        friendlyLinkInputs.Remove(sequence);
        healingPayloadInputs.Remove(sequence);
        areaHealingInputs.Remove(sequence);
        pepsisInputs.Remove(sequence);
        layeredInputTargets.Remove(sequence);
        dsrBenisonInputs.Remove(sequence);
        deathInputTargets.Remove(sequence);
        inputBarrierStacks.Remove(sequence);
        changedHealingSequences.Remove(sequence);
        friendlySequences.Remove(sequence);
        inputActions.Remove(sequence);
        DiscardInputSelections(sequence);
    }

    private void DiscardInputSelections(string sequence)
    {
        multiCenterInputs.Remove(sequence);
        resurrectionInputs.Remove(sequence);
        absoluteInputs.Remove(sequence);
        dispelInputs.Remove(sequence);
        vitalInputs.Remove(sequence);
        conditionalInputs.Remove(sequence);
        statusInputs.Remove(sequence);
        meleeControlInputs.Remove(sequence);
    }
}
