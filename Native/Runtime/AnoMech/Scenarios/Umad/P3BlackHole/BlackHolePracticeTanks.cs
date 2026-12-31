using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Umad.P3BlackHole.BlackHoleArena;

namespace AnoMech.Scenarios.Umad.P3BlackHole;

internal sealed class BlackHolePracticeTanks(UmadP3BlackHoleState run, SimWorld simulation) : BlackHoleTanks(run, simulation)
{
    internal override void Opening(AiManager ai, float offset)
    {
        ai.Move(offset + 7f, StackCentreTanksHoldBossesCentred);
        ai.Move(offset + 11f, StackCentre);
    }

    internal override void FirstThunder(AiManager ai, float offset)
    {
        world.Events.Add(offset + 39.4f, () => FollowExdeath(state.ThunderSet1, sprint: true));
        ai.Move(offset + 43.19f, () => SwapThunderTanks(state.ThunderSet1));
        Clearance(state.ThunderSet1, offset, 39.5f, 43.19f, 43.5f, 46.2f);
    }

    internal override void SecondThunder(AiManager ai, float offset)
    {
        ai.Move(offset + 80f, StackCentre);
        world.Events.Add(offset + 82f, () => FollowExdeath(state.ThunderSet2, sprint: false));
        ai.Move(offset + 84.5f, () => SwapThunderTanks(state.ThunderSet2));
        Clearance(state.ThunderSet2, offset, 80.5f, 84.5f, 84.9f, 87.5f);
    }

    internal override void AnchorForImplosion() =>
        world.Party.Get(PartyRole.MainTank)?.MoveTo(state.KefkaPosition[3].Rotate(1).Apply(new Vector3(0f, 0f, -5f)));

    private static IAiMove StackCentreTanksHoldBossesCentred() =>
        AiMove.Create(
            new(6.0f, 0f),
            new(-3.8f, 0f),
            new(0f, 0f),
            new(0f, 0f),
            new(0f, 0f),
            new(0f, 0f),
            new(0f, 0f),
            new(0f, 0f)).NaturalOrder();

    private void FollowExdeath(ThunderIIIAssignment plan, bool sprint)
    {
        if (state.ScenarioObjects.Exdeath is not { } exdeath) return;
        var (first, _) = ThunderIIIPlanning.Roles(plan);
        if (world.Party.Get(first) is not { } member || !member.IsAlive()) return;
        if (!sprint)
        {
            member.Follow(exdeath);
            return;
        }
        (member as ISimPartyMember)?.UseSprint(3.5f);
        member.Follow(exdeath, speed: AiManager.SprintSpeed);
    }

    protected override void EnforceClearance(PartyRole first, PartyRole? second)
    {
        if (second.HasValue) SeparateTanks(first, second.Value);
        if (state.ScenarioObjects.Exdeath is not { } boss || !boss.IsAlive()) return;
        var bossPos = new Vector2(boss.Position.X, boss.Position.Z);
        foreach (var (role, member) in world.Party.FilledSlots())
        {
            if (role == first || role == second || !member.IsAlive()) continue;
            var offset = new Vector2(member.Position.X, member.Position.Z) - bossPos;
            if (offset.LengthSquared() >= ThunderClearDistance * ThunderClearDistance) continue;
            var dir = offset.LengthSquared() > 1e-4f ? Vector2.Normalize(offset) : Vector2.UnitX;
            MoveInsideArena(member, bossPos + dir * ThunderClearDistance);
        }
    }

    private void SeparateTanks(PartyRole first, PartyRole second)
    {
        if (world.Party.Get(first) is not { } a || !a.IsAlive()) return;
        if (world.Party.Get(second) is not { } b || !b.IsAlive()) return;
        var origin = new Vector2(a.Position.X, a.Position.Z);
        var offset = new Vector2(b.Position.X, b.Position.Z) - origin;
        if (offset.LengthSquared() >= ThunderClearDistance * ThunderClearDistance) return;
        var away = origin.LengthSquared() > 1e-4f ? Vector2.Normalize(-origin) : -Vector2.UnitY;
        MoveInsideArena(b, origin + RotateVec(away, MathF.PI / 2f) * ThunderClearDistance);
    }

    private static void MoveInsideArena(SimCharacter member, Vector2 target)
    {
        const float radius = ArenaRadius - 1f;
        if (target.LengthSquared() > radius * radius) target = Vector2.Normalize(target) * radius;
        member.MoveTo(new Vector3(target.X, 0f, target.Y));
    }
}
