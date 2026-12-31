#nullable enable
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private void Deliver(JsonElement emitted)
    {
        var origin = Origin(emitted) is { } input ? ContextOrigin(emitted, input) : null;
        var kind = emitted.GetProperty("kind").GetString();
        if (!IsCurrentDelivery(emitted, origin, kind))
        {
            CancelledTargets++;
            return;
        }

        // Delayed hits and nested events keep the native sequence of their original input.
        var previous = deliveringSequence;
        deliveringSequence = origin == null ? (ushort)0 : nativeSequences.GetValueOrDefault(origin);
        try
        {
            DeliverEvent(emitted, kind);
        }
        finally
        {
            deliveringSequence = previous;
        }
    }

    private bool IsCurrentDelivery(JsonElement emitted, string? origin, string? kind)
    {
        if (origin != null && !IsInputCurrent(origin) && !AllowsReleasedGroundEvent(emitted, origin, kind))
            return false;
        if (kind == "healing" && StaleConditionalEvent(emitted))
            return false;
        // Existing ticks check their own recipients. A direct hit must belong to the current life.
        if (origin != null && previousLifeInputs.Contains(origin) && kind is not ("dot" or "hot") &&
            (kind != "healing" || ConditionalEvent(emitted) == null))
            return false;
        return !transport.TryRead(source, out var owner, out _) || owner is not { Alive: false } ||
            ConditionalEvent(emitted) != null;
    }

    // Only an already released field can outlive a phase change. The second press
    // has a separate sequence from placement and must have reached release too.
    private bool AllowsReleasedGroundEvent(JsonElement emitted, string origin, string? kind)
    {
        if (kind is not ("damage" or "healing" or "hot") || cancelledInputs.Contains(origin) ||
            previousLifeInputs.Contains(origin)) return false;

        var payload = emitted.GetProperty("args")[0];
        if (kind != "hot" && job == "AST" && payload.TryGetProperty("skill", out var skill) &&
            skill.ValueEquals("STELLAR_DETONATION"))
        {
            var star = groundPlacements.GetValueOrDefault(CombatGroundEffectRules.Star.Resource) ?? detonatingStar;
            if (star == null || !ReleasedStar(star) || !GroundOwnerCurrent(star)) return false;
            return origin == star.Origin || origin == detonationOrigin && releasedManualWindows.ContainsKey(origin);
        }

        return kind != "damage" && payload.TryGetProperty("groundEffect", out var tag) &&
            tag.ValueKind == JsonValueKind.Object && GroundEventOwner(tag) is { } field &&
            field.Origin == origin && ActiveFriendlyField(field);
    }

    private void DeliverEvent(JsonElement emitted, string? kind)
    {
        if (DeferSummonEvent(emitted))
            return;
        var payload = emitted.GetProperty("args")[0];
        var bunshin = payload.TryGetProperty("bunshin", out var copy) && copy.ValueKind == JsonValueKind.Object;
        if (!bunshin && DeliverLifecycleEvent(emitted, kind))
            return;
        if (DeliverEffect(emitted, kind, bunshin))
            return;
        if (kind == "hot" && CancelUnavailableShieldHealing(emitted))
            return;
        var combo = payload.TryGetProperty("comboHealing", out var attached) && attached.ValueKind == JsonValueKind.Object;
        if (!combo && payload.GetProperty("skill").ValueEquals("ATTACK") && autoAttack == null)
        {
            DeferredAutoAttacks++;
            return;
        }
        DeliverPotency(emitted, payload, kind, combo);
    }

    private void DeliverPotency(JsonElement emitted, JsonElement payload, string? kind, bool combo)
    {
        try
        {
            var applied = combo ? ApplyComboHealing(emitted) : Apply(emitted, kind is "healing" or "hot",
                kind is "dot" or "hot" || LayeredHealingTarget(emitted) != null);
            if (!applied)
                return;
            AppliedEvents++;
            DrainDeathRecoveries();
        }
        catch (Exception error)
        {
            FailDelivery(error);
        }
        finally
        {
            // A donor that vanished before impact never received a registration callback.
            if (!combo && kind == "healing" && releasedAdloquium is { } cast && cast.Origin == Origin(emitted) &&
                payload.GetProperty("skill").ValueEquals("ADLOQUIUM"))
                FinishAdloquium(cast.Origin, cast.Donor, false);
        }
    }

    private void FailDelivery(Exception error)
    {
        Faulted = true;
        Failure = error.Message;
    }
}
