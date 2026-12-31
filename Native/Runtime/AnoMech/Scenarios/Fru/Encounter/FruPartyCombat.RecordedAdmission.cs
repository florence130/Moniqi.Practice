using System.Linq;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using Input = AnoMech.Scenarios.Fru.Encounter.FruPartyProfile.Input;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed partial class FruPartyCombat
{
    private bool TryObservedInput(Input input, CombatJobModelBridge model, float now)
    {
        if (!TryInput(input, now)) return false;
        ObserveRecordedInput?.Invoke(input, model, true);
        return true;
    }

    private bool RequestRecordedFeint(Input input, SimPlayer drg)
    {
        var enemy = encounter.DamageTargets.FirstOrDefault(e => e.BNpcBaseId == input.Target && CombatAttackTarget.Available(e));
        if (pendingFeint.HasValue || enemy == null || enemy.ActiveStatusSnapshot.Any(s => s.StatusId == 1195) || MedicineLocksDragoon ||
            ActionActorSnapshot.Capture(drg) is not { } sourceLife || ActionActorSnapshot.Capture(enemy) is not { } targetLife ||
            RequestPlayerInput!(7549, drg, enemy, 0) != true) return false;
        pendingFeint = (input, sourceLife, targetLife);
        AcceptedPlayerRequests++;
        return true;
    }

    private bool TryRecordedLimitBreak(Input input, SimCharacter member, float now)
    {
        bool tank = input.Action == 4241;
        var limitBreak = AnoMech.Core.UserActions.LimitBreakHandler.ActionId(member.Proxy?.ClassJob ?? 0, 3);
        if (world.Party.LimitBreak.FilledBars != 3 || (tank ? !input.Seat.IsTank() || limitBreak is not (199 or 4240 or 4241 or 17105) :
            !AnoMech.Core.UserActions.LimitBreakHandler.IsMeleeThree(limitBreak))) return false;
        if (tank && member is SimPartyNpc) return world.Party.UsePartyTankLimitBreakThree(input.Seat);
        var original = encounter.DamageTargets.SingleOrDefault(e => e.BNpcBaseId == input.Target);
        if (!tank && (original == null || !encounter.CanApplyPartyDamage(world, member, original, limitBreak, world.DamageContext)))
            return false;
        if (member is SimPlayer caster)
        {
            if (Natives.Data.Action(limitBreak) is not { } lb ||
                RequestPlayerInput?.Invoke(limitBreak, caster, tank ? caster : original!, lb.CastSeconds) != true) return false;
            caster.TryPauseNavigationForCast(now, lb.CastSeconds);
            AcceptedPlayerRequests++;
            return true;
        }
        return world.Party.UseMeleeLimitBreak(input.Seat, original!);
    }

    private Input? RouteRecordedInput(SimCharacter member, Input input, float now, out SimEnemy? iceTarget)
    {
        iceTarget = null;
        if (!FruRecordedParty.Matches(Rotation(input.Seat), member.Proxy?.ClassJob))
        {
            // A steered DRG has its own attack loop but shares the same self-targeted role action.
            if (input.Action is not (7548 or 7559) && !UsesAlternateRotation(member)) return null;
            if (member.Proxy is not { Level: 100 } equipped || !AcceptsEquippedRecording(input, equipped.ClassJob)) return null;
            if (IsRoleDebuff(input) &&
                Model(member) is { Faulted: false } altMitigationModel)
            {
                AdvanceModel(member, altMitigationModel, now);
                if (!altMitigationModel.Faulted && altMitigationModel.Resource("ACTIVE_DEMI") > 0 &&
                    !CombatJobActionPolicy.WeaveFits(CombatJobActionPolicy.GcdRemaining(altMitigationModel), .75)) return null;
            }
            if (input.MedicineItem != 0)
                input = input with { MedicineItem = EquippedMedicine(member) };
            else if (Rotation(input.Seat) == PartyRole.PhysRangedDps && input.Action == 16012)
                input = input with { Action = member.Proxy!.ClassJob == 23 ? 7405u : 16889u, Target = -((int)input.Seat + 1) };
        }
        if (phase is EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora && input.Action is 125 or 173 or 7523 &&
            world.Party.ActiveMembers().Count() == 8 && encounter.DamageTargets.MaxBy(e => e.Health) is { } enemyForRaise)
            input = input with { Action = input.Action switch { 125 => 25859u, 173 => 25865u, _ => 37004u }, Target = (int)enemyForRaise.BNpcBaseId };
        if (phase == EdenPhase.Both && input.Target is (int)EdenActor.JointOracle or (int)EdenActor.JointUsurper &&
            encounter.DamageTargets is { Count: 1 } survivors && survivors[0].BNpcBaseId != input.Target &&
            Metadata(member, input.Action) is { CanTargetHostile: true } && Model(member) is { Faulted: false } attacker &&
            attacker.Actions(input.Action).Any(skill => skill.DamagePotency > 0))
            input = input with { Target = (int)survivors[0].BNpcBaseId };
        if (phase == EdenPhase.Ice && input.Target is (int)EdenActor.Light or (int)EdenActor.Dark or (int)EdenActor.Veil)
        {
            // A recorded melee input may still resolve to a legal ranged replacement.
            float? range = Metadata(member, input.Action) is { CanTargetHostile: true, EffectiveRange: >= 15 } reach
                ? reach.EffectiveRange : null;
            iceTarget = FruIceSequence.AttackTarget(input.Seat, member, encounter.DamageTargets, range);
            if (iceTarget == null) return null;
            input = input with { Target = (int)iceTarget.BNpcBaseId };
        }
        if (phase == EdenPhase.Pandora && Rotation(input.Seat) == PartyRole.ShieldHealer && input.Action == 25865 &&
            (now - entered) * 1000 - input.TimeMs > 1000 &&
            PandoraInputs.Skip(cursor).TakeWhile(r => r.TimeMs < (now - entered + 2.5f) * 1000).Concat(due)
                .Any(r => r.Seat == input.Seat && r.Action == 37013 && r.TimeMs > input.TimeMs)) return null;
        return input;
    }

    private bool CanSpendRecordedResources(CombatJobModelBridge model, Input input, float now)
    {
        // A queued weave between the first sign and the ninjutsu turns the sequence into Rabbit Medium.
        if (model.JobRotationProfile == CombatNinja90Rotation.Level100 && !IsNinjutsuInput(input.Action) &&
            model.Resource("MUDRA") > 0) return false;
        if (model.JobRotationProfile == CombatScholarActionPolicy.Level100 && input.Action is 167 or 188)
        {
            int flow = (int)model.Resource("AETHERFLOW");
            if (flow == 0 && model.Actions(166).Any(skill => skill.Ready))
            {
                var refill = new Input((int)((now - entered) * 1000), input.Seat, 166, -((int)input.Seat + 1), 0);
                TryObservedInput(refill, model, now);
                return false;
            }
            if (input.Action == 167 && flow > 0)
            {
                var refillIn = model.SecondsToNextCharge("cd_AETHERFLOW");
                var until = (now - entered + refillIn) * 1000;
                int assigned = due.Concat(CombatInputs().Skip(cursor).TakeWhile(r => r.TimeMs < until))
                    .Count(r => r.Seat == input.Seat && r.TimeMs < until && r.Action is 188 or 189 or 3583 or 7434);
                if (CombatScholarActionPolicy.ReserveHealingStacks(flow, assigned)) return false;
            }
        }
        return true;
    }

    private bool TryRecordedMedicine(CombatJobModelBridge model, Input input, float now)
    {
        if (!model.TryUseMedicine100(input.MedicineItem)) return false;
        DiagnosticLog.Info($"[FruMedicine] {input.Seat} item={input.MedicineItem} phase={phase} time={now - entered:F3}");
        return true;
    }
}
