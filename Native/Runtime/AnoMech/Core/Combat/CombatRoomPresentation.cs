using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Combat;

// IDs refer to a particular placement or confirmed native summon. Receivers
// look up the assets locally and never run the action that created the view.
public readonly record struct RoomGroundView(Guid Instance, uint Action, float X, float Y, float Z, int Charges);
public readonly record struct RoomSummonView(Guid Instance, uint PetRow, float X, float Y, float Z, float Rotation);

public sealed partial class CombatJobModelBridge
{
    internal void CollectRoomFields(List<RoomGroundView> views)
    {
        foreach (var placement in groundPlacements.Values)
            if (placement.Presentation is { Disposed: false } field) views.Add(field.RoomView());
        if (bunshinIndicator is { Disposed: false } shadow) views.Add(shadow.RoomView());
    }

}

public sealed partial class OwnedWorldCombatTransport
{
    internal Action<CombatActorToken, Guid, ActionEffectData>? ForwardRoomPetAction { get; set; }

    internal RoomSummonView? RoomSummon(CombatActorToken owner)
    {
        if (!summonedPawns.TryGetValue(owner, out var slot)) return null;
        var proxy = slot.State switch
        {
            "ready" when slot.Pawn is { IsActive: true, Proxy: { Exists: true } pet } &&
                         pet.EntityId == slot.Token?.EntityId => pet,
            "registered" when enteredCarbuncle != null => Get(owner).Proxy,
            _ => null
        };
        if (proxy == null) return null;
        if (slot.RoomId == Guid.Empty) slot.RoomId = Guid.NewGuid();
        var point = proxy.Position;
        return new(slot.RoomId, slot.Source.Rule.PetRow, point.X, point.Y, point.Z, proxy.Rotation);
    }

    internal static bool RoomPetHelper(CombatTimedSummonRule rule, uint action) =>
        rule.Helpers.Any(helper => helper.ActionId == action) ||
        rule.PetRow == 6 && action == EmbraceActionId || rule.PetRow == 15 && action == SeraphicVeilActionId ||
        rule.PetRow == 17 && action == 38512;

    private void ObserveRoomPetAction(CombatActorToken emitter, ActionEffectData action)
    {
        if (ForwardRoomPetAction == null || action.SourceSequence != 0) return;
        foreach (var (owner, slot) in summonedPawns)
        {
            if (slot.Token != emitter || !RoomPetHelper(slot.Source.Rule, action.ActionId) ||
                RoomSummon(owner) is not { } view) continue;
            ForwardRoomPetAction(owner, view.Instance, action);
            return;
        }
    }
}
