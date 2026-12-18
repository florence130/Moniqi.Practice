namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    internal const uint EmergencyTactics = 3586;
    internal const uint SeraphismTactics = 37037;

    internal bool PressManualEmergencyTactics(uint action, string sequence, ushort nativeSequence)
    {
        if (!SeraphismEnabled100 || action is not (EmergencyTactics or SeraphismTactics)) return false;
        // CN Action 3586 excludes status 3884. Its replacement 37037 requires the caster's own active grant.
        if (action == SeraphismTactics)
        {
            if (seraphismCast is not { ChannelAttached: true } cast || !cast.Owner.IsCurrent ||
                InputContextCurrent?.Invoke(cast.Sequence) == false || SeraphismRemaining(Seraphism.ChannelResource, cast.Sequence) <= 0 ||
                transport is not OwnedWorldCombatTransport native ||
                native.PeriodicStatusState(source, source, Seraphism.ChannelStatusId) != CombatPeriodicStatusState.Active) return false;
        }
        else if (Resource(Seraphism.ChannelResource) > 0) return false;

        // Both buttons share the engine's cooldown. Freeze the accepted ID for the deferred native status response.
        if (!Press("EMERGENCY_TACTICS", sequence, [source], healing: true, deferNative: true, nativeSequence: nativeSequence)) return false;
        statusInputs[sequence] = (action, source);
        return true;
    }
}
