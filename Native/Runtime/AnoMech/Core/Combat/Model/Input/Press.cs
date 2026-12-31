#nullable enable
using System.Collections.Generic;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    // The wire fingerprint always uses the caller's original targets. Area effects and
    // resurrection can select different recipients after the replay check.
    private readonly record struct PressRequest(
        string Action, string Sequence, IReadOnlyList<CombatActorToken> Targets, bool Healing, bool DeferNative,
        IReadOnlyList<CombatActorToken>? Friends, ushort NativeSequence, System.Numerics.Vector3? Ground,
        uint? Mudra, uint? Sword, bool FinishWithoutTarget, bool Manual)
    {
        internal string Fingerprint() => JsonSerializer.Serialize(new
        {
            action = Action,
            targets = Targets,
            healing = Healing,
            friendlyTargets = Friends,
            ground = Ground is { } point ? new
            {
                point.X,
                point.Y,
                point.Z
            } : null,
            acceptedMudraId = Mudra,
            redMageSwordId = Sword,
            finishWithoutTarget = FinishWithoutTarget
        });
    }

    public bool Press(string action, string sequence, IReadOnlyList<CombatActorToken> targets,
        bool healing = false, bool deferNative = false, IReadOnlyList<CombatActorToken>? friendlyTargets = null,
        ushort nativeSequence = 0, System.Numerics.Vector3? groundPosition = null, uint? acceptedMudraId = null,
        uint? redMageSwordId = null, bool finishWithoutTarget = false, bool manualRequest = false)
    {
        var request = new PressRequest(action, sequence, targets, healing, deferNative, friendlyTargets,
            nativeSequence, groundPosition, acceptedMudraId, redMageSwordId, finishWithoutTarget, manualRequest);
        if (!CanStartPress(request))
            return false;
        var fingerprint = request.Fingerprint();
        if (sequences.TryGetValue(sequence, out var retained))
        {
            if (retained.Fingerprint != fingerprint)
                throw new InvalidOperationException("A source sequence changed its frozen action or targets.");
            return retained.Accepted;
        }

        ValidateCapacity(request);
        if (!TryAdmitPress(request, out var actor, out var move))
            return false;
        var sequenceAccepted = false;
        JsonElement result;
        PressSupport support;
        try
        {
            partnerBinding?.CaptureInput(sequence);
            var area = PrepareArea(ref request, actor);
            if (!ValidatePressTargets(request, actor))
                return false;
            if (ManualTargeting && deferNative && move == null &&
                !TryPrepareManualMovement(actor.Native, request.Targets[0], groundPosition, out move))
                return false;

            CaptureBarrierStacks(sequence, actor.Skill);
            support = PrepareSupport(ref request, actor, area);
            var modifiers = CapturePressModifiers(request, actor, support);
            result = DispatchPress(request, actor.Skill.ActionId, area, support, modifiers);
            sequenceAccepted = result.GetProperty("accepted").GetBoolean();
            sequences.Add(sequence, (fingerprint, sequenceAccepted, sequenceAccepted ? CurrentAiBonus : default));
            if (sequenceAccepted)
                AcceptPress(request, actor, area, support, modifiers);
        }
        finally
        {
            if (!sequenceAccepted)
                DiscardProvisionalInput(sequence);
        }

        // A refusal can advance the source clock or return other actors' events.
        ReadState(result.GetProperty("state"));
        if (!sequenceAccepted || Faulted)
            return false;
        if (collective is { Channeling: true } channel && transport is OwnedWorldCombatTransport world)
            EndCollective(world, channel, snapshot.GetProperty("time").GetDouble());
        if (move != null)
        {
            if (pendingManual.TryGetValue(sequence, out var held))
                held.Move = move;
            else
                move();
        }
        return deferNative || !actor.Seraphism && support.Pepsis == null || CompleteInput(sequence);
    }
}
