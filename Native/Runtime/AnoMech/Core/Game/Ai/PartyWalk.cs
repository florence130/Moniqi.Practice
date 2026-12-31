using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;

namespace AnoMech.Core.Game.Ai;

internal readonly record struct PartyWalk(SimWorld World, PartyRole Role, SimCharacter Member, Vector3 Target, float Speed,
    bool Precise, bool Steered, float? SafeUntil, float? CastDeadline, float Cue)
{
    internal void Start()
    {
        if (!ReferenceEquals(World.Party.Get(Role), Member)) return;
        Member.PlannedDepartureAt = null;
        if (Precise) Member.MovePreciselyTo(Target, Speed);
        else Member.MoveTo(Target, Speed);

        // Snapshot windows use the world clock. Caster deadlines are relative to the order's cue.
        var now = World.Events.Elapsed;
        var remaining = (SafeUntil - now) ?? (CastDeadline - Cue);
        if (remaining is not { } duration || Member.MoveDestination == null) return;
        Member.CastMoveDeadline = SafeUntil ?? (now + CastDeadline - Cue);
        Member.CastMoveSpeed = GuaranteedSpeed(duration);
        var castRemaining = SafeUntil.HasValue ? World.Party.CastRemainingForNavigation(Member)
            : Member.Casting.IsCasting ? Member.Casting.Total * (1 - Member.Casting.Progress) : 0f;
        if (castRemaining <= 0) return;
        if (SafeUntil.HasValue && CombatCastMovement.CanWalkDuringCast(Member) &&
            !World.Party.IsUsingLimitBreak(Member) && !LimitBreakHandler.IsLimitBreak(Member.Casting.ActionId)) return;
        Member.TryPauseNavigationForCast(now, castRemaining);
    }

    private float GuaranteedSpeed(float duration)
    {
        if (Steered && SafeUntil.HasValue) return AiManager.SteeredRunSpeed;
        return Member.LimitSprintSpeed && Member.FindStatus(50)?.RemainingTime < duration ? AiManager.RunSpeed : Speed;
    }
}
