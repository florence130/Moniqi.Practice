using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private Dictionary<uint, int>? lightspeedCasts;

    // Query the source once on grant, outside the client's timing callback. The raw
    // cast time includes Lightspeed and spell speed, independently of Swiftcast.
    private void SynchronizeLightspeed()
    {
        if (Resource("LIGHTSPEED") <= 0)
        {
            lightspeedCasts = null;
            return;
        }
        if (lightspeedCasts != null) return;
        var spells = Actions().Where(a => a.Kind == "spell" && a.UnlockLevel <= profile.Level).ToArray();
        var times = new Dictionary<uint, int>();
        foreach (var button in spells)
        {
            var spell = button.LevelResolvedKey is { } key && key != button.Key
                ? spells.FirstOrDefault(a => a.Key == key) : button;
            if (spell == null) continue;
            var seconds = spell.Availability.GetProperty("castTime").GetDouble();
            if (seconds is >= 0 and < 60) times[button.ActionId] = (int)Math.Round(seconds * 1000);
        }
        // The native hotbar can query Malefic (3596) before issuing the synced spell.
        // The source catalog starts at Malefic III.
        if (times.TryGetValue(UsesLevel80JobRules ? 16555u : 25871u, out var malefic)) times[3596] = malefic;
        lightspeedCasts = times;
    }

    internal int LightspeedCastMilliseconds(SimPlayer player, uint action, int native)
    {
        if (native <= 0 || disposed || Faulted || lightspeedCasts == null ||
            !lightspeedCasts.TryGetValue(action, out var duration) || SourceDeathStateReason != null ||
            player is not { Dead: false, Proxy: { Exists: true, ClassJob: 33 } proxy } || proxy.Level != profile.Level ||
            player.EntityId != source.EntityId || player.GameObjectId.Id != source.GameObjectId ||
            player.FindStatus(841, player.GameObjectId) is not { RemainingTime: > 0 }) return native;
        return Math.Min(native, duration);
    }
}
