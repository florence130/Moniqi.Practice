#nullable enable
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private void ReadState(JsonElement state)
    {
        snapshot = state.Clone();
        SynchronizeSeraphism();
        SynchronizeCollective();
        var events = state.GetProperty("events");
        // Register the current emitter before commands and status projection. Only a
        // delivery can retire an outgoing emitter or change a deferred helper here.
        var hasDelivery = events.GetArrayLength() != 0 || pendingSummonEvents.Count != 0;
        if (tracksSummons && SourceDeathStateReason == null)
        {
            SynchronizeSummons(HasEndingPetEvent(events));
            if (pendingSummonEvents.Count != 0) DrainSummonEvents();
        }
        foreach (var emitted in events.EnumerateArray())
        {
            if (!AcceptSourceEvent(emitted)) continue;
            Deliver(emitted);
            if (Faulted) break;
        }
        FlushStellarResponse();
        SynchronizeJobState();
        SynchronizeGroundRecipients();
        if (tracksSummons && hasDelivery && SourceDeathStateReason == null) SynchronizeSummons();
    }

    private bool HasEndingPetEvent(JsonElement events)
    {
        foreach (var emitted in events.EnumerateArray())
        {
            var kind = emitted.GetProperty("kind");
            if ((kind.ValueEquals("damage") || kind.ValueEquals("healing")) && SummonHelper(emitted.GetProperty("args")[0]))
                return true;
        }
        return false;
    }

    private bool AcceptSourceEvent(JsonElement emitted)
    {
        if (emitted.GetProperty("kind").GetString() is not ("damage" or "healing" or "dot" or "hot" or
            "auraApplication" or "absoluteHealing" or "friendlyLink" or "healingPayload" or "petApplication" or
            "groundFieldApplication" or "dispel" or "vitalApplication" or "deathProtectionApplication" or
            "deathProtectionExpired" or "resurrection" or "meleeControl" or "utilityApplication")) return false;

        // A cancelled or deferred event still consumes its id. A replay must carry the same payload.
        var eventId = emitted.GetProperty("eventId").GetInt64();
        var fingerprint = emitted.GetRawText();
        if (consumed.TryGetValue(eventId, out var known))
        {
            if (known != fingerprint) throw new InvalidOperationException("A source event id changed its frozen payload.");
            return false;
        }
        if (consumed.Count >= 16384) throw new InvalidOperationException("Native source event retention capacity reached.");
        consumed.Add(eventId, fingerprint);
        if (Origin(emitted) is not { } origin) return true;
        if (cancelledInputs.Contains(origin)) return false;
        if (!pendingInputs.Contains(origin)) return true;
        pendingEvents.Add(emitted.Clone());
        return false;
    }
}
