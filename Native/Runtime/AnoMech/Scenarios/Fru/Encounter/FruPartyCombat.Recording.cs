using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using Input = AnoMech.Scenarios.Fru.Encounter.FruPartyProfile.Input;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed partial class FruPartyCombat
{
    private void QueueOpeningSpells(float now)
    {
        if (preparing && encounter is IFruCombatTimeline { CountdownRemaining: > 0 and <= 6 } && now >= nextOpeningSpell)
        {
            nextOpeningSpell = now + CombatAutomaticInput.PendingInputRetry;
            foreach (var (seat, actor) in world.Party.FilledSlots())
                if (phase != EdenPhase.Fatebreaker || UsesAlternateRotation(actor)) TryOpeningSpell(now, seat, actor);
        }
    }

    private IReadOnlyList<Input> CurrentRecording()
    {
        if (!preparing) return CombatInputs();
        if (phase == EdenPhase.Oracle) return RoutePlan(FruPartyProfile.Instance.OraclePreparation);
        if (phase != EdenPhase.Fatebreaker) return RoutePlan(Array.Empty<Input>());
        var ranged = world.Party.Get(Owner(PartyRole.PhysRangedDps));
        return RoutePlan(ranged?.Proxy switch
        {
            { ClassJob: 23, Level: 100 } => BardPreparation,
            { ClassJob: 31, Level: 100 } => hasNinjaRotation ? NinjaPlans.Opening : MachinistPreparation,
            _ => Preparation
        });
    }

    private float RecordingTime(float now, IReadOnlyList<Input> inputs)
    {
        var elapsedMs = (now - entered) * 1000;
        // P1 preparation inputs use a 15-second recording. Keep each lead relative
        // to the pull and discard missed setup when the player chooses a short timer.
        if (preparing && phase == EdenPhase.Fatebreaker && encounter is IFruCombatTimeline { CountdownRemaining: { } countdown })
        {
            elapsedMs = (PullCountdown.Seconds - countdown) * 1000;
            var missed = elapsedMs - (now - entered) * 1000;
            while (cursor < inputs.Count && inputs[cursor].TimeMs < missed - 1) cursor++;
        }
        return elapsedMs;
    }

    private void QueuePhaseSupport(float now, float elapsedMs, IReadOnlyList<Input> inputs)
    {
        if ((!preparing || phase != EdenPhase.Fatebreaker) &&
            (now >= nextDancePartnerCheck || !preparing && !preparedPandora && phase == EdenPhase.Pandora) &&
            world.Party.Get(Owner(PartyRole.PhysRangedDps)) is { Proxy.ClassJob: 38 } dancer && AutomaticPartyInput(dancer) && Model(dancer) is { Faulted: false } dance)
        {
            if (now >= nextDancePartnerCheck)
            {
                nextDancePartnerCheck = now + 1;
                if (dance.CanSelectDancePartner && !due.Any(input => input.Action == 16006))
                    due.Add(new((int)elapsedMs, Owner(PartyRole.PhysRangedDps), 16006, -(int)Owner(PartyRole.MeleeDpsA) - 1, 0));
            }
            // In the primary clear the first Technical Step is 43 ms before Pandora's phase boundary.
            // An independent entry, or a different P4 kill time, can arrive without that preparation.
            if (!preparedPandora && !preparing && phase == EdenPhase.Pandora)
            {
                preparedPandora = true;
                if (dance.Resource("TECHNICAL_STEP") == 0) due.Add(new(0, PartyRole.PhysRangedDps, 15998, -7, 0));
            }
        }
        if (!preparing && !triedDowntimeSoulsow && (phase == EdenPhase.Usurper && encounter.DamageTargets.Count == 0 &&
            inputs.Skip(cursor).TakeWhile(r => r.TimeMs < elapsedMs + 30000).Any(r => r.Action == 24387) ||
            phase == EdenPhase.Oracle && encounter is IFruCombatTimeline { PreparingJoint: true }) &&
            world.Party.Get(Owner(PartyRole.MeleeDpsB)) is { Proxy.ClassJob: 39 } reaper && AutomaticPartyInput(reaper) && Model(reaper) is { Faulted: false } scythe &&
            scythe.Resource("SOULSOW") == 0)
        {
            triedDowntimeSoulsow = true;
            due.Add(new((int)elapsedMs, Owner(PartyRole.MeleeDpsB), 24387, -(int)Owner(PartyRole.MeleeDpsB) - 1, 0));
        }
        if (phase == EdenPhase.Both && encounter is IFruCombatTimeline { JointVictoryBeforeStun: true } &&
            now >= nextOpenGcd && world.Party.Get(Owner(PartyRole.RegenHealer)) is { Proxy.ClassJob: 24 } whiteMage && AutomaticPartyInput(whiteMage))
        {
            nextOpenGcd = now + .25f;
            if (Model(whiteMage) is { Faulted: false } lilies && lilies.Resource("BLOOD_LILY") < 3 && lilies.Actions(16534).Any(a => a.Ready))
            {
                var rapture = new Input((int)elapsedMs, Owner(PartyRole.RegenHealer), 16534, 0, 0);
                TryObservedInput(rapture, lilies, now);
            }
        }
        QueueScholarGroupHeal(elapsedMs);
        // Junction follows the actual Veil kill. Even a full-health caster
        // can need the party barrier before the transition hit.
        if (!queuedJunctionBarrier && encounter is IFruCombatTimeline { PreparingJunction: true })
        {
            due.Add(new((int)elapsedMs, Owner(PartyRole.CasterDps), 25857, -((int)Owner(PartyRole.CasterDps) + 1), 0));
            queuedJunctionBarrier = true;
        }
    }

    private void QueueScholarGroupHeal(float elapsedMs)
    {
        // Only Sinbound restricts the regrouping party to the Scholar's 15m radius.
        if (preparing) return;
        var cyclonic = phase == EdenPhase.Fatebreaker && elapsedMs is >= 52800 and < 58300 && !queuedCyclonicBlessing;
        var sinbound = phase == EdenPhase.Usurper && elapsedMs is >= 50500 and < 57500 && !queuedSinboundBlessing;
        if (!cyclonic && !sinbound) return;
        var seat = Owner(PartyRole.ShieldHealer);
        if (world.Party.Get(seat) is not { Proxy.ClassJob: 28 } scholar || !AutomaticPartyInput(scholar) ||
            !models.TryGetValue(scholar, out var model) || model.Faulted) return;
        var hurt = world.Party.ActiveMembers().Where(member =>
            (!sinbound || Vector3.Distance(scholar.Position, member.Position) <= 15f) &&
            member.Health + (ulong)member.ConfirmedShieldHp < member.MaxHealth * .8);
        if (!hurt.Skip(1).Any()) return;
        uint heal = model.Actions(16543).Any(a => a.Ready) ? 16543u : model.Actions(3583).Any(a => a.Ready) ? 3583u : 0u;
        if (heal == 0) return;
        due.Add(new((int)elapsedMs, seat, heal, 0, 0));
        if (cyclonic) queuedCyclonicBlessing = true;
        else queuedSinboundBlessing = true;
    }

    private void CollectRecordedInputs(IReadOnlyList<Input> inputs, float elapsedMs, SimEnemy? ordinaryTarget)
    {
        while (cursor < inputs.Count && inputs[cursor].TimeMs <= elapsedMs)
        {
            var input = inputs[cursor++];
            if (encounter.LocalSeatOnly && entered + input.TimeMs / 1000f <= skipInputsThrough) continue;
            if (world.Party.Get(input.Seat) is { } alternate && UsesAlternateRotation(alternate) &&
                !AcceptsEquippedRecording(input, alternate.Proxy!.ClassJob)) continue;
            // Re-evaluate the closing Presence after each heal instead of expiring a held input in the queue.
            if (input.Action == 136 && Rotation(input.Seat) == PartyRole.RegenHealer &&
                (phase == EdenPhase.Pandora || phase == EdenPhase.Both && input.TimeMs >= JointPresenceMs)) continue;
            if (input.Action == 7390) due.RemoveAll(previous => previous.Action == input.Action && previous.Seat == input.Seat);
            if (input.Action == 24387 && triedDowntimeSoulsow) continue;
            if (input.Action == 24387 && phase == EdenPhase.Both && encounter.DamageTargets.Count > 0)
            {
                deferredSoulsow = input;
                continue;
            }
            if (ordinaryTarget != null && world.Party.Get(input.Seat) is { } owner && models.TryGetValue(owner, out var ownerModel) &&
                ownerModel.JobRotationProfile == CombatRedMageActionPolicy.Level100 && IsOrdinarySlot(input, ownerModel, ordinaryTarget)) continue;
            QueueRecordedInput(due, phase, input);
        }
        // Alternate rotations can spend their own medicine and place offensive fields.
        // After the check, all automatic seats use the same restricted selection below.
        if (HoldUsurperBurst) due.RemoveAll(input => !KeepUsurperAssignment(input));
    }

    private void ReserveRecoverySeats(float now)
    {
        usedSeats.Clear();
        // A free GCD can arrive between decision ticks. Give an eligible corpse first
        // refusal on that frame, before a recorded attack can spend the instant cast.
        if (!preparing && world.Party.AllMembers().Any(m => m.Dead) && !RaiseBusy() &&
            PartyHealerRaise.Candidates(world).Any()) raiseClock.Wake(now);
        if (!preparing && raiseClock.Due(now))
        {
            RecoverAndRaise(now);
        }
        if (world.Party.Player is { } rescuer && delegatedRescue.Reserved(world, rescuer))
            usedSeats.Add(rescuer.Role);
    }

    private void RunAlternateInputs(float now, float elapsedMs)
    {
        foreach (var (seat, clock) in alternateInputs)
        {
            if (HoldUsurperBurst) break;
            if (usedSeats.Contains(seat) || swiftRaise?.Spell.Caster.Role == seat) continue;
            int dose = due.FindIndex(input => input.Seat == seat && input.MedicineItem != 0 && elapsedMs - input.TimeMs <= 7500);
            if (dose >= 0 && world.Party.Get(seat) is { } owner && UsesAlternateRotation(owner) && TryInput(due[dose], now))
            {
                var actual = due[dose] with { MedicineItem = EquippedMedicine(owner) };
                due.RemoveAt(dose);
                ObserveRecordedInput?.Invoke(actual, models.GetValueOrDefault(owner), true);
                usedSeats.Add(seat);
                continue;
            }
            // A ready LB owns the assigned seat until it starts or its scheduled retry expires.
            if (world.Party.LimitBreak.FilledBars == 3 && due.Any(input => input.Seat == seat && input.Action is 4241 or 4243)) continue;
            // A new hardcast can claim every free frame before the normal queue runs.
            // Give the assigned debuff first refusal without holding an unavailable button.
            if (due.Count != 0 && world.Party.Get(seat) is SimPartyNpc bot && UsesAlternateRotation(bot) &&
                AutomaticPartyInput(bot) && PendingDebuff(due, seat, elapsedMs) is >= 0 and var index)
            {
                var debuff = due[index];
                if (TryInput(debuff, now))
                {
                    due.RemoveAt(index);
                    usedSeats.Add(seat);
                    ObserveRecordedInput?.Invoke(debuff, models.GetValueOrDefault(bot), true);
                    continue;
                }
            }
            TickAlternateRotation(now, seat, clock);
        }
    }
}
