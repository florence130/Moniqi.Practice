namespace AnoMech.Core.Combat;

// Each feature is selected by the scenario or the job contract. Training and standalone
// sessions without an area policy keep ordinary per-target range and availability checks.
internal readonly record struct DirectTargetPolicy
{
    internal bool ReleaseArea { get; init; }
    internal bool Manual { get; init; }
    internal bool SynchronizedEncounter { get; init; }
    internal bool PlannedArea { get; init; }
    internal bool Level100Rules { get; init; }

    internal bool UseEffectGeometry => Manual || SynchronizedEncounter;
    internal bool RespectConfirmedArea => ReleaseArea || UseEffectGeometry;
    internal bool Capture(int count) => ReleaseArea || Manual || PlannedArea || Level100Rules ||
        count > 1 && SynchronizedEncounter;
    internal bool FilterOnConfirmation(int count) => ReleaseArea || count > 1 && UseEffectGeometry;
    internal bool RequiresTargetable(bool confirmed, bool manual90) =>
        !confirmed || Level100Rules || ReleaseArea || manual90 && !PlannedArea;
}
