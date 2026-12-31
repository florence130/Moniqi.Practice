#nullable enable
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private readonly record struct AdmittedPress(CombatJobModelAction Skill, CombatJobActionMetadata Native,
        CombatActorState Caster, bool Seraphism);

    private bool CanStartPress(in PressRequest request)
    {
        var action = request.Action;
        Guard();
        if (ResurrectionActionLocked)
        {
            UnsupportedActionReason = "Only movement is available during resurrection protection.";
            return false;
        }
        UnsupportedActionReason = MnkMovementDenial(action) ?? (MnkEarthEnabled ? null : CombatMnkNativeAdmission.Denial(job, profile.Level, action));
        if (UnsupportedActionReason != null)
            return false;
        ObserveBrotherhoodLifetime();
        if (MnkEarthEnabled && action == "EARTHS_REPLY" && Resource("EARTHS_RESOLVE") > 0 && transport is ICombatMnkEarthTransport earth &&
            !earth.HasOwnedMnkEarthStatus(source, "EARTHS_RESOLVE", CombatMnkEarthRules.Rule.ResolveStatus))
            throw new InvalidOperationException("Enhanced Earth's Reply requires its confirmed owned native Resolve status.");
        if (SourceDeathStateReason != null)
            throw new InvalidOperationException(SourceDeathStateReason);
        if (request.Ground is { } location &&
            (!float.IsFinite(location.X) || !float.IsFinite(location.Y) || !float.IsFinite(location.Z)))
            throw new InvalidOperationException("A ground input requires finite coordinates.");
        return true;
    }

    private void ValidateCapacity(in PressRequest request)
    {
        var targets = request.Targets;
        if (sequences.Count >= 4096 || targets.Count is < 1 or > 16 ||
            request.Healing && targets.Count > 8 || targets.Distinct().Count() != targets.Count)
            throw new InvalidOperationException("The source input or target capacity is invalid.");
    }

    private bool TryAdmitPress(in PressRequest request, out AdmittedPress admitted, out Action? move)
    {
        admitted = default;
        move = null;
        var skill = ResolvePressAction(request);
        if (skill == null)
            return false;
        var targets = request.Targets;
        var healing = request.Healing;
        if (!TryPrepareMnkMovement(request.Action, targets, healing, request.Ground, out move))
            return false;
        PrepareMeleeUtility(skill, targets, healing);
        PrepareRoleResistance(skill, targets, healing);
        if (!CheckPartySelection(request, skill))
            return false;

        var native = request.Sword.HasValue ? NativeMetadata(skill.ActionId) : metadata(skill.ActionId);
        if (native == null || !transport.TryRead(source, out var caster, out _) || caster is not { Alive: true } ||
            caster.LocalPlayer != localPlayer || localPlayer && request.NativeSequence == 0 &&
            !(request.Manual && request.DeferNative && skill.ActionId == 8324 && localStarCommand != null &&
              request.Sequence == localStarCommand && pendingManual.ContainsKey(request.Sequence) && CanDetonateStar))
            throw new InvalidOperationException("The source action cannot be admitted without native ownership and metadata.");
        if (request.FinishWithoutTarget && !CanFinishWithoutTarget(request, skill, native))
            return false;
        var seraphism = SeraphismEnabled100 && skill.ActionId == SeraphismAction;
        if (seraphism && (!healing || targets.Count != 1 || targets[0] != source || !friendlyParty.Contains(source) ||
            native is not { HasTargetPermissions: true, CanTargetSelf: true, CanTargetParty: false, Range: 0, EffectRange: 0 } ||
            !CanReleaseSeraphism()))
            return false;
        ValidateEnemyAreaInput(skill, targets, healing, native);
        if (CombatPersistentPetRules.Embedded.Find(job, skill.ActionId, profile.Level) != null &&
            (!healing || targets.Count != 1 || targets[0] != source || !native.HasTargetPermissions || !native.CanTargetSelf))
            throw new InvalidOperationException("A persistent summon requires its exact owned self spell input.");
        admitted = new(skill, native, caster, seraphism);
        return true;
    }

    private CombatJobModelAction? ResolvePressAction(in PressRequest request)
    {
        var skill = ActionByKey(request.Action);
        if (skill == null || !skill.Ready)
            return null;
        if (request.Sword is { } sword)
        {
            if (!RedMageSwordsEnabled || sword is < 45960 or > 45962 || skill.ActionId != sword - 45960 + 7527 ||
                Resource("MANAFICATION") <= 0 || request.Healing || request.Targets.Count != 1)
                return null;
            skill = skill with
            {
                ActionId = sword
            };
        }
        if (request.Mudra.HasValue && (job != "NIN" || (!UsesLevel80JobRules && !selectedJob90 && JobRotationProfile != CombatNinja90Rotation.Level100) ||
            CombatJobNativeData.ContinuationMudraId(skill.ActionId) != request.Mudra))
            throw new InvalidOperationException("The accepted mudra does not match the selected sign.");
        if (request.Mudra.HasValue && !CanContinueMudra)
            return null;
        return skill;
    }

    private void CaptureBarrierStacks(string sequence, CombatJobModelAction skill)
    {
        var jobId = CombatJobCatalog.Jobs.Single(entry => entry.Key == job).JobId;
        var rule = CombatPercentBarrierRules.Embedded.Find(jobId, skill.ActionId, profile.Level);
        if (rule?.StackPercentages == null)
            return;
        var resource = snapshot.GetProperty("resources").EnumerateArray()
            .FirstOrDefault(item => item.GetProperty("key").GetString() == rule.StackResource);
        inputBarrierStacks[sequence] = resource.ValueKind == JsonValueKind.Object
            ? (int)resource.GetProperty("value").GetDecimal()
            : 0;
    }

    private bool CheckPartySelection(in PressRequest request, CombatJobModelAction skill)
    {
        ValidatePartner();
        ValidateFriendlyLinks();
        var targets = request.Targets;
        var partyOnly = request.Action == "CLOSED_POSITION";
        var friendlyOnly = ManualTargeting && skill.ActionId is 7571 or 7537 ||
            TankStatusProfile != null && request.Action == "INTERVENTION";
        if (partyOnly || friendlyOnly)
        {
            var otherMember = targets.Count == 1 && targets[0] != source && friendlyParty.Contains(targets[0]);
            if (partyOnly && !otherMember)
                throw new InvalidOperationException("Closed Position requires another owned party target.");
            if (friendlyOnly && (!request.Healing || !otherMember))
                return false;
        }
        return true;
    }

    private bool CanFinishWithoutTarget(in PressRequest request, CombatJobModelAction skill, CombatJobActionMetadata native)
    {
        if (job != "DNC" || !(UsesLevel100JobRules || selectedManual90 || UsesLevel80JobRules && ManualTargeting) ||
            !request.Healing || request.Targets.Count != 1 || request.Targets[0] != source ||
            native is not { CanTargetSelf: true, Range: 0, CastType: 2, EffectRange: > 0 })
            return false;
        return skill.ActionId switch
        {
            16192 => Resource("STANDARD_DANCE") == 2,
            16196 => Resource("TECHNICAL_DANCE") == 4,
            _ => false
        };
    }
}
