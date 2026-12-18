#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private readonly Dictionary<string, (uint Action, CombatActorToken Target)> utilityInputs = [];

    private bool ApplyManualUtility(JsonElement emitted)
    {
        if (transport is not OwnedWorldCombatTransport owned || Origin(emitted) is not { } origin ||
            !utilityInputs.Remove(origin, out var input) || cancelledInputs.Contains(origin)) return false;
        var payload = emitted.GetProperty("args")[0];
        var action = input.Action;
        if (payload.GetProperty("actionId").GetUInt32() != action ||
            payload.GetProperty("targetKind").GetString() != (action == 7571 ? "party" : "enemy") ||
            payload.GetProperty("skill").GetString() != (action switch { 16 => "SHIELD_BASH", 7540 => "LOW_BLOW", _ => "RESCUE" }))
            throw new InvalidOperationException("Utility identity changed after input.");
        if (!transport.TryRead(source, out var owner, out _) || owner is not { Alive: true } ||
            !transport.TryRead(input.Target, out var target, out _) || target is not { Alive: true, Targetable: true }) return false;
        if (action == 7571)
        {
            if (!target.PartyMember || target.Hostile || !friendlyParty.Contains(input.Target) || input.Target == source) return false;
            statusInputs.Remove(origin);
            var recipient = new GameObjectId { Id = input.Target.GameObjectId };
            var pull = owned.CanRescue(input.Target);
            var response = EmitInputEffect(origin, source, new(action, ActionType.Action, 0, (ushort)action, 0, 0, owner.Rotation,
                owner.Position, AnimationTarget: recipient, Targets: [new(recipient, pull ? [ActionEffectEntry.Attract(30, 30, 1)]
                    : [ActionEffectEntry.ActionMarker(action)])], SourceSequence: nativeSequences.GetValueOrDefault(origin)));
            if (response == 0) throw new InvalidOperationException("Rescue release failed.");
            transport.Confirm(input.Target, response, 0, target.Health);
            nativeInputGlobals[origin] = presentedActions[(origin, action)] = response;
            releasedSequences.Add(origin);
            ConfirmNativeInput(origin, payload.GetProperty("applicationTime").GetDouble());
            if (pull) owned.Rescue(source, input.Target);
            return pull;
        }
        if (!target.Hostile) return false;
        // Shield Bash already emitted damage. Do not send a second action for its stun.
        if (action == 16 && (!hostileApplications.TryGetValue((origin, input.Target, "direct"), out var hit) ||
            hit is not { ActionId: 16, State: "applied", GlobalSequence: > 0 })) return false;
        if (action == 7540 && !releasedSequences.Contains(origin))
        {
            statusInputs.Remove(origin);
            if (!ReleaseStatusInput(origin, action, input.Target)) return false;
        }
        var applied = owned.StunOnHit(source, input.Target, action, out var reason);
        MeleeControlReason = reason;
        return applied;
    }
}

public sealed partial class OwnedWorldCombatTransport
{
    internal bool StunOnHit(CombatActorToken provider, CombatActorToken target, uint action, out string reason)
    {
        reason = "The original target is no longer eligible.";
        return Ready && IsFrameworkThread && Get(target).Actor is SimEnemy enemy &&
            (action == 16 ? Get(provider).Proxy.ClassJob == 19 : action == 7540 && Get(provider).Proxy.ClassJob is 19 or 21 or 32 or 37) &&
            enemy.ApplyOwnedStun(Get(provider).Actor.GameObjectId, action == 16 ? 6 : 5, world.Events.Elapsed, out reason);
    }

    internal bool CanRescue(CombatActorToken target) => Ready && IsFrameworkThread &&
        Get(target).Actor is ISimPartyMember && !Get(target).Actor.HasConfirmedKnockbackImmunity;

    internal void Rescue(CombatActorToken provider, CombatActorToken target)
    {
        if (!CanRescue(target)) return;
        var member = Get(target).Actor;
        var offset = member.Position - Get(provider).Actor.Position;
        offset.Y = 0;
        var distance = offset.Length();
        if (distance > 1) member.ApplyAttract(member.Position - offset / distance * MathF.Min(30, distance - 1), 30);
    }
}
