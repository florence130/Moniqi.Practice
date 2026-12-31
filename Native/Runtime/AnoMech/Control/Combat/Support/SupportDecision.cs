#nullable enable
using AnoMech.Core.Combat;

namespace AnoMech.Control;

internal readonly record struct SupportDecision
{
    public bool Complete { get; }
    public PartySupportPlan? Plan { get; }

    private SupportDecision(PartySupportPlan? plan) => (Complete, Plan) = (true, plan);

    internal static SupportDecision Continue => default;
    internal static SupportDecision Wait => new(null);
    internal static SupportDecision FromPlan(PartySupportPlan? plan) => plan == null ? Continue : Selected(plan);
    internal static SupportDecision Selected(PartySupportPlan plan) => new(plan);
}
