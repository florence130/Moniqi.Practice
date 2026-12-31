using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using Input = AnoMech.Scenarios.Fru.Encounter.FruPartyProfile.Input;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed partial class FruPartyCombat
{
    private (Input Button, CombatJobModelAction Skill)? ResolveReadySkill(SimCharacter npc, CombatJobModelBridge model, Input input, float now, SimEnemy? iceTarget)
    {
        var choices = model.Actions(input.Action);
        var action = choices.FirstOrDefault(a => a.Ready);
        if (action == null && input.Target > 0 && choices.Any(a => a.Availability.GetProperty("status").GetProperty("unavailableReasons")
            .EnumerateArray().Any(reason => reason.GetString() == "skill requirements not satisfied")))
        {
            // A different proc roll can remove a recorded GCD. Substitute an available
            // proc or combo on the same original target while leaving all planned weaves intact.
            uint[] alternatives = (npc.Proxy?.ClassJob, input.Action) switch
            {
                (35, 7510 or 7511 or 37006) => model.Resource("WHITE_MANA") < model.Resource("BLACK_MANA")
                    ? [7511, 7510, 37004] : [7510, 7511, 37004],
                (38, 16005 or 15991 or 15992 or 36983 or 36984) => [15992, 15991, 15990, 15989],
                _ => []
            };
            foreach (var candidate in alternatives)
            {
                if (candidate == input.Action) continue;
                action = model.Actions(candidate).FirstOrDefault(a => a.Ready && (!a.HasCombo || a.ComboReady));
                if (action == null) continue;
                input = input with { Action = candidate };
                break;
            }
        }
        if (input.Target > 0 && model.JobRotationProfile == CombatDarkKnightActionPolicy.Level100 &&
            CombatDarkKnightActionPolicy.DeliriumWeaponskill(model, input.Action) is { } delirium)
        {
            action = delirium;
            input = input with { Action = delirium.ActionId };
        }
        if (model.JobRotationProfile == CombatReaperActionPolicy.Level100 && input.Target > 0 &&
            CombatReaperActionPolicy.ResolveAttack(model, input.Action, action) is { } reaper)
        {
            action = reaper;
            input = input with { Action = reaper.ActionId };
        }
        if (input.Target > 0 && now - entered >= input.TimeMs / 1000f + .45f &&
            (iceTarget ?? encounter.DamageTargets.FirstOrDefault(enemy => enemy.BNpcBaseId == input.Target)) is { } originalEnemy &&
            ReplacementWeaponskill(npc, originalEnemy, model, input.Action, action, now) is { } replacement)
        {
            action = replacement;
            input = input with { Action = replacement.ActionId };
        }
        if (model.JobRotationProfile == CombatPaladinActionPolicy.Level100 && input.Target > 0 &&
            (iceTarget ?? encounter.DamageTargets.FirstOrDefault(e => e.BNpcBaseId == input.Target)) is { } swordTarget &&
            CombatPaladinActionPolicy.SelectWeaponskill(model, input.Action, action, id =>
                Metadata(npc, id) is { } weapon && InWeaponskillRange(npc, swordTarget, weapon.EffectiveRange)) is { } sword)
        {
            action = sword;
            input = input with { Action = sword.ActionId };
        }
        if (action == null) return null;
        if (phase == EdenPhase.Both && action.ActionId == 2240 && NinjaPlans.CrowdsFinalRaiton(input.TimeMs, now - entered) &&
            model.Resource("KASSATSU") > 0) return null;
        // Recorded attacks and ResolveAttack can both select Perfectio independently.
        // Re-enter normal target, range, mark and native checks with the earned strike or combo.
        if (input.Action == 36973 && DeferPerfectio(npc, now))
        {
            if (input.Target <= 0 || model.Resource("ENSHROUDED") > 0) return null;
            uint fallback = CombatReaperActionPolicy.EarnedStrike(model);
            if (fallback == 0) fallback = CombatJobActionPolicy.CurrentComboButton(model, 24373);
            if (model.Actions(fallback).FirstOrDefault(a => a.ActionId == fallback && a.Ready && (!a.HasCombo || a.ComboReady)) is not { } ready) return null;
            action = ready;
            input = input with { Action = fallback };
        }
        // The original finishes its cast before the lethal helper. A moving or hardcasting
        // Scholar can still land Ruin II while the final Broil would arrive after release.
        if (phase == EdenPhase.Pandora && input.Action == 25865 && action.CastSeconds > 0 &&
            encounter is IFruCombatTimeline { TimeUntilPandoraRelease: { } remainingTime } &&
            remainingTime > .7f && remainingTime < action.CastSeconds + .45f &&
            model.Actions(17870).FirstOrDefault(a => a.Ready) is { } lastRuin)
        {
            action = lastRuin;
            input = input with { Action = lastRuin.ActionId };
        }
        return AdjustMovingCast(npc, model, input, now, action);
    }

    private (Input Button, CombatJobModelAction Skill)? AdjustMovingCast(SimCharacter npc, CombatJobModelBridge model, Input input, float now,
        CombatJobModelAction action)
    {
        if ((input.Target > 0 && input.Action is 25859 or 25865 ||
             phase == EdenPhase.Usurper && input.TimeMs is >= 38000 and <= 50000 && input.Action is 185 or 37010 ||
             npc is SimPartyNpc && Rotation(input.Seat) == PartyRole.ShieldHealer &&
             CanSwiftcastMovingShield(phase, input, (now - entered) * 1000)) &&
            action.CastSeconds > 0 &&
            (!RecordedCastFits(npc, input.Action, now, action.CastSeconds) || npc.MoveDestination != null && retriedCasts.Contains(input)))
        {
            var elapsed = (int)((now - entered) * 1000);
            if (model.Actions(7561).Any(skill => skill.Ready) && !due.Any(r => r.Seat == input.Seat && r.Action == 7561) &&
                !CombatInputs().Skip(cursor).TakeWhile(r => r.TimeMs < elapsed + 40000).Any(r => r.Seat == input.Seat && r.Action == 7561))
            {
                var swift = new Input(elapsed, input.Seat, 7561, -((int)input.Seat + 1), 0);
                if (TryObservedInput(swift, model, now)) return null;
            }
            if (input.Action == 25865 && model.Actions(17870).FirstOrDefault(skill => skill.Ready) is { } ruin)
            {
                input = input with { Action = ruin.ActionId };
                action = ruin;
            }
        }
        return (input, action);
    }

    private bool RecordedCastFits(SimCharacter npc, uint action, float now, float seconds) =>
        seconds <= 0 || CanCastWhileSteering(npc) || npc.CastFitsBeforeDeparture(now, seconds) &&
            (phase != EdenPhase.Pandora || action is not (25859 or 25865) || npc is not SimPartyNpc ||
                FruPandoraSequence.HealerCastFitsWings(now - entered, seconds - Plugin.Config.CastInterruptThreshold)) &&
            (!npc.NeedsCastTravel || CanPauseForCast(npc, now, seconds));

    private bool SubmitRecordedSkill(SimCharacter npc, CombatJobModelBridge model, Input input, float now, SimEnemy? iceTarget,
        CombatJobModelAction action, uint? playerMudra)
    {
        if (Metadata(npc, input.Action) is not { } row || !RecordedCastFits(npc, input.Action, now, action.CastSeconds)) return false;
        if (!preparing && npc is SimPartyNpc && action.ActionId is 16470 or 16469 &&
            model.JobRotationProfile == CombatDarkKnightActionPolicy.Level100 &&
            ReserveShieldMana(phase, input.Seat, (now - entered) * 1000, model.Resource("MANA"), model.Resource("DARK_ARTS"),
                due, CombatInputs(), cursor)) return false;
        // Retried recorded attacks and fresh fillers spend the same GCD. Protect the
        // assigned support spell at submission, after all button substitutions.
        if (!preparing && input.Target > 0 && action.Kind == "spell" &&
            model.JobRotationProfile is CombatScholarActionPolicy.Level100 or CombatWhiteMageActionPolicy.Level100 &&
            (!HealerAttackFunded(input.Seat, model, action, now) || HealerAssignmentNeedsGcd(input.Seat, model, action, now))) return false;
        // When the earlier Death's Design GCD is delayed, Gluttony must wait for it.
        // Reversing these two recorded inputs cancels both real Executioner stacks.
        if (input.Action == 24393 && npc is SimPartyNpc && npc.Proxy?.ClassJob == 39 &&
            due.Any(prior => prior.Seat == input.Seat && prior.TimeMs < input.TimeMs && prior.Action == 24378)) return false;
        // The recorded cast has no actor target for these fields. Choose a real location from the
        // current formation; the job engine checks range, resources and each recipient on every tick.
        var groundRule = row.CastType == 7 && input.Target == 0
            ? CombatGroundEffectRules.Embedded.Placement(model.Snapshot.GetProperty("job").GetString()!, input.Action, 100) : null;
        Vector3? ground = groundRule == null ? null : FieldCentre(npc, groundRule);
        var target = RecordedTarget(npc, input, now, iceTarget, action, row, ground.HasValue);
        if (target == null || target.IsAlive() == action.Resurrection || (target != npc && Vector3.Distance(npc.Position, target.Position) >
            row.EffectiveRange + npc.HitboxRadius + target.HitboxRadius) || !transport.TryBind(target, out var token)) return false;
        if (NpcHealingPolicy.BasicCure(action.ActionId) && !NeedsCure(target)) return false;
        if (model.JobRotationProfile == CombatReaperActionPolicy.Level100 && target is SimEnemy chosenEnemy &&
            action.Kind == "weaponskill" && input.Target > 0 && token != null &&
            CombatReaperActionPolicy.MarkWeaponskill(model, action.ActionId, token,
                encounter is IFruCombatTimeline { TimeUntilPandoraRelease: { } lethal } ? lethal :
                chosenEnemy.EstimatedTargetableSeconds(world.DamageContext, now)) is { } mark &&
            Metadata(npc, mark.ActionId) is { } markRow && CombatAttackTarget.InRange(npc, chosenEnemy, markRow.EffectiveRange))
        {
            input = input with { Action = mark.ActionId };
            action = mark;
            row = markRow;
        }
        // Soul and Esprit survive Crystallize Time. Avoid spending them on a hit
        // that cannot land. A faster combo strike can still fit instead of Soul Slice.
        if (phase == EdenPhase.Both && target is SimEnemy joint &&
            action.ActionId is 24380 or 24389 or 24390 or 24391 or 24393 or 16005 or 36985 &&
            !LandsBeforeJointHide((EdenActor)joint.BNpcBaseId, now - entered, action))
        {
            if (action.ActionId != 24380) return false;
            uint combo = CombatJobActionPolicy.CurrentComboButton(model, 24373);
            if (model.Actions(combo).FirstOrDefault(a => a.ActionId == combo && a.Ready && (!a.HasCombo || a.ComboReady)) is not { } strike ||
                !LandsBeforeJointHide((EdenActor)joint.BNpcBaseId, now - entered, strike) ||
                Metadata(npc, combo) is not { } comboRow || !CombatAttackTarget.InRange(npc, joint, comboRow.EffectiveRange)) return false;
            input = input with { Action = combo };
            action = strike;
            row = comboRow;
        }
        // Adloquium's cast can have ended before its shield arrives. Recheck on the next
        // input window so Deployment consumes its cooldown only with a real donor shield.
        if (input.Action == 3585 && !transport.HasConfirmedShield(model.SourceActor, token!, 297, 0)) return false;
        if (HoldUsurperBurst && !KeepUsurperAssignment(input with { Action = action.ActionId })) return false;
        if (npc is SimPlayer player)
            return !HoldAttack(action, target) && SubmitRecordedPlayer(player, target, input, action, playerMudra, ground, now);
        return npc is SimPartyNpc actor && SubmitNpc(actor, target, model, row, action, input, ground, now);
    }

    private SimCharacter? RecordedTarget(SimCharacter npc, Input input, float now, SimEnemy? iceTarget,
        CombatJobModelAction action, CombatJobActionMetadata row, bool hasGround)
    {
        // The report can name the enemy hit by a caster-centred defensive pulse.
        // The actual input is self-targeted; its delayed area query still checks each enemy in range.
        bool selfPulse = input.Action == 7535 && row.CanTargetSelf && !row.CanTargetHostile ||
            npc is SimPlayer && input.Target > 0 && row.IsSelfCenteredCircle && !row.CanTargetHostile && !row.CanTargetParty && !row.CanTargetAlly;
        SimCharacter? target = input.Target switch
        {
            _ when hasGround || selfPulse => npc,
            < 0 => world.Party.Get(-input.Target - 1),
            0 when row.CanTargetSelf => npc,
            _ => iceTarget ?? encounter.DamageTargets.Where(e => e.BNpcBaseId == input.Target)
                .MinBy(e => Vector3.DistanceSquared(npc.Position, e.Position))
        };
        if (phase == EdenPhase.Usurper && HammerPatient(world.Party, input.Action, input.TimeMs) is { } hammer)
            target = hammer;
        if (phase == EdenPhase.Oracle && input is { Action: 3570, TimeMs: 84344 } && npc.Proxy?.ClassJob == 24)
            target = BlackHaloPatient(world.Party, npc, row.EffectiveRange);
        if (target == null && encounter.CountdownTarget is { } opening && input.Target == opening.BNpcBaseId &&
            encounter.CanPrecast(npc, opening, input.Action, action.CastSeconds)) target = opening;
        // The helper resolves the eight-player hit using the original Usurper's outgoing debuffs.
        if (input.Action == 7560 && target is SimEnemy { BNpcBaseId: (uint)EdenActor.JointOracle } &&
            encounter.DamageTargets.FirstOrDefault(enemy => enemy.BNpcBaseId == (uint)EdenActor.JointUsurper &&
                enemy.Casting.ActionId == 40249 && CombatAttackTarget.Available(enemy) &&
                CombatAttackTarget.InRange(npc, enemy, row.EffectiveRange)) is { } afahSource)
            target = afahSource;
        if (phase == EdenPhase.Both && input.Action is 7432 or 3570 && npc.Proxy?.ClassJob == 24 &&
            encounter.DamageTargets.FirstOrDefault(enemy => enemy.Casting.ActionId is 40249 or 40304) is { } castingBoss)
        {
            var barEnd = now + castingBoss.Casting.Total * (1 - castingBoss.Casting.Progress);
            var vulnerable = world.Party.ActiveMembers().Where(member => member.IsAlive() &&
                (input.Action == 7432 ? !member.HasStatus(1218) : member.Health < member.MaxHealth) &&
                Vector3.Distance(npc.Position, member.Position) <= row.EffectiveRange + npc.HitboxRadius + member.HitboxRadius)
                .MinBy(member => ExpectedStackHealth(member, barEnd));
            if (vulnerable != null) target = vulnerable;
        }
        // Morn Afah compares live HP. Keep DoTs on their assigned original.
        // Only the automatic player or NPC input can choose another original for a direct attack.
        if (phase == EdenPhase.Both && input.Target is (int)EdenActor.JointUsurper or (int)EdenActor.JointOracle &&
            action.DamagePotency > 0 && !action.OverTime.EnumerateArray().Any() && row.CanTargetHostile)
        {
            var bosses = encounter.DamageTargets;
            var preferred = target as SimEnemy;
            if (bosses.Count == 2 && Math.Abs((long)bosses[0].Health - bosses[1].Health) > bosses[0].MaxHealth / 100)
                preferred = bosses[0].Health > bosses[1].Health ? bosses[0] : bosses[1];
            target = AimJointAttack(npc, bosses, preferred, row, action);
        }
        return target;
    }

    private bool SubmitRecordedPlayer(SimPlayer player, SimCharacter target, Input input, CombatJobModelAction action,
        uint? playerMudra, Vector3? ground, float now)
    {
        if (input.Action == 2262) return false;
        if (target is SimEnemy gapTarget && CombatNavigationActions.BlocksTargetedGapCloser(input.Action,
                input.Seat.IsTank() || input.Seat is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB,
                player.Position, player.HitboxRadius, gapTarget.Position, gapTarget.HitboxRadius, player.MoveDestination,
                player.IsForcedMoving || player.NeedsCastTravel || FruPositioning.MechanicOwnsMovement(player) || phase == EdenPhase.Ice,
                player.PlannedDepartureAt, now, holdRangedPosition: true)) return false;
        if (CombatNavigationActions.IsDirectionalDash(input.Action))
        {
            if (RouteDashFacing(player, input.Action) is not { } direction) return false;
            player.TurnTo(direction);
        }
        bool requested = ground is { } point
            ? RequestPlayerField?.Invoke(input.Action, player, world.Coordinates.ToGlobal(point), action.CastSeconds) == true
            : RequestPlayerInput?.Invoke(playerMudra ?? input.Action, player, target, action.CastSeconds) == true;
        if (!requested)
        {
            // Cover the next recorded GCD even when requests are three seconds apart.
            if (input.Action == 36973 && AssistedReaper(player)) perfectioRetryAfter = now + 3.25f;
            if (player.Proxy?.ClassJob == 35 && CombatRedMageActionPolicy.IsAttackGcd(input.Action)) redMagePlayerRetryAfter[input.Action] = now + 1.5f;
            return false;
        }
        if (action.CastSeconds > 0 && player.NeedsCastTravel && !CanCastWhileSteering(player)) player.TryPauseNavigationForCast(now, action.CastSeconds);
        AcceptedPlayerRequests++;
        return true;
    }
}
