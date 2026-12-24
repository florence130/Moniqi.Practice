namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    internal bool TryGetConfirmedStatusSequence(string sequence, out uint global)
        => nativeInputGlobals.TryGetValue(sequence, out global) && global != 0 && HasConfirmedPlannedInput(sequence);

    internal bool HasConfirmedPlannedInput(string sequence) => confirmedInputs.Contains(sequence) && !cancelledInputs.Contains(sequence);

    internal bool AwaitingFriendlyApplication(string sequence, CombatActorToken recipient) =>
        !Faulted && !pendingInputs.Contains(sequence) && !cancelledInputs.Contains(sequence) &&
        !confirmedInputs.Contains(sequence) && sequences.TryGetValue(sequence, out var input) && input.Accepted &&
        friendlySequences.TryGetValue(sequence, out var recipients) && recipients.Contains(recipient);
}
