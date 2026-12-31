using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using Input = AnoMech.Scenarios.Fru.Encounter.FruPartyProfile.Input;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed partial class FruPartyCombat
{
    private Input ApplyPhaseAssignments(SimCharacter npc, CombatJobModelBridge model, Input input, float now, SimEnemy? iceTarget)
    {
        // A short Fatebreaker can leave Deployment on cooldown past the centre stack.
        // Use Concitation in the Adloquium slot while both light parties are still in range.
        if (phase == EdenPhase.Usurper && input is { Action: 185, TimeMs: 44011 } &&
            Rotation(input.Seat) == PartyRole.ShieldHealer && model.SingleUseCooldown(3585) is { } deployment &&
            now - entered + deployment.Ready > 46.595 && model.Actions(37013).Any(skill => skill.Ready))
            input = input with { Action = 37013, Target = 0 };
        // Whorl cancels outstanding Reaver / Executioner stacks. Both originals are
        // in the same pack after the final Morn Afah, so use the earned cleave first.
        if (phase == EdenPhase.Both && now - entered >= 148.6f && Rotation(input.Seat) == PartyRole.MeleeDpsB && input is { Action: 24379 } &&
            encounter.DamageTargets.MaxBy(e => e.Health) is { } jointTarget)
        {
            uint followup = model.Resource("EXECUTIONER") > 0 ? 36972u : 24384u;
            if ((model.Resource("EXECUTIONER") > 0 || model.Resource("SOUL_REAVER") > 0) && model.Actions(followup).Any(a => a.Ready))
                input = input with { Action = followup, Target = (int)jointTarget.BNpcBaseId };
        }
        if (MayUseAbsoluteZeroAttack(input, out var usurper))
        {
            uint attack = WhiteMageFinisher(model);
            input = input with { Action = attack, Target = (int)usurper!.BNpcBaseId };
        }
        // After the last Morn Afah, the originals only cast their lethal enrages.
        // Both healers can use the remaining GCDs on the living, higher-HP boss.
        if (phase == EdenPhase.Both && input.Seat is PartyRole.RegenHealer or PartyRole.ShieldHealer &&
            input.Action is 37010 or 16534 or 16531 or 185 or 37013 or 37016 &&
            encounter.DamageTargets.Where(e => e.Casting.ActionId is 40245 or 40305).MaxBy(e => e.Health) is { } enraging)
        {
            uint attack = Rotation(input.Seat) == PartyRole.ShieldHealer ? 25865u : WhiteMageFinisher(model);
            input = input with { Action = attack, Target = (int)enraging.BNpcBaseId };
        }
        if (phase == EdenPhase.Pandora && Rotation(input.Seat) == PartyRole.RegenHealer && input.Action == 16535 &&
            input.Target == (int)EdenActor.Pandora && model.Resource("BLOOD_LILY") < 3)
            input = input with { Action = 25859 };
        // Paradise Lost deals its damage at the helper's release. Spend a ripe Blood
        // Lily on the original, or bloom the last lily while two GCDs still fit.
        if (phase == EdenPhase.Pandora && Rotation(input.Seat) == PartyRole.RegenHealer && input.Action == 25859 &&
            encounter.DamageTargets.FirstOrDefault() is { } pandora &&
            (pandora.Casting.ActionId == 40327 || model.Resource("BLOOD_LILY") == 3 &&
                (now - entered > 250 || CombatPartyBuffCoordinator.HasPhysicalRangedBurst(npc, world.Party.Get(Owner(PartyRole.PhysRangedDps))) && HasPartyBuff(npc, 2599, Owner(PartyRole.MeleeDpsB)) ||
                 CombatInputs().Skip(cursor).TakeWhile(r => r.TimeMs < (now - entered + 3) * 1000)
                     .Any(r => Rotation(r.Seat) == PartyRole.RegenHealer && r.Action is 16531 or 16534))))
        {
            if (model.Actions(16535).Any(skill => skill.Ready)) input = input with { Action = 16535 };
            else if (model.Resource("BLOOD_LILY") == 2 && model.Actions(16534).Any(skill => skill.Ready))
                input = input with { Action = 16534, Target = 0 };
        }
        // A countdown target only admits a cast that completes after engagement. Keep the
        // planned Glare here so a ready instant Misery cannot replace the precast.
        if (!preparing && input.Target > 0 && input.Action is 25859 or 37009)
            input = input with { Action = CombatWhiteMageActionPolicy.AttackButton(model, input.Action) };
        if (input.Target > 0 && input.Action is 25859 or 16532 or 25865 or 16540 or 17870 &&
            (iceTarget ?? encounter.DamageTargets.Where(e => e.BNpcBaseId == input.Target && CombatAttackTarget.Available(e))
                .MinBy(e => Vector3.DistanceSquared(npc.Position, e.Position))) is { } spellTarget &&
            transport.TryBind(spellTarget, out var spellToken) && spellToken != null)
        {
            double? lifetime = encounter is IFruCombatTimeline { TimeUntilPandoraRelease: { } release } ? release :
                spellTarget.EstimatedTargetableSeconds(world.DamageContext, now);
            if (encounter.TargetableFor(spellTarget) is { } untilHidden)
                lifetime = Math.Min(untilHidden, lifetime ?? double.PositiveInfinity);
            bool fillerFits = npc.MoveDestination == null;
            if (input.Action == 17870)
                fillerFits = !npc.IsForcedMoving && model.Actions(25865).FirstOrDefault(a => a.ActionId == 25865 && a.Ready) is { } broil &&
                    RecordedCastFits(npc, input.Action, now, broil.CastSeconds) && !retriedCasts.Contains(input);
            input = input with { Action = CombatJobActionPolicy.HealerDamageSpell(model, input.Action, spellToken, lifetime, fillerFits) };
        }
        if (phase == EdenPhase.Pandora && Rotation(input.Seat) == PartyRole.PhysRangedDps && input is { Target: (int)EdenActor.Pandora } &&
            input.Action is 15989 or 15990 or 15991 or 15992 or 16005)
        {
            // Flourish can arrive before Standard Step's shared recast. Spend the granted
            // Finishing Move in a later filler slot, after any outstanding Last Dance.
            if (model.Resource("LAST_DANCE_READY") > 0 && model.Actions(36983).Any(a => a.Ready))
                input = input with { Action = 36983 };
            else if (model.Resource("FINISHING_MOVE_READY") > 0 && model.Actions(36984).Any(a => a.Ready))
                input = input with { Action = 36984 };
        }
        return input;
    }

    private static uint WhiteMageFinisher(CombatJobModelBridge model) =>
        model.Actions(16535).Any(skill => skill.Ready) ? 16535u : 25859u;

    private Input ResolveFatebreakerHealing(SimCharacter npc, CombatJobModelBridge model, Input input)
    {
        // A different Fall of Faith roll or a ticking Burnished Glory can leave a light
        // party below the next stack's damage. Spend an available healing GCD in range.
        if (phase == EdenPhase.Fatebreaker && Rotation(input.Seat) == PartyRole.ShieldHealer && input is { Action: 25865 } &&
            encounter.DamageTargets.FirstOrDefault(enemy => enemy.BNpcBaseId == (uint)EdenActor.Fatebreaker) is { } bleedCaster &&
            (bleedCaster.Casting.ActionId == 40170 && world.Party.Get(PartyRole.CasterDps) is { } casterAtRisk &&
                casterAtRisk.IsAlive() && casterAtRisk.ConfirmedShieldHp == 0 && Vector3.DistanceSquared(npc.Position, casterAtRisk.Position) <= 20 * 20 ||
             world.Party.ActiveMembers().Count(member => member.FindStatus(2951, bleedCaster.GameObjectId) != null &&
                ((ulong)member.Health + member.ConfirmedShieldHp) * 2 < member.MaxHealth &&
                Vector3.DistanceSquared(npc.Position, member.Position) <= 20 * 20) >= 2) &&
            model.Actions(37013).Any(skill => skill.Ready))
        {
            input = input with { Action = 37013, Target = 0 };
        }
        if (phase == EdenPhase.Fatebreaker && Rotation(input.Seat) == PartyRole.RegenHealer && input is { Action: 25859 })
        {
            bool fallBaits = world.Party.ActiveMembers().Any(m => m.HasStatus(1051) || m.HasStatus(2304));
            var caster = encounter.DamageTargets.FirstOrDefault(enemy => enemy.BNpcBaseId == (uint)EdenActor.Fatebreaker);
            if (world.Party.ActiveMembers().Count(m => m.Health * 4UL < m.MaxHealth * 3UL &&
                (fallBaits || input.TimeMs == 119226 || caster != null && m.FindStatus(2951, caster.GameObjectId) != null) &&
                Vector3.DistanceSquared(npc.Position, m.Position) <= 20 * 20) >= 2)
            {
                uint heal = model.Actions(16534).Any(skill => skill.Ready) ? 16534u : 37010u;
                if (model.Actions(heal).Any(skill => skill.Ready)) input = input with { Action = heal, Target = 0 };
            }
        }
        return input;
    }

    private Input ResolveEarnedButton(SimCharacter npc, CombatJobModelBridge model, Input input, float now)
    {
        if (phase is EdenPhase.Usurper or EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora &&
            npc.Proxy?.ClassJob == 38 && input.Target > 0 && input.Action is 15989 or 15990 or 15991 or 15992 or 16005)
        {
            var esprit = model.Resource("ESPRIT_GAUGE");
            if (input.Action is 15989 or 15990 && esprit >= 80 && model.Actions(16005).Any(skill => skill.Ready))
                input = input with { Action = 16005 };
            bool dawn = model.Resource("DANCE_OF_THE_DAWN_READY") > 0;
            int threshold = dawn || phase == EdenPhase.Pandora && HasPartyBuff(npc, 1822, Owner(PartyRole.PhysRangedDps)) ? 50 : 85;
            uint spend = dawn ? 36985u : 16005u;
            if (esprit >= threshold && model.Actions(spend).Any(skill => skill.Ready)) input = input with { Action = spend };
        }
        if (input.Target > 0 && CombatNinja90Rotation.EarnedRaiju(model, input.Action) is { } raiju)
            input = input with { Action = raiju.ActionId };
        if (model.JobRotationProfile == CombatReaperActionPolicy.Level100 && input.Target > 0 &&
            CombatReaperActionPolicy.EarnedWeaponskill(model, input.Action) is { } earnedReaping)
            input = input with { Action = earnedReaping.ActionId };
        if (phase == EdenPhase.Pandora && model.JobRotationProfile == CombatReaperActionPolicy.Level100 &&
            input.Target == (int)EdenActor.Pandora && input.Action is 24373 or 24374 or 24375 or 24380 or 24395 or 24396 &&
            model.Resource("ENSHROUDED") == 0 && model.Resource("SOUL_REAVER") == 0 && model.Resource("EXECUTIONER") == 0 &&
            model.Resource("PERFECTIO_PARATA") == 0 && model.Resource("IMMORTAL_SACRIFICE") > 0 &&
            model.Resource("BLOODSOWN_CIRCLE") == 0 && (HasPartyBuff(npc, 2599, Owner(PartyRole.MeleeDpsB)) || now - entered >= 248f) &&
            model.Actions(24385).Any(a => a.Ready))
            input = input with { Action = 24385 };
        if (model.JobRotationProfile == CombatReaperActionPolicy.Level100 && input.Target > 0 &&
            input.Action is 24373 or 24374 or 24375 or 24380 && model.Resource("ENSHROUDED") == 0 && model.Resource("SOUL_REAVER") == 0 && model.Resource("EXECUTIONER") == 0)
        {
            if (!DeferPerfectio(npc, now) && model.Resource("PERFECTIO_PARATA") > 0 && model.Actions(36973).Any(a => a.Ready)) input = input with { Action = 36973 };
            else if (model.Resource("SOUL") <= 50 && model.Actions(24380).Any(a => a.Ready)) input = input with { Action = 24380 };
        }
        // A simulated partner can generate less Esprit than the recorded Dancer. Use
        // Technical Finish's earned Tillana to fund the next spender on this GCD.
        if (phase == EdenPhase.Pandora && encounter is IFruCombatTimeline { StartingPhase: not EdenPhase.Pandora } &&
            Rotation(input.Seat) == PartyRole.PhysRangedDps && input is { Target: (int)EdenActor.Pandora, Action: 36985 or 16005 } &&
            model.Resource("ESPRIT_GAUGE") < 50 && model.Actions(25790).Any(a => a.Ready))
            input = input with { Action = 25790 };
        // Tillana gives 50 Esprit. Spend the current gauge first, then use its
        // still-active grant in the next filler slot once that 50 will fit.
        if (phase == EdenPhase.Pandora && Rotation(input.Seat) == PartyRole.PhysRangedDps && input.Target == (int)EdenActor.Pandora &&
            input.Action is 25790 or 15989 or 15990 or 15991 or 15992 or 16005 &&
            (model.Resource("FLOURISHING_FINISH") > 0 || model.Resource("ESPRIT_GAUGE") >= 80))
        {
            uint dance = model.Resource("ESPRIT_GAUGE") <= 50 ? 25790u :
                model.Resource("DANCE_OF_THE_DAWN_READY") > 0 ? 36985u : 16005u;
            if (model.Actions(dance).Any(a => a.Ready)) input = input with { Action = dance };
        }
        if (input.Target > 0) input = input with { Action = CombatJobActionPolicy.CurrentComboButton(model, input.Action) };
        if (phase == EdenPhase.Pandora && input.Target == (int)EdenActor.Pandora)
        {
            if (input.Action is 3617 or 3623 or 3632 && model.Resource("DELIRIUM") == 0 &&
                model.Resource("BLOOD_GAUGE") >= (encounter is IFruCombatTimeline { TimeUntilPandoraRelease: > 0 } ? 50 : 80) &&
                model.Actions(7392).Any(skill => skill.Ready)) input = input with { Action = 7392 };
        }
        if (input.Action is 15995 or 15996 && CombatJobActionPolicy.RecoverDancerAreaProc(model, input.Action) is { } filler &&
            Metadata(npc, filler.ActionId) is { } attackRow &&
            CombatAttackTarget.FirstReachable(npc, encounter.DamageTargets, attackRow.EffectiveRange,
                encounter.DamageTargets.FirstOrDefault(enemy => enemy.BNpcBaseId == input.Target)) is { } reachable &&
            encounter.CanApplyPartyDamage(world, npc, reachable, filler.ActionId, world.DamageContext))
            input = input with { Action = filler.ActionId, Target = (int)reachable.BNpcBaseId };
        if (input.Target > 0 && model.JobRotationProfile == CombatJobActionPolicy.DancerCombo100 &&
            CombatJobActionPolicy.DancerAreaButton(input.Action, model.Resource("WINDMILL_COMBO") > 0) is var area && area != 0 &&
            Metadata(npc, area) is { CanTargetSelf: true, EffectRange: > 0 } areaRow &&
            encounter.DamageTargets.Count(enemy => encounter.CanApplyPartyDamage(world, npc, enemy, area, world.DamageContext) &&
                Vector3.Distance(npc.Position, enemy.Position) <= areaRow.EffectRange + enemy.HitboxRadius) >= 2 &&
            model.Actions(area).Any(skill => skill.ActionId == area && skill.Ready))
            input = input with { Action = area, Target = 0 };
        return input;
    }
}
