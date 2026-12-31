#nullable enable
using System.Collections.Immutable;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private readonly record struct PressSupport(
        ImmutableArray<CombatActorToken> Recipients, object? PetCommand, object? FriendlyLink,
        object? HealingPayload, object[]? Pepsis, object[]? LayeredRecipients, object? WhiteMageTarget,
        string? VitalTarget, bool StellarInput, bool PopsGround);

    private PressSupport PrepareSupport(ref PressRequest request, in AdmittedPress actor, in PressArea area)
    {
        var (skill, native, caster, _) = actor;
        var sequence = request.Sequence;
        var targets = request.Targets;
        var healing = request.Healing;
        PrepareResurrectionInput(skill, sequence, targets, healing, native, caster);
        if (skill.Resurrection)
            request = request with
            {
                Friends = targets
            };
        PrepareMnkFeintInput(skill, targets, healing);
        PrepareMeleeControlInput(skill, sequence, targets, healing);
        var petCommand = PreparePetCommand(skill, sequence, healing, targets, request.Friends);
        var link = PrepareFriendlyLink(skill, sequence, targets, healing, native);
        var payloadTargets = HealingPayloadPartyArea(skill) ? request.Friends ?? targets : targets;
        var payload = PrepareHealingPayload(skill, sequence, healing, payloadTargets);
        var pop = CombatGroundEffectRules.Embedded.Pop(job, skill.ActionId, profile.Level);
        var stellar = job == "AST" && skill.ActionId is 7439 or 8324 && UsesSelectedJobRules;
        var recipients = SelectRecipients(request, actor, area, petCommand != null, stellar, pop);
        var pepsis = PreparePepsis(skill, sequence, native, ref recipients);
        if (recipients.Length > 8 || pop == null && recipients.Length < 1)
            throw new InvalidOperationException("Invalid healing recipients.");
        var layers = PrepareLayeredRecipients(skill, sequence, healing, recipients);
        var whiteMage = PrepareDsrWhmInput(skill, sequence, healing, targets, recipients);
        PrepareDispelInput(skill, sequence, targets, recipients, healing, native, caster);
        var vital = PrepareVitalInput(skill, sequence, targets, recipients, healing, native, caster);
        PrepareSelectedRecovery(request, actor, recipients);
        return new(recipients, petCommand, link, payload, pepsis, layers, whiteMage, vital, stellar, pop != null);
    }

    private ImmutableArray<CombatActorToken> SelectRecipients(in PressRequest request, in AdmittedPress actor,
        in PressArea area, bool petCommand, bool stellar, CombatGroundEffectRule? pop)
    {
        if (petCommand)
            return petCommandInputs[request.Sequence].Recipients;
        // The source emits a stable party index for every pulse. Range is evaluated at the pulse.
        if (actor.Seraphism || stellar || UsesCollective && actor.Skill.ActionId == CollectiveAction)
            return friendlyParty;
        if (area.GroundInstance != null && pendingGroundPlacements[request.Sequence] is { Rule.Kind: "periodic" } placement)
            return placement.Recipients;
        if (pop != null && groundPlacements.TryGetValue(pop.Resource, out var ground))
            return GroundRecipients(ground);
        if (MnkEarthEnabled && actor.Skill.ActionId == CombatMnkEarthRules.Rule.ReplyAction)
            return MnkReplyRecipients(actor.Skill, request.Healing, request.Targets, request.Friends);
        if (request.Friends != null)
            return request.Friends.ToImmutableArray();
        return request.Healing ? request.Targets.ToImmutableArray() : [source];
    }

    private void PrepareSelectedRecovery(in PressRequest request, in AdmittedPress actor,
        ImmutableArray<CombatActorToken> recipients)
    {
        var (skill, native, caster, _) = actor;
        var targets = request.Targets;
        var target = targets[0];
        if (skill.DeathProtection)
        {
            var rule = CombatDeathProtectionRule.Find(job, skill.ActionId, profile.Level);
            var eligible = target == source
                ? request.Healing && native.CanTargetSelf
                : !request.Healing && rule?.AllowHostileBinding == true && native.CanTargetHostile;
            if (rule == null || targets.Count != 1 || recipients.Length != 1 || !native.HasTargetPermissions || !eligible)
                throw new InvalidOperationException("Death protection requires its exact reviewed self or hostile native input identity");
            deathInputTargets.Add(request.Sequence, target);
        }
        if (skill.AbsoluteHealing)
        {
            var rule = CombatAbsoluteHealingRules.Embedded.Find(job, skill.ActionId, profile.Level)
                ?? throw new InvalidOperationException("Absolute healing requires a matching native version profile.");
            if (!request.Healing || targets.Count != 1 || recipients.Length != 1 || recipients[0] != target ||
                !AbsoluteRecipientAllowed(native, caster, target))
                throw new InvalidOperationException("Absolute healing requires its single selected owned friendly recipient.");
            absoluteInputs.Add(request.Sequence, (rule, target));
        }
        if (CombatConditionalHealingRules.Embedded.Find(job, skill.ActionId, profile.Level) is { } conditional)
        {
            if (!request.Healing || targets.Count != 1 || target != source && (conditional.SelfOnly || !native.CanTargetParty))
                throw new InvalidOperationException("Conditional healing requires its permitted selected self/party target.");
            conditionalInputs.Add(request.Sequence, (conditional, target));
        }
    }
}
