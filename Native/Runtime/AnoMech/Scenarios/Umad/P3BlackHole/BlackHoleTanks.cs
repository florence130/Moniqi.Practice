using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Umad.P3BlackHole;

internal abstract class BlackHoleTanks(UmadP3BlackHoleState run, SimWorld simulation)
{
    protected readonly UmadP3BlackHoleState state = run;
    protected readonly SimWorld world = simulation;
    protected const float ThunderClearDistance = 10f;
    private const float ThunderClearanceInterval = 0.4f;

    internal abstract void Opening(AiManager ai, float offset);
    internal abstract void FirstThunder(AiManager ai, float offset);
    internal abstract void SecondThunder(AiManager ai, float offset);
    internal abstract void AnchorForImplosion();
    internal virtual void Finish(AiManager ai, float offset) { }
    protected abstract void EnforceClearance(PartyRole first, PartyRole? second);

    // Do not reissue clearance moves during a swap. Doing so cancels the tank handoff.
    protected void Clearance(ThunderIIIAssignment plan, float offset, float from, float swapStart, float swapLand, float until)
    {
        var (first, second) = ThunderIIIPlanning.Roles(plan);
        for (var t = offset + from; t < offset + swapStart; t += ThunderClearanceInterval)
            world.Events.Add(t, () => EnforceClearance(first, second));
        var excluded = second ?? first;
        for (var t = offset + swapLand; t <= offset + until; t += ThunderClearanceInterval)
            world.Events.Add(t, () => EnforceClearance(excluded, null));
    }

    protected IAiMove SwapThunderTanks(ThunderIIIAssignment plan)
    {
        var (first, second) = ThunderIIIPlanning.Roles(plan);
        if (second is not { } secondRole) return AiMove.Create().NaturalOrder();
        var a = world.Party.Get(first);
        var b = world.Party.Get(secondRole);
        if (a is null || b is null) return AiMove.Create().NaturalOrder();

        var coords = new Vector2?[8];
        coords[(int)secondRole] = new Vector2(a.Position.X, a.Position.Z);
        coords[(int)first]      = new Vector2(b.Position.X, b.Position.Z);
        return AiMove.Create(coords).NaturalOrder();
    }
}
