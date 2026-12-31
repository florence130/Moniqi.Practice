#nullable enable
using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private PetCommandInput? activePetChannel;
    private readonly FeyUnionPresentation union = new();
    internal SimTether? FeyUnionBeam => union.Beam;
    internal CombatActorState? FeyUnionRecipient { get; private set; }

    private void StartPetChannel(PetCommandInput input)
    {
        ClearPetChannel();
        activePetChannel = input;
        if (input is { Rule.EffectActionId: 7438, Emitter: { } fairy } && transport is OwnedWorldCombatTransport native)
            native.SetFairyChannel(source, fairy, true);
        SynchronizePetChannelView();
    }

    private void ClearPetChannel()
    {
        if (activePetChannel is { Rule.EffectActionId: 7438, Emitter: { } fairy } && transport is OwnedWorldCombatTransport native)
            native.SetFairyChannel(source, fairy, false);
        activePetChannel = null;
        FeyUnionRecipient = null;
        union.Clear();
    }

    private void ValidatePetChannel()
    {
        if (activePetChannel is not { } input) return;
        if (TryResolveChannel(input, out _)) return;
        // Only the original command may consume its channel resource. Range loss skips a pulse.
        var reply = dispatch(new { op = "retirePetChannel", id, instance = input.Instance });
        if (reply.GetProperty("retired").GetBoolean() ||
            reply.GetProperty("state").GetProperty("petCommandEffects").EnumerateArray().Any(frame =>
                frame.GetProperty("instance").ValueEquals(input.Instance) && frame.GetProperty("retired").GetBoolean()))
            ClearPetChannel();
    }

    // A valid channel can be out of range. Only its in-range recipient may get a beam or pulse.
    private bool TryResolveChannel(PetCommandInput input, out CombatActorState? recipient)
    {
        recipient = null;
        if (input.Emitter is not { } emitter || input.Recipients is not [var token] ||
            !input.AppliedTargets.Contains(token) || input.RetiredTargets.Contains(token) ||
            !SameRecipientLife(input.Origin, token) ||
            !transport.TryRead(source, out var owner, out _) || owner is not { Alive: true } ||
            !transport.TryRead(token, out var actor, out _) || actor is not { Alive: true } ||
            !transport.TryRead(emitter, out var pet, out _) || pet is not { Alive: true } ||
            !Summons.Any(view => view.State == "ready" && view.Pawn == emitter && input.Owns(view))) return false;
        var range = input.Rule.ContinuousRange;
        if (Vector3.DistanceSquared(pet.Position, actor.Position) <= range * range) recipient = actor;
        return true;
    }

    private bool InPetChannelRange(PetCommandInput input, CombatActorToken target) =>
        ReferenceEquals(activePetChannel, input) && TryResolveChannel(input, out var recipient) && recipient?.Token == target;

    private void SynchronizePetChannelView()
    {
        if (activePetChannel is not { Rule.EffectActionId: 7438 } input) return;
        TryResolveChannel(input, out var recipient);
        FeyUnionRecipient = recipient;
        if (FeyUnionRecipient == null || transport is not OwnedWorldCombatTransport native)
        {
            union.Clear();
            return;
        }
        native.PresentFeyUnion(union, input.Emitter!, FeyUnionRecipient.Token);
    }
}

public sealed partial class OwnedWorldCombatTransport
{
    internal void SetFairyChannel(CombatActorToken owner, CombatActorToken fairy, bool active)
    {
        if (!summonedPawns.TryGetValue(owner, out var slot) || slot.Token != fairy ||
            slot.Pawn is not { IsActive: true, Dead: false } pawn || slot.Channeling == active) return;
        slot.Channeling = active;
        if (active)
        {
            pawn.Follow(null);
            pawn.StopMoving();
        }
        else if (slot.Movement == FairyOrder.Follow && Ready && TryRead(owner, out var actor, out _) && actor is { Alive: true })
            pawn.Follow(Get(owner).Actor);
    }

    internal void PresentFeyUnion(FeyUnionPresentation view, CombatActorToken fairy, CombatActorToken target) =>
        view.Update(world, Get(fairy).Actor, Get(target).Actor);
}
