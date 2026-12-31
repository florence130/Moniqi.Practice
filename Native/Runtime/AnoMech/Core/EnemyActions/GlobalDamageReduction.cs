using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using Moniqi.Control.Protocol;

namespace AnoMech.Core.EnemyActions;

// Only the owning simulation calculates incoming hits. Peers replay settled HP deltas.
internal static class GlobalDamageReduction
{
    internal static float Adjust(SimCharacter target, IncomingHit hit, float amount)
    {
        if (hit.PiercesTankProtection || target is not ISimPartyMember) return amount;

        var room = Plugin.Game?.Mode is SessionMode.Host or SessionMode.Peer ? Plugin.Multiplayer : null;
        var percent = room is { InSession: true }
            ? room.Session.AiBonuses?.tankReductionPercent : Plugin.Config?.AiTankReductionPercent;
        return amount * (1f - (percent ?? AiBonusSettings.DefaultTankReduction) / 100f);
    }
}
