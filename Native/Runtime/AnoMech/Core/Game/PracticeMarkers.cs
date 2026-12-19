using System;
using System.Linq;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Game;

internal interface IRoomMarkerInput
{
    bool ToggleSign(Sign sign, SimCharacter target);
    bool EditWaymarks(WaymarkSlot? only, Waymark[] points);
}

public sealed partial class Game
{
    internal IRoomMarkerInput? RoomMarkers { get; set; }
    internal bool MarkersReady => !disposed && ZoneReady && World.Map.IsInInstance;

    internal bool TryToggleSign(Sign sign, ulong objectId)
    {
        if (!MarkersReady || !Enum.IsDefined(sign) || (uint)objectId is 0 or 0xE0000000 ||
            Natives.BattleCharas.LocalPlayer is not { Exists: true } local) return false;
        if (Mode == SessionMode.Local && local.GameObjectId.Id == objectId)
            return World.Party.ToggleMark(sign, local);
        if (SignTarget(objectId) is not { Proxy: { } proxy } target) return false;
        if (Mode != SessionMode.Local) return RoomMarkers?.ToggleSign(sign, target) == true;
        return World.Party.ToggleMark(sign, proxy);
    }

    internal SimCharacter? SignTarget(ulong objectId)
    {
        var target = World.Party.AllMembers().FirstOrDefault(a => a.GameObjectId.Id == objectId)
            ?? World.Children.OfType<SimEnemy>().FirstOrDefault(a => a.Targetable && a.GameObjectId.Id == objectId);
        return target is { IsActive: true, Proxy.Exists: true } ? target : null;
    }

    internal bool TryEditWaymarks(WaymarkSlot? only, Waymark[] points)
    {
        if (!MarkersReady) return false;
        return Mode == SessionMode.Local
            ? World.Waymarks.Edit(only, points)
            : RoomMarkers?.EditWaymarks(only, points) == true;
    }
}
