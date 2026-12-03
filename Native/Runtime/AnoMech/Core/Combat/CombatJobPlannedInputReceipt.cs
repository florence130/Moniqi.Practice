namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    internal bool TryGetConfirmedStatusSequence(string sequence, out uint global)
        => nativeInputGlobals.TryGetValue(sequence, out global) && global != 0 && HasConfirmedPlannedInput(sequence);

    internal bool HasConfirmedPlannedInput(string sequence) => confirmedInputs.Contains(sequence) && !cancelledInputs.Contains(sequence);
}
