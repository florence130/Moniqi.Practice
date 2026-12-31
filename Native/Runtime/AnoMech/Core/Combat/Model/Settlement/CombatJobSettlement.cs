#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private bool UsesSharedJobActions => UsesLevel80JobRules || selectedJob90 || UsesLevel100JobRules;

    private sealed record SettlementEffect(JsonElement Event, JsonElement Potency, string? Origin,
        CombatActorState Actor, CombatActorState Emitter, CombatJobActionMetadata Action,
        CombatNumericProfile Numeric, int PrimaryPercent, decimal BasePotency)
    {
        internal bool Healing { get; init; }
        internal bool Periodic { get; init; }
        internal bool Auto { get; init; }
        internal bool Pet { get; init; }
        internal Vector3? Ground { get; init; }
        internal SaltBurst? Salt { get; init; }
        internal bool SaltTick { get; init; }
        internal bool Stellar { get; init; }
        internal GroundPlacement? Star { get; init; }
        internal ConditionalBinding? Conditional { get; init; }
        internal MultiCenterDelivery? Multi { get; init; }
        internal uint ActionId => Action.ActionId;
        internal bool Direct => !Periodic && !Auto && !Pet;
        internal bool DirectAttack => Direct && !Healing && Ground == null;
        internal bool Specialized => Multi != null || Conditional != null;
        internal string? Input => Direct ? Origin : null;
    }

    private bool Apply(JsonElement emitted, bool healing, bool periodic)
    {
        var effect = ReadEffect(emitted, healing, periodic);
        if (effect == null) return false;
        if (effect.BasePotency == 0) return ApplyStatusMarker(effect);
        if (effect.BasePotency is < 0 or > 100000)
            throw new InvalidOperationException("Unsupported source base potency.");
        if (effect.DirectAttack && CancelRecycledDirectHit(emitted, effect.Potency, effect.ActionId)) return false;

        var potency = effect.Potency;
        var inputs = DirectHitInputs(potency, healing, periodic, effect.Auto, effect.Pet, effect.Specialized);
        var timing = SmnAutoTiming(potency);
        if (potency.TryGetProperty("barrage", out _) || potency.TryGetProperty("dream", out _))
        {
            if (!effect.DirectAttack || effect.Specialized || inputs == null)
                throw new InvalidOperationException("Unexpected mixed three-hit component.");
            return ApplyThreeHit(emitted, potency, effect.Actor, effect.Action, effect.Numeric, effect.PrimaryPercent, inputs);
        }

        var numbers = new SettlementNumbers(Baseline(effect), inputs, timing,
            effect.Auto ? CurrentAiBonus : BonusForInput(effect.Origin), ReadBarrier(effect));
        var targets = QuoteRecipients(effect, numbers);
        if (targets == null) return false;
        if (effect.Star is { } star && transport is OwnedWorldCombatTransport)
        {
            if (targets.Count > 16 || targets.Select(t => t.Actor.Token).Distinct().Count() != targets.Count)
                throw new InvalidOperationException("Ambiguous stellar target roster.");
            QueueStellarResponse(star, effect, targets, numbers.Bonus);
            return false;
        }
        if (targets.Count == 0)
        {
            SettleColor(effect, false);
            return false;
        }
        if (targets.Count > 16 || targets.Select(t => t.Actor.Token).Distinct().Count() != targets.Count)
            throw new InvalidOperationException("Source event target roster is empty or ambiguous.");
        if (effect.Multi is { Center: 1 } secondary)
            return ApplySecondaryHealingCenter(secondary, targets, effect.ActionId);
        if ((periodic || effect.Conditional != null) && transport is ICombatPeriodicTransport ticks)
        {
            foreach (var target in targets) ApplyTick(effect, target, ticks);
            return true;
        }
        return ApplyResponse(effect, targets, numbers.Bonus);
    }

    private SettlementEffect? ReadEffect(JsonElement emitted, bool healing, bool periodic)
    {
        var origin = Origin(emitted);
        if (!healing && origin != null && (untargetedDanceInputs.Contains(origin) || friendlyOnlyAreaInputs.Contains(origin)))
            return null;
        var conditional = ConditionalEvent(emitted);
        if (!transport.IsFrameworkThread || !transport.Ready || !transport.TryRead(source, out var actor, out _) ||
            actor == null || !actor.Alive && conditional == null || actor.LocalPlayer != localPlayer)
            throw new InvalidOperationException("Native source ownership is unavailable.");
        var potency = emitted.GetProperty("args")[0];
        MultiCenterDelivery? multi = null;
        if (potency.TryGetProperty("multiCenter", out var tag) && tag.ValueKind == JsonValueKind.Object)
        {
            multi = MultiCenterDeliveryAt(potency);
            if (multi == null) return CancelEffect();
        }
        var numeric = NumericProfileAt(potency, out var primaryPercent);
        var ground = TryGroundEvent(potency, out var position);
        var emitter = SummonEmitter(potency);
        if (!transport.TryRead(emitter, out var emission, out _) || emission == null || !emission.Alive && conditional == null)
            throw new InvalidOperationException("Native presentation emitter is unavailable.");
        var skill = potency.GetProperty("skill");
        var auto = skill.ValueEquals("ATTACK") && autoAttack != null;
        if (auto && AutoApplicationProfile != null && AutoApplicationTarget(potency) == null) return CancelEffect();
        var actionId = auto ? autoAttack!.ActionId : ReadActionId(potency, origin, healing, periodic);
        var stellar = job == "AST" && skill.ValueEquals("STELLAR_DETONATION") && UsesSharedJobActions;
        if (stellar && !ground) return null;
        var saltTick = periodic && !healing && actionId == 3639 && SharedSalt;
        SaltBurst? salt = null;
        if (saltTick)
        {
            if (!TrySaltTick(potency, origin, out position)) return null;
            ground = true;
        }
        else if (!periodic && !healing && actionId == 25755 && SharedSalt)
        {
            if (origin == null || !saltBursts.TryGetValue(origin, out salt) || salt.Targets.Count == 0 || !IsInputCurrent(origin))
                return null;
            actionId = CombatJobNativeData.SaltHelperActionId;
            position = salt.Position;
            ground = true;
        }
        // Divine Aura starts per recipient at shield break or expiry. Suppress the model's timed fallback.
        if (healing && periodic && actionId == 37011 && Temperance100) return null;
        var action = SettlementMetadata(actionId, auto, salt != null);
        // The detonation button is non-damaging in the sheet. Its field deals magic damage.
        if (stellar && action is { AttackType: 0 }) action = action with { AttackType = 5 };
        var basePotency = potency.GetProperty("base").GetDecimal();
        var star = stellar ? groundPlacements.GetValueOrDefault(CombatGroundEffectRules.Star.Resource) ?? detonatingStar : null;
        if (action == null || action.ActionId != actionId || actionId > ushort.MaxValue ||
            !float.IsFinite(action.Range) || action.Range < 0 || !healing && basePotency > 0 && action.AttackType is < 1 or > 6)
            throw new InvalidOperationException("The emitted source action has no explicit native presentation and range metadata: " +
                skill.GetString() + " / " + potency.GetProperty("actionId").GetRawText());
        return new(emitted, potency, origin, actor, emission, action, numeric, primaryPercent, basePotency)
        {
            Healing = healing, Periodic = periodic, Auto = auto, Pet = emitter != source,
            Ground = ground ? position : null, Salt = salt, SaltTick = saltTick, Stellar = stellar,
            Star = star, Conditional = conditional, Multi = multi
        };
    }

    private SettlementEffect? CancelEffect()
    {
        CancelledTargets++;
        return null;
    }

    private uint ReadActionId(JsonElement potency, string? origin, bool healing, bool periodic)
    {
        var value = potency.GetProperty("actionId");
        var action = value.ValueKind == JsonValueKind.Number ? value.GetUInt32() : 0;
        if (!periodic && !healing && action is >= 7527 and <= 7529 && origin != null &&
            redMageSwordInputs.TryGetValue(origin, out var extended) && action == extended - 45960 + 7527)
            return extended;
        return action;
    }

    private CombatJobActionMetadata? SettlementMetadata(uint action, bool auto, bool salt)
    {
        if (salt) return NativeMetadata(action);
        if (auto) return new(action, autoAttack!.Range, autoAttack.AttackType);
        if (RedMageSwordsEnabled && action is >= 45960 and <= 45962) return NativeMetadata(action);
        return metadata(action);
    }

    private bool TrySaltTick(JsonElement potency, string? origin, out Vector3 position)
    {
        position = default;
        if (saltPlacement is not { } field || !confirmedInputs.Contains(field.Sequence) ||
            origin != null && origin != field.Sequence || !IsInputCurrent(field.Sequence)) return false;
        var tick = (field.Sequence, potency.GetProperty("applicationTime").GetDouble());
        if (lastSaltTick == tick) return false;
        lastSaltTick = tick;
        position = field.Centre;
        return true;
    }

    private void SettleColor(SettlementEffect effect, bool hit)
    {
        if (effect.Potency.TryGetProperty("dsrColor", out var color) && color.GetBoolean())
            snapshot = dispatch(new { op = "settleDsrColor", id, sequence = effect.Origin, hit }).Clone();
    }
}
