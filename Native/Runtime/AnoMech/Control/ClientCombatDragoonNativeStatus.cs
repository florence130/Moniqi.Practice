#nullable enable
using AnoMech.Core.Combat;
namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    internal string? DsrDragoonNativeStatusProfileFor(string job, int level, bool numerical)
        => UsesNumericalDsrSupport90(level, numerical) && CombatDsrDragoonNativeRules.Supports(job, level)
            ? CombatDsrDragoonNativeRules.Profile90 : null;

    private CombatJobNativeData DsrDragoonNativeDataFor(string job, int level, bool numerical)
    {
        liveJobData ??= CombatJobNativeData.LoadEmbedded();
        return DsrDragoonNativeStatusProfileFor(job, level, numerical) is { } selected
            ? liveJobData.WithDsrDragoonStatus90(job, level, selected) : liveJobData;
    }
}
