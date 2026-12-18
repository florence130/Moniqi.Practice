#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private bool SelectedMnkMovement => SelectedMnk100 || job == "MNK" && selectedJob90;

    private string? MnkMovementDenial(string action)
    {
        if (action != CombatMnkMovementAdmission.Key || job != "MNK") return null;
        if (!SelectedMnkMovement)
            return CombatMnkMovementAdmission.Denial(job, profile.Level, MnkEarthEnabled, action, Mnk100Enabled);
        if (metadata(CombatMnkMovementAdmission.ActionId) is not { ActionId: CombatMnkMovementAdmission.ActionId,
            HasTargetPermissions: true, CanTargetSelf: false, CanTargetParty: true, CanTargetHostile: true,
            CastType: 1, Range: CombatMnkMovementAdmission.Range })
            return CombatMnkMovementAdmission.Profile + ": Thunderclap requires its single-target movement metadata.";
        if (transport is not OwnedWorldCombatTransport owned || !owned.CanStartThunderclap(source, localPlayer))
            return CombatMnkMovementAdmission.Profile + ": Thunderclap requires a living, movable Monk in the active party.";
        return null;
    }

    // Run after sequence replay and before any source mutations. A friendly target uses the
    // bridge's friendly input lane without generating a healing event.
    private bool TryPrepareMnkMovement(string action, IReadOnlyList<CombatActorToken> targets, bool healing,
        Vector3? groundPosition, out Action? move)
    {
        move = null;
        if (action != CombatMnkMovementAdmission.Key || !SelectedMnkMovement) return true;
        if (targets.Count == 1 && !groundPosition.HasValue && transport is OwnedWorldCombatTransport owned &&
            owned.PrepareThunderclap(source, targets[0], localPlayer, healing) is { } commit)
        {
            move = commit;
            return true;
        }
        UnsupportedActionReason = CombatMnkMovementAdmission.Profile + ": Thunderclap needs a reachable enemy or another living party member and a clear path.";
        return false;
    }
}

public sealed partial class OwnedWorldCombatTransport
{
    internal bool CanStartThunderclap(CombatActorToken source, bool local)
    {
        if (!TryRead(source, out var state, out _) || state is not { Alive: true, Hostile: false, PartyMember: true } ||
            state.LocalPlayer != local) return false;
        var binding = Get(source);
        var actor = binding.Actor;
        return binding.Proxy.ClassJob == 20 && actor.IsAlive() && !actor.MovementLocked && !actor.ActionsLocked &&
            !actor.IsForcedMoving && !actor.ActorControl.Confused;
    }

    internal Action? PrepareThunderclap(CombatActorToken source, CombatActorToken target, bool local, bool friendly)
    {
        if (source == target || !CanStartThunderclap(source, local) || !TryRead(target, out var state, out _) ||
            state is not { Alive: true, Targetable: true } || state.Hostile == friendly || state.PartyMember != friendly)
            return null;
        var actor = Get(source).Actor;
        var recipient = Get(target).Actor;
        if (!recipient.IsAlive() || ReferenceEquals(actor, recipient) ||
            actor.ClientPosition is not { } displayed || recipient.ClientPosition is not { } displayedTarget ||
            !(Vector3.Distance(displayed, displayedTarget) <= CombatMnkMovementAdmission.Range + actor.HitboxRadius + recipient.HitboxRadius) ||
            CombatNavigationActions.ThunderclapLanding(actor.Position, actor.HitboxRadius, recipient.Position,
                recipient.HitboxRadius, world.Obstacles, world.IsOutsideArena, displayed) is not { } landing)
            return null;

        // The instant action and the source charge are committed in the same framework call.
        return () =>
        {
            actor.StopMoving();
            actor.MoveBySkill(landing, CombatMnkMovementAdmission.ActionId);
        };
    }
}
