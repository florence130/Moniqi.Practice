#nullable enable

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private readonly record struct PressArea(object? LeyLines, string? GroundInstance, object? MultiCenter, object? Aura);

    private PressArea PrepareArea(ref PressRequest request, in AdmittedPress actor)
    {
        var (skill, native, caster, _) = actor;
        var sequence = request.Sequence;
        var targets = request.Targets;
        var leyLines = PrepareDsrLeyLinesInput(skill, sequence, targets, request.Healing, request.Ground, request.NativeSequence, native);
        var ground = PrepareGroundPlacement(skill, sequence, request.Ground, caster);
        if (ground != null && pendingGroundPlacements[sequence].Rule.Kind == "periodic")
            targets = [source];
        SynchronizeGroundRecipients();
        var multiCenter = PrepareMultiCenterHealing(skill, sequence, request.Healing, targets, request.Friends ?? targets, native);
        if (multiCenter != null)
            targets = [source];
        var aura = PrepareAuraInput(skill, sequence, request.Healing, targets, request.Friends ?? targets, native, caster);
        if (aura != null)
            targets = [source];
        request = request with
        {
            Targets = targets
        };
        return new(leyLines, ground, multiCenter, aura);
    }

    private bool ValidatePressTargets(in PressRequest request, in AdmittedPress actor)
    {
        var (skill, native, caster, _) = actor;
        var healing = request.Healing;
        // The button targets the caster. Shield recipients are selected at release.
        var selfAreaHeal = healing && (UsesLevel80JobRules || profile.Level == 90 || profile.Level == 100 &&
            transport is OwnedWorldCombatTransport { UsesLevel100Rules: true }) && skill.AoeHeal && skill.DamagePotency == 0 &&
            skill.PetCommandEffectActionId == 0 && job is ("WHM" or "SCH" or "AST" or "SGE") &&
            native is { HasTargetPermissions: true, CanTargetSelf: true, CanTargetHostile: false, CastType: 2, Range: 0, EffectRange: > 0 };
        var snapshotArea = DirectTargets.ReleaseArea && request.DeferNative && !healing && skill.CastSeconds > 0 &&
            native is { EffectRange: > 0, CastType: > 1 };
        var primary = request.Targets[0];
        var partyArea = skill.AoeHeal && (skill.LayeredBarrier || HealingPayloadPartyArea(skill));
        foreach (var target in request.Targets)
        {
            var skipRange = selfAreaHeal && (target == source || friendlyParty.Contains(target)) ||
                snapshotArea && target != primary || partyArea;
            if (PressTargetAvailable(actor, target, primary, healing, skipRange))
                continue;
            if (!ManualTargeting)
                throw new InvalidOperationException("The source input references a stale or dead target.");
            UnsupportedActionReason = "Input target unavailable or outside the action range.";
            return false;
        }
        return true;
    }

    private bool PressTargetAvailable(in AdmittedPress actor, CombatActorToken target, CombatActorToken primary,
        bool healing, bool skipRange)
    {
        if (target.WorldId != source.WorldId || target.Generation != source.Generation ||
            !transport.TryRead(target, out var state, out _) || state == null || state.Alive == actor.Skill.Resurrection ||
            healing == (actor.Caster.Hostile != state.Hostile))
            return false;
        if (actor.Native.HasTargetPermissions && healing && target != source && !state.PartyMember &&
            !actor.Native.CanTargetAlly)
            return false;
        return skipRange || WithinActionRange(actor.Caster, state, actor.Native, primary, !healing);
    }
}
