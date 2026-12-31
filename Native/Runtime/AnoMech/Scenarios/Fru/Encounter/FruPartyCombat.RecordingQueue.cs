using System.Collections.Generic;
using System.Linq;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using Input = AnoMech.Scenarios.Fru.Encounter.FruPartyProfile.Input;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed partial class FruPartyCombat
{
    private void ProcessRecordingQueue(float now, float elapsedMs, IReadOnlyList<Input> inputs, IReadOnlyList<SimEnemy> openTargets,
        SimEnemy? ordinaryTarget)
    {
        for (var i = 0; i < due.Count;)
        {
            var input = due[i];
            if (world.Party.Get(input.Seat) is { } memberWithInput && models.TryGetValue(memberWithInput, out var inputModel) && inputModel.Faulted)
            {
                due.RemoveAt(i);
                ObserveRecordedInput?.Invoke(input, inputModel, false);
                continue;
            }
            if (CombatNavigationActions.IsDirectionalDash(input.Action) && world.Party.Get(input.Seat) is { } runner &&
                RouteDashFacing(runner, input.Action) == null)
            {
                due.RemoveAt(i);
                continue;
            }
            input = ResolveFatebreakerSlot(input, openTargets);
            if (!preparing && phase == EdenPhase.Fatebreaker && input.TimeMs <= 448 && releasedOpeners.Contains(input.Action))
            {
                due.RemoveAt(i);
                continue;
            }
            int maxDelayMs = RetryWindow(input, elapsedMs, openTargets);
            if (TryBloomBeforeMisery(input, now, elapsedMs, openTargets, ref maxDelayMs) ||
                WaitForDelirium(input, inputs, elapsedMs, openTargets, ref maxDelayMs))
            {
                i++;
                continue;
            }
            // A faster P1 shortens the time since the previous dance, Assize and Bunshin.
            // Keep their opening chains eligible for the missing time while the original is reachable.
            if (phase == EdenPhase.Usurper && usurperEarlyEntryMs > 0 && input.TimeMs < 32000 &&
                input.Action is 15997 or >= 15999 and <= 16002 or 16192 or 3571 or 16534 or 16535 or 16493 or 25774 or 36958 or 3566 &&
                openTargets.Any(CombatAttackTarget.Available))
                maxDelayMs += (int)Math.Ceiling(usurperEarlyEntryMs);
            bool expired = RecordingExpired(input, inputs, elapsedMs, maxDelayMs);
            if (!expired && WaitForWeave(input, ordinaryTarget, now))
            {
                i++;
                continue;
            }
            if (pendingFeint is { } pending && pending.Input == input)
            {
                bool confirmed = pending.Source.IsCurrent && pending.Target.IsCurrent &&
                    pending.Target.Actor.FindStatus(1195, pending.Source.Actor.GameObjectId) is { IsActive: true };
                if (!confirmed && !expired)
                {
                    i++;
                    continue;
                }
                ObserveRecordedInput?.Invoke(input, null, confirmed);
                if (!confirmed) DiagnosticLog.Warn($"[EdenPlayerStatus] phase={phase} action=7549 source={pending.Source.GameObjectId:X} target={pending.Target.GameObjectId:X} plannedMs={input.TimeMs} grant unconfirmed");
                pendingFeint = null;
                due.RemoveAt(i);
                continue;
            }
            if (!expired && (usedSeats.Contains(input.Seat) || !TryInput(input, now)))
            {
                i++;
                continue;
            }
            if (pendingFeint?.Input == input)
            {
                usedSeats.Add(input.Seat);
                i++;
                continue;
            }
            if (!expired) usedSeats.Add(input.Seat);
            due.RemoveAt(i);
            if (ObserveRecordedInput != null && world.Party.Get(input.Seat) is { } member)
            {
                var applied = input.MedicineItem != 0 && UsesAlternateRotation(member)
                    ? input with { MedicineItem = EquippedMedicine(member) } : input;
                ObserveRecordedInput(applied, models.GetValueOrDefault(member), !expired);
            }
        }
    }

    private Input ResolveFatebreakerSlot(Input input, IReadOnlyList<SimEnemy> openTargets)
    {
        // The clear supplies the timing of ordinary attack slots. Resolve those buttons from the
        // current combo and earned spenders when the recorded actor and this actor diverge.
        if (phase == EdenPhase.Fatebreaker && input.Target == (int)EdenActor.Fatebreaker &&
            input.Action is 9 or 15 or 3539 or 16460 or 36918 or 36919 or 24373 or 24374 or 24375 or 36972 &&
            !usedSeats.Contains(input.Seat) && world.Party.Get(input.Seat) is { } attacker && AutomaticPartyInput(attacker) &&
            models.TryGetValue(attacker, out var rotation) && !rotation.Faulted && rotation.EnrageQueryProfile100 != null && rotation.SourceCanAct &&
            openTargets is { Count: 1 } && transport.TryBind(openTargets[0], out var attackOriginal) && attackOriginal != null)
        {
            var choice = PickFinalAttack(attacker, rotation, attackOriginal, openTargets[0], candidate =>
                candidate.Kind == "ability" || candidate.RecastSeconds > 3 ||
                candidate.Key is "CONFITEOR" or "BLADE_OF_FAITH" or "BLADE_OF_TRUTH" or "BLADE_OF_VALOR" or "GORING_BLADE" ||
                candidate.Key == "SHADOW_OF_DEATH" && rotation.HostileEffectRemaining("DEATHS_DESIGN", attackOriginal) > candidate.RecastSeconds);
            if (choice != null) input = input with { Action = choice.ActionId };
        }
        // Several last P1 actions in the clear are area fillers during the final cast.
        // The same actor can select its single-target attack while Fatebreaker is alone.
        if (phase == EdenPhase.Fatebreaker && openTargets is [var single] && input.Target == (int)single.BNpcBaseId &&
            IsAreaFiller(input) && !usedSeats.Contains(input.Seat) &&
            world.Party.Get(input.Seat) is { } actor && models.TryGetValue(actor, out var model) && !model.Faulted &&
            model.SourceCanAct && transport.TryBind(single, out var attackTarget) && attackTarget != null)
        {
            bool weave = input.Action == 16468;
            var replacement = PickFinalAttack(actor, model, attackTarget, single, candidate =>
                (candidate.Kind == "ability") != weave);
            if (replacement != null) input = input with { Action = replacement.ActionId, Target = (int)single.BNpcBaseId };
        }
        return input;
    }

    private bool TryBloomBeforeMisery(Input input, float now, float elapsedMs, IReadOnlyList<SimEnemy> openTargets, ref int maxDelayMs)
    {
        if (input.Action == 16535 && world.Party.Get(input.Seat) is { } healerWithLily &&
            models.TryGetValue(healerWithLily, out var lilyModel) && lilyModel.JobRotationProfile == CombatWhiteMageActionPolicy.Level100 &&
            openTargets.Any(e => e.BNpcBaseId == input.Target && CombatAttackTarget.Available(e)))
        {
            if (lilyModel.Resource("BLOOD_LILY") >= 2) maxDelayMs = 6000;
            if (elapsedMs - input.TimeMs <= maxDelayMs && !usedSeats.Contains(input.Seat) && CombatWhiteMageActionPolicy.CanBloomForMisery(lilyModel))
            {
                var rapture = input with { Action = 16534, Target = 0 };
                // Keep the original hostile request for the GCD after the heal.
                return TrySpendSeat(rapture, lilyModel, now);
            }
        }
        return false;
    }

    private bool WaitForDelirium(Input input, IReadOnlyList<Input> inputs, float elapsedMs,
        IReadOnlyList<SimEnemy> openTargets, ref int maxDelayMs)
    {
        // A planned Delirium during downtime remains available until the melee return.
        // Leaving the current phase clears the queue, including unused reservations.
        if (input.Action == 7390 && world.Party.Get(input.Seat) is { } darkKnight &&
            models.TryGetValue(darkKnight, out var drk) && drk.JobRotationProfile == CombatDarkKnightActionPolicy.Level100)
        {
            bool inMelee = CombatAttackTarget.FirstReachable(darkKnight, openTargets, 3) != null;
            var nextMeleeIn = double.PositiveInfinity;
            if (!inMelee)
            {
                for (int next = cursor; next < inputs.Count && inputs[next].TimeMs <= elapsedMs + CombatDarkKnightActionPolicy.DeliriumDurationMs; next++)
                {
                    var request = inputs[next];
                    if (request.Seat != input.Seat || request.Target <= 0 || request.Action is not (36928 or 36929 or 36930 or 7392)) continue;
                    nextMeleeIn = (request.TimeMs - elapsedMs) / 1000d;
                    break;
                }
            }
            if (!CombatDarkKnightActionPolicy.CanStartDelirium(drk, inMelee, nextMeleeIn)) return true;
            maxDelayMs = Math.Max(maxDelayMs, 60000);
        }
        return false;
    }

    private bool RecordingExpired(Input input, IReadOnlyList<Input> inputs, float elapsedMs, int maxDelayMs)
    {
        bool expired = elapsedMs - input.TimeMs > maxDelayMs;
        if (input.Action == 7533 && encounter is FruEncounterScenario duty &&
            encounter.DamageTargets.FirstOrDefault(b => b.BNpcBaseId == input.Target) is { } provoked &&
            duty.YieldRecordedProvoke(provoked, entered + input.TimeMs / 1000f)) expired = true;
        if (NpcHealingPolicy.BasicCure(input.Action) && input.Target < 0 &&
            world.Party.Get(-input.Target - 1) is { } cureTarget && !NeedsCure(cureTarget)) expired = true;
        // A late ordinary attack must yield its GCD to a scheduled heal, dance, mudra or limit break.
        if (!expired && phase == EdenPhase.Pandora && elapsedMs - input.TimeMs > 500 && IsPandoraFiller(input) &&
            inputs.Skip(cursor).TakeWhile(next => next.TimeMs < elapsedMs + 650).Any(next => next.Seat == input.Seat &&
                !IsPandoraFiller(next) && (next.Action is 4241 or 4243 || IsNinjutsuInput(next.Action) ||
                    Natives.Data.Action(next.Action)?.ActionCategory is 2 or 3))) expired = true;
        return expired;
    }

    private bool WaitForWeave(Input input, SimEnemy? ordinaryTarget, float now)
    {
        if (ordinaryTarget != null && input.Target == ordinaryTarget.BNpcBaseId &&
            world.Party.Get(input.Seat) is { } weaver && models.TryGetValue(weaver, out var weaveModel) &&
            CombatJobActionPolicy.IsOrdinaryWeave(weaveModel.JobRotationProfile, input.Action))
        {
            var left = CombatJobActionPolicy.GcdRemaining(weaveModel) - (now - lastModelUpdate.GetValueOrDefault(weaveModel, lastUpdate));
            double? available = weaver is SimPlayer ? ReadPlayerGcdRemaining?.Invoke(37004) : left;
            return available.HasValue && !CombatJobActionPolicy.WeaveFits(available.Value, .7);
        }
        return false;
    }
}
