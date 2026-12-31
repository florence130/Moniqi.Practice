using AnoMech.Core.Native.Interfaces;
using AnoMech.Multiplayer;

namespace AnoMech.Tests;

// A model can become ready several frames after its cast arrived. Measure both moments on the
// peer's simulation clock. Comparing only the displayed durations would require restarting bars.
internal sealed class PeerCastTimings
{
    private readonly Dictionary<(string Actor, uint Action), Queue<(CastPacket Packet, float At)>> pending = [];
    private readonly Dictionary<Dictionary<string, string>, string> timings = [];

    internal void Received(MpMessage message, float at)
    {
        if (message is not GamePacketsMessage { Packets: { } packets }) return;
        foreach (var packet in packets)
        {
            if (packet is not CastPacket cast || !PacketActor.IsSpawned(cast.Actor)) continue;
            var key = ($"actor 0x{cast.Actor:X}", cast.ActionId);
            if (!pending.TryGetValue(key, out var queue)) pending.Add(key, queue = new());
            queue.Enqueue((cast, at));
        }
    }

    internal void Submitted(string actor, ActorCastData cast, Dictionary<string, string> row, float at)
    {
        if (!pending.TryGetValue((actor, cast.ActionId), out var queue) || !queue.TryDequeue(out var receipt)) return;
        var wait = at - receipt.At;
        var original = cast with { CastTime = receipt.Packet.CastTime, OmenDelay = receipt.Packet.OmenDelay };
        if (wait < 0 || wait >= original.CastTime ||
            MathF.Abs(cast.CastTime + wait - original.CastTime) > .0001f ||
            MathF.Abs(cast.OmenDelay - Math.Max(0, original.OmenDelay - wait)) > .0001f)
        {
            timings[row] = $"invalid cast after {wait:F4}s wait, sent={original.CastTime}/{original.OmenDelay}, shown={cast.CastTime}/{cast.OmenDelay}";
            return;
        }
        timings[row] = $"cast={SimTimeline.F(original.CastTime)}s interruptible={(cast.Interruptible ? 1 : 0)} omen={SimTimeline.F(original.NativeOmenDelay / 10f, "F1")}";
    }

    internal string? For(Dictionary<string, string> row) => timings.GetValueOrDefault(row);
}
