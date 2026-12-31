using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using Input = AnoMech.Scenarios.Fru.Encounter.FruPartyProfile.Input;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed partial class FruPartyCombat
{
    private bool TrySpendSeat(Input input, CombatJobModelBridge model, float now)
    {
        if (!TryInput(input, now)) return false;
        usedSeats.Add(input.Seat);
        ObserveRecordedInput?.Invoke(input, model, true);
        return true;
    }

    private void ApplyEmergencySupport(float now, float elapsedMs, IReadOnlyList<Input> inputs)
    {
        // Recorded casts can start before the first hostile frame. Allow one GCD for a
        // conflicting cast or animation to release. Never carry requests across phases.
        if (!preparing && phase == EdenPhase.Oracle && elapsedMs is >= 123800 and < 129000 &&
            world.Party.Get(Owner(PartyRole.PhysRangedDps)) is { } rangedBait && AutomaticPartyInput(rangedBait) &&
            NeedsApocalypseWind(phase, elapsedMs, rangedBait.Health, rangedBait.ConfirmedShieldHp, rangedBait.MaxHealth) &&
            models.TryGetValue(rangedBait, out var rangedModel) && !rangedModel.Faulted && rangedModel.Actions(7541).Any(a => a.Ready))
        {
            var wind = new Input((int)elapsedMs, Owner(PartyRole.PhysRangedDps), 7541, -(int)Owner(PartyRole.PhysRangedDps) - 1, 0);
            TrySpendSeat(wind, rangedModel, now);
        }
        // The first Akh Morn is followed by a physical swing before the planned Assize.
        // Heal the actual low tank in that weave. The first recorded Tetragrammaton is at +101s.
        if (phase == EdenPhase.Pandora && !healedOpeningTank && elapsedMs is >= 35000 and < 41500 &&
            world.Party.Get(Owner(PartyRole.RegenHealer)) is { Proxy.ClassJob: 24 } healer && AutomaticPartyInput(healer) &&
            models.TryGetValue(healer, out var white) && !white.Faulted && white.Actions(3570).Any(a => a.Ready))
        {
            foreach (var seat in new[] { PartyRole.MainTank, PartyRole.OffTank })
            {
                if (world.Party.Get(seat) is not { } tank || !tank.IsAlive() ||
                    ((ulong)tank.Health + tank.ConfirmedShieldHp) * 4 >= tank.MaxHealth) continue;
                var heal = new Input((int)elapsedMs, Owner(PartyRole.RegenHealer), 3570, -((int)seat + 1), 0);
                if (!TryInput(heal, now)) continue;
                ObserveRecordedInput?.Invoke(heal, white, true);
                healedOpeningTank = true;
                usedSeats.Add(heal.Seat);
                break;
            }
        }
        if (encounter is IFruCombatTimeline { RaysPending: true } ice &&
            world.Party.Get(Owner(PartyRole.RegenHealer)) is { } rayHealer && AutomaticPartyInput(rayHealer) &&
            models.TryGetValue(rayHealer, out var rayModel) && !rayModel.Faulted && rayModel.SourceCanAct)
        {
            foreach (var (seat, member) in world.Party.FilledSlots().Where(s => s.member.IsAlive())
                .OrderBy(s => (ulong)s.member.Health + s.member.ConfirmedShieldHp))
            {
                uint button = CombatWhiteMageActionPolicy.RescueButton(rayModel, member.Health, member.MaxHealth,
                    member.ConfirmedShieldHp, ice.PendingRayDamage(member));
                if (button == 0) continue;
                var heal = new Input((int)elapsedMs, Owner(PartyRole.RegenHealer), button, -((int)seat + 1), 0);
                if (TrySpendSeat(heal, rayModel, now)) break;
            }
        }
        // A non-tank that took an unexpected swing may not survive the next unavoidable hit.
        // Spend a spare Tetragrammaton weave with the actual range, GCD and party HP.
        if (!preparing && !usedSeats.Contains(Owner(PartyRole.RegenHealer)) &&
            world.Party.Get(Owner(PartyRole.RegenHealer)) is { Proxy.ClassJob: 24 } medic && AutomaticPartyInput(medic) &&
            models.TryGetValue(medic, out var healing) && !healing.Faulted && healing.SourceCanAct &&
            CombatJobActionPolicy.GcdRemaining(healing) >= .75 &&
            world.Party.FilledSlots().Where(slot => !slot.role.IsTank() && slot.member.IsAlive() &&
                (slot.member.Health + (ulong)slot.member.ConfirmedShieldHp) * 3 < slot.member.MaxHealth * 2UL &&
                Vector3.Distance(medic.Position, slot.member.Position) <= 30 + medic.HitboxRadius + slot.member.HitboxRadius)
                .OrderBy(slot => (slot.member.Health + (double)slot.member.ConfirmedShieldHp) / slot.member.MaxHealth)
                .FirstOrDefault().member is { } patient &&
            !due.Any(i => Rotation(i.Seat) == PartyRole.RegenHealer) &&
            !inputs.Skip(cursor).TakeWhile(i => i.TimeMs < elapsedMs + 60000).Any(i => Rotation(i.Seat) == PartyRole.RegenHealer && i.Action == 3570) &&
            healing.Actions(3570).Any(a => a.Ready))
        {
            var heal = new Input((int)elapsedMs, Owner(PartyRole.RegenHealer), 3570, -((int)((ISimPartyMember)patient).Role + 1), 0);
            TrySpendSeat(heal, healing, now);
        }
    }

    private bool HasFreeHealerWeave(IReadOnlyList<Input> inputs, float elapsedMs) =>
        due.All(r => Rotation(r.Seat) != PartyRole.RegenHealer || r.Target > 0) &&
        UpcomingInputs(inputs, Owner(PartyRole.RegenHealer), elapsedMs, 800).All(r => r.Target > 0);

    private void FillHealerWeaves(float now, float elapsedMs, IReadOnlyList<Input> inputs, IReadOnlyList<SimEnemy> openTargets,
        bool checkOpenGcd, SimEnemy? finalTarget)
    {
        // A missed second Assize otherwise waits for the third recorded input. Use a
        // free weave only after the scheduled heal, with room for the next recast.
        if (phase == EdenPhase.Pandora && checkOpenGcd && elapsedMs is >= 42000 and < 47000 &&
            !usedSeats.Contains(Owner(PartyRole.RegenHealer)) && world.Party.Get(Owner(PartyRole.RegenHealer)) is { Proxy.ClassJob: 24 } assizeMage &&
            AutomaticPartyInput(assizeMage) && models.TryGetValue(assizeMage, out var assizeModel) && !assizeModel.Faulted &&
            CombatJobActionPolicy.WeaveFits(CombatJobActionPolicy.GcdRemaining(assizeModel), .7) &&
            CombatAttackTarget.InRange(assizeMage, openTargets[0], 15) && assizeModel.Actions(3571).Any(a => a.Ready) &&
            HasFreeHealerWeave(inputs, elapsedMs))
        {
            var extra = new Input((int)elapsedMs, Owner(PartyRole.RegenHealer), 3571, (int)EdenActor.Pandora, 0);
            TrySpendSeat(extra, assizeModel, now);
        }
        // Keep checking the real recast after a missed weave or a change in joint kill margin.
        if (!preparing && (checkOpenGcd || finalTarget != null) && !usedSeats.Contains(Owner(PartyRole.RegenHealer)) &&
            (phase == EdenPhase.Pandora && PandoraWeaveOpen(partyBurstWindows, now - entered) ||
             phase == EdenPhase.Both && elapsedMs >= JointPresenceMs && !ReserveForPandora) &&
            world.Party.Get(Owner(PartyRole.RegenHealer)) is { Proxy.ClassJob: 24 } mage && AutomaticPartyInput(mage) && models.TryGetValue(mage, out var spells) &&
            !spells.Faulted && spells.Resource("SACRED_SIGHT") == 0 && spells.Actions(136).Any(a => a.Ready && a.ActionId == 136) &&
            HasFreeHealerWeave(inputs, elapsedMs))
        {
            var presence = new Input((int)elapsedMs, Owner(PartyRole.RegenHealer), 136, -(int)Owner(PartyRole.RegenHealer) - 1, 0);
            TrySpendSeat(presence, spells, now);
        }
    }

    private SimEnemy? FinalAttackTarget(IReadOnlyList<SimEnemy> openTargets)
    {
        // A surviving original may still be casting its HP check after the recording ends.
        if (phase == EdenPhase.Ice)
            return openTargets.FirstOrDefault(e => e.BNpcBaseId == (uint)EdenActor.Veil && e.Casting.ActionId == 40259);
        if (phase == EdenPhase.Both)
            return openTargets.Where(e => e.Casting.ActionId is 40245 or 40305).MaxBy(e => e.Health);
        if (phase is not (EdenPhase.Fatebreaker or EdenPhase.Usurper or EdenPhase.Oracle or EdenPhase.Pandora)) return null;
        var casting = openTargets.FirstOrDefault(e => e.Casting.ActionId is 40128 or 40224 or 40300 or 40327);
        if (casting != null || phase != EdenPhase.Pandora || encounter is not IFruCombatTimeline { TimeUntilPandoraRelease: > 0 })
            return casting;
        return openTargets.FirstOrDefault(e => e.BNpcBaseId == (uint)EdenActor.Pandora);
    }

    private void FillFinalAttacks(float now, float elapsedMs, IReadOnlyList<Input> inputs, IReadOnlyList<SimEnemy> openTargets,
        SimEnemy? ordinaryTarget, SimEnemy finalTarget)
    {
        if (!transport.TryBind(finalTarget, out var original) || original == null) return;
        foreach (var (seat, actor) in world.Party.FilledSlots())
        {
            if (usedSeats.Contains(seat) || !actor.IsAlive() || actor.ActionsLocked || actor.Casting.IsBusy ||
                !models.TryGetValue(actor, out var model) || model.Faulted) continue;
            var upcoming = UpcomingInputs(inputs, seat, elapsedMs, 6000);
            // A queued combo GCD leaves its weave free. Support and burst assignments still own their slots.
            bool lastSoul = CombatReaperActionPolicy.CanSpendLastSoul(model, (encounter as IFruCombatTimeline)?.TimeUntilPandoraRelease);
            bool LeavesSoulWeave(Input input) => input.Action is 24373 or 24374 or 24375 || lastSoul &&
                input.Target == finalTarget.BNpcBaseId && input.MedicineItem == 0 && input.Action is not (4241 or 4243) &&
                Natives.Data.Action(input.Action)?.ActionCategory is 2 or 3;
            if (model.JobRotationProfile == CombatReaperActionPolicy.Level100 && (model.Resource("SOUL") == 100 || lastSoul) &&
                AutomaticPartyInput(actor) && CombatJobActionPolicy.WeaveFits(CombatJobActionPolicy.GcdRemaining(model), .7) &&
                due.All(input => input.Seat != seat || LeavesSoulWeave(input)) &&
                upcoming.All(input => input.TimeMs >= elapsedMs + 850 || LeavesSoulWeave(input)) &&
                TrySpendOverflow(seat, actor, model, openTargets, upcoming, elapsedMs, now)) continue;
            if (PendingInputReservesSlot(seat, model)) continue;
            if (phase == EdenPhase.Ice && FreshUsurperPractice && Rotation(seat) is PartyRole.RegenHealer or PartyRole.OffTank &&
                upcoming.All(r => r.TimeMs >= elapsedMs + 700))
            {
                uint weave = Rotation(seat) == PartyRole.RegenHealer ? 3571u : 16461u;
                if (model.Actions(weave).Any(a => a.Ready))
                {
                    var extra = new Input((int)elapsedMs, seat, weave, (int)finalTarget.BNpcBaseId, 0);
                    if (TryObservedInput(extra, model, now)) continue;
                }
            }
            if (phase == EdenPhase.Ice && FreshUsurperPractice && Rotation(seat) == PartyRole.OffTank && model.Actions(36922).Any(skill => skill.Ready) &&
                upcoming.All(r => r.TimeMs >= elapsedMs + 700))
            {
                var honor = new Input((int)elapsedMs, seat, 36922, (int)finalTarget.BNpcBaseId, 0);
                if (TryObservedInput(honor, model, now)) continue;
            }
            var action = PickFinalAttack(actor, model, original, finalTarget, candidate =>
                ordinaryTarget != null && CombatJobActionPolicy.OrdinaryAttackButton(model.JobRotationProfile) != 0 && candidate.Kind != "ability" || upcoming.Any(r =>
            {
                if (ordinaryTarget != null && IsOrdinarySlot(r, model, ordinaryTarget)) return false;
                bool nextGcd = r.MedicineItem == 0 && Natives.Data.Action(r.Action)?.ActionCategory is 2 or 3;
                float lockSeconds = candidate.Kind == "ability" ? .7f : nextGcd ? candidate.RecastSeconds : MathF.Max(.7f, candidate.CastSeconds);
                return elapsedMs + 1000 * lockSeconds > r.TimeMs;
            }));
            if (action == null) continue;
            var fill = new Input((int)elapsedMs, seat, action.ActionId, (int)finalTarget.BNpcBaseId, 0);
            TryObservedInput(fill, model, now);
        }
    }
}
