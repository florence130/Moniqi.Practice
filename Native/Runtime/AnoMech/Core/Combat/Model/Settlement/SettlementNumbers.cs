#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private readonly record struct SettlementNumbers(uint Baseline, IReadOnlyDictionary<int, CombatHitInput>? Inputs,
        IReadOnlyDictionary<string, decimal>? Timing, CombatAiBonus Bonus, BarrierContract? Barrier);

    private readonly record struct BarrierContract(uint Job, CombatHealerBarrierRules Rules, JsonElement Context);

    private uint Baseline(SettlementEffect effect)
    {
        if (effect.Healing)
        {
            var heal = CombatSourceHealingCalculator.Calculate((int)effect.BasePotency, effect.Numeric);
            if (!heal.Supported) throw new InvalidOperationException(heal.Reason);
            return heal.Baseline;
        }
        var attack = DirectCombatCalculator.Calculate(new(damageFormula, (int)effect.BasePotency, effect.Numeric));
        if (!attack.Supported) throw new InvalidOperationException(attack.Reason);
        return effect.Auto ? autoAttack!.Baseline(effect.BasePotency, effect.Numeric, effect.PrimaryPercent) : attack.Amount;
    }

    private BarrierContract? ReadBarrier(SettlementEffect effect)
    {
        if (!effect.Healing || effect.Periodic || !effect.Potency.TryGetProperty("barrier", out var context) ||
            context.ValueKind != JsonValueKind.Object) return null;
        var jobId = CombatJobCatalog.Jobs.Single(j => j.Key == job).JobId;
        var rules = CombatHealerBarrierRules.ForAction(jobId, effect.ActionId);
        if (context.GetProperty("profile").GetString() != rules.Profile ||
            !context.GetProperty("contract").ValueEquals("source-confirmed-healing-barrier-v1") ||
            context.GetProperty("actionId").GetUInt32() != effect.ActionId)
            throw new InvalidOperationException("Unrecognized source healing/barrier confirmation contract.");
        return new(jobId, rules, context);
    }

    private SettlementTarget QuoteRecipient(SettlementEffect effect, in SettlementNumbers numbers,
        CombatActorState actor, int index, JsonElement entry)
    {
        var normalized = entry.GetProperty("potency").GetDecimal();
        var input = numbers.Inputs?.GetValueOrDefault(index);
        var target = actor.Token;
        var admission = effect.Healing ? null : QuoteDamage(effect, target, input);
        var execution = Guid.NewGuid();
        if (admission is { Decision.State: not CombatDamageAdmissionState.Allowed })
            return new(actor, 0, execution, admission, numbers.Timing, null, null);

        var steps = numbers.Timing;
        CombatHitResult? hit = null;
        decimal amount;
        if (numbers.Inputs == null)
        {
            amount = decimal.Floor(numbers.Baseline * normalized / effect.BasePotency);
            if (admission != null) (amount, steps) = admission.Decision.Adjust(checked((uint)amount), steps);
            if (amount > 0) (amount, steps) = numbers.Bonus.Apply(checked((uint)amount), effect.Healing, steps);
        }
        else
        {
            if (input == null) throw new InvalidOperationException(effect.Healing
                ? "Missing healing numerical snapshot." : "Missing target-specific numerical snapshot.");
            var rolled = effect.Healing
                ? RollHealing(effect, input, numbers.Barrier != null ? entry.GetProperty("critical").GetBoolean() : null)
                : admission!.Decision.Adjust(RollDamage(effect, input));
            hit = numbers.Bonus.Apply(rolled, effect.Healing);
            amount = hit.Amount;
        }

        CombatNativeHealerBarrierPlan? plan = null;
        if (numbers.Barrier is { } barrier)
            (amount, plan) = QuoteBarrier(effect, barrier, target, execution, checked((uint)amount), entry.GetProperty("critical").GetBoolean());
        // Received-healing reductions affect HP and the receipt, but preserve the quoted shield strength.
        if (effect.Healing && transport is OwnedWorldCombatTransport { EncounterHealingPercent: not null } owner &&
            owner.HealingPercent(target) is var percent and < 100)
        {
            amount = decimal.Floor(amount * percent / 100m);
            if (hit != null) hit = hit with
            {
                Amount = (uint)amount,
                Steps = new Dictionary<string, decimal>(hit.Steps) { ["encounterHealingPercent"] = percent }
            };
        }
        if (amount is < 0 or > 0xFFFFFF)
            throw new InvalidOperationException("Source event amount exceeds the retained native encoding.");
        return new(actor, (uint)amount, execution, admission, steps, hit, plan);
    }

    private CombatDamageAdmissionQuote QuoteDamage(SettlementEffect effect, CombatActorToken target, CombatHitInput? input)
    {
        var category = effect.Pet || input?.Pet != null ? CombatDamageCategory.Pet :
            DamageCategory(effect.Event, effect.Periodic, effect.Ground != null, effect.Auto, effect.BasePotency);
        return CombatDamageAdmission.Quote(transport, source, target, effect.ActionId, category);
    }

    private CombatHitResult RollDamage(SettlementEffect effect, CombatHitInput input)
    {
        var numeric = effect.Numeric;
        var percent = effect.PrimaryPercent;
        if (input.Pet != null) return SettlePetDamage(numeric, input, percent);
        if (effect.Auto) return SettleAutoDamage(numeric, input, percent);
        return effect.Periodic
            ? CombatPeriodicSettlement.Damage(PeriodicProfileId!, numeric, damageFormula, input,
                hitSettlement!.PeriodicDamageRoll!(), MedicineAt(input), percent)
            : CombatHitSettlement.Direct(numeric, damageFormula, input, hitSettlement!.Roll(), MedicineAt(input), percent);
    }

    private CombatHitResult RollHealing(SettlementEffect effect, CombatHitInput input, bool? critical) =>
        effect.Periodic
            ? CombatPeriodicSettlement.Healing(PeriodicProfileId!, HealingProfileId!, effect.Numeric, input,
                hitSettlement!.PeriodicHealingRoll!(), MedicineAt(input), effect.PrimaryPercent)
            : CombatHealingSettlement.Direct(HealingProfileId!, effect.Numeric, input, hitSettlement!.HealingRoll!(),
                critical, MedicineAt(input), effect.PrimaryPercent);

    private (uint Amount, CombatNativeHealerBarrierPlan? Plan) QuoteBarrier(SettlementEffect effect,
        BarrierContract barrier, CombatActorToken target, Guid execution, uint nominal, bool critical)
    {
        var emergency = barrier.Context.GetProperty("emergencyTactics").GetBoolean();
        var quote = barrier.Rules.Calculate(barrier.Rules.Profile, barrier.Job, effect.ActionId, profile.Level, nominal, critical, emergency)
            ?? throw new InvalidOperationException("The source barrier input has no matching versioned native effect rule.");
        var reason = "The selected native transport does not implement exact healer barriers.";
        var plan = transport is ICombatHealerBarrierTransport barriers
            ? PrepareBarrier(barriers, effect, barrier.Context, target, execution, quote, out reason) : null;
        if (plan == null)
        {
            RejectedBarriers++;
            BarrierReason = reason;
        }
        return (quote.TotalHealing, plan);
    }

    private CombatNativeHealerBarrierPlan? PrepareBarrier(ICombatHealerBarrierTransport barriers, SettlementEffect effect,
        JsonElement context, CombatActorToken target, Guid execution, CombatHealerBarrierAmount quote, out string reason)
    {
        var pet = DsrPetBarrierProfile != null && effect.ActionId == 16547;
        if (!context.TryGetProperty("remaining", out var remaining) || !pet && remaining.ValueKind != JsonValueKind.Number)
            return barriers.PrepareHealerBarrier(source, target, quote.Job, quote.Action, quote.Level, quote.NominalHealing,
                quote.Critical, quote.EmergencyTactics, out reason, execution);
        var elapsed = Math.Max(0, snapshot.GetProperty("time").GetDouble() - effect.Potency.GetProperty("applicationTime").GetDouble());
        var duration = remaining.GetDouble() - elapsed;
        return pet
            ? barriers.PrepareDsrPetBarrierAtApplication(source, target, quote.NominalHealing, quote.Critical, duration, out reason, execution)
            : barriers.PrepareHealerBarrierAtApplication(source, target, quote.Job, quote.Action, quote.Level, quote.NominalHealing,
                quote.Critical, quote.EmergencyTactics, duration, out reason, execution);
    }
}
