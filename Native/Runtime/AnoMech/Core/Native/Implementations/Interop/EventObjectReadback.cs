using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine;

namespace AnoMech.Core.Native.Implementations.Interop;

internal static unsafe class EventObjectReadback
{
    internal static object Capture(IReadOnlyDictionary<uint, uint> owned)
    {
        var manager = EventObjectManager.Instance();
        var rows = new List<object>();
        var pool = new List<object>();
        var matched = new HashSet<uint>();
        if (manager != null)
            for (var slot = 0; slot < 40; slot++)
            {
                GameObject* obj = manager->EventObjects[slot];
                if (obj == null) continue;
                pool.Add(new { Slot = slot, EntityId = obj->EntityId, BaseId = obj->BaseId, Kind = obj->ObjectKind.ToString() });
                if (obj->ObjectKind != ObjectKind.EventObj ||
                    !owned.TryGetValue(obj->EntityId, out var baseId) || obj->BaseId != baseId) continue;
                var eventObject = (EventObject*)obj;
                var effects = new List<string>();
                LayoutInstanceDiagnostics.CollectLiveEffects((ILayoutInstance*)obj->SharedGroupLayoutInstance, 3, effects);
                rows.Add(new
                {
                    Slot = slot, EntityId = obj->EntityId, EObjId = obj->BaseId, EventState = obj->EventState,
                    SharedTimelineState = eventObject->SharedTimelineState, Arg = eventObject->Arg, Flags = eventObject->Flags,
                    WorldPosition = new { X = obj->Position.X, Y = obj->Position.Y, Z = obj->Position.Z },
                    SharedGroup = LayoutInstanceDiagnostics.Describe(obj->SharedGroupLayoutInstance),
                    LiveEffects = effects.ToArray()
                });
                matched.Add(obj->EntityId);
            }
        return new
        {
            Available = manager != null, Count = rows.Count, Actors = rows.ToArray(),
            Pool = pool.ToArray(),
            MissingOwnedEntities = owned.Keys.Where(id => !matched.Contains(id)).ToArray(),
            Scope = "Read-only exact owned entity/base identity, typed native state and attached SharedGroup; not pixel or audible acceptance."
        };
    }
}
