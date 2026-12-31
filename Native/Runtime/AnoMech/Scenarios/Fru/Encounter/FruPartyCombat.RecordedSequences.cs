using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using Input = AnoMech.Scenarios.Fru.Encounter.FruPartyProfile.Input;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed partial class FruPartyCombat
{
    private Input? ResolveRecordedSequence(SimCharacter npc, CombatJobModelBridge model, Input input, float now, SimEnemy? iceTarget,
        out uint? playerMudra)
    {
        playerMudra = null;
        if (npc.Proxy?.ClassJob == 35 && input.Action == 7521 && CombatRedMageActionPolicy.ManaficationBreaksCombo(model)) return null;
        if (ResolveReaperSequence(npc, model, input, now, iceTarget) is not { } reaper) return null;
        if (ResolveNinjaSequence(npc, model, reaper, now, out playerMudra) is not { } ninja) return null;
        if (ResolveDanceStep(npc, model, ninja) is not { } step) return null;
        input = ResolveFatebreakerHealing(npc, model, step);
        if (model.JobRotationProfile == CombatRedMageActionPolicy.Level100 && input.Target > 0 && CombatRedMageActionPolicy.IsAttackGcd(input.Action) &&
            (iceTarget ?? encounter.DamageTargets.FirstOrDefault(enemy => enemy.BNpcBaseId == input.Target)) is { } attackTarget)
        {
            var chosen = RedMageAttack(npc, attackTarget, model, input.Action, now);
            if (chosen == null) return null;
            input = input with { Action = chosen.ActionId };
        }
        return input;
    }

    private Input? ResolveReaperSequence(SimCharacter npc, CombatJobModelBridge model, Input input, float now, SimEnemy? iceTarget)
    {
        SimEnemy? ReaperTarget() => iceTarget ?? encounter.DamageTargets
            .Where(enemy => CombatAttackTarget.Available(enemy) && (input.Target <= 0 || enemy.BNpcBaseId == input.Target))
            .MinBy(enemy => Vector3.DistanceSquared(npc.Position, enemy.Position));
        if (model.JobRotationProfile == CombatReaperActionPolicy.Level100 &&
            CombatReaperActionPolicy.HoldsGenerator(input.Action, model.Resource("ENSHROUDED") > 0, model.Resource("PERFECTIO_PARATA") > 0))
        {
            if (model.Resource("ENSHROUDED") == 0 && ReaperTarget() is { } targetForFinisher)
            {
                // Keep Enshroud on hold without letting a refused finisher reserve the GCD.
                uint button = DeferPerfectio(npc, now) ? CombatJobActionPolicy.CurrentComboButton(model, 24373) : 36973u;
                var finisher = new Input((int)((now - entered) * 1000), input.Seat, button, (int)targetForFinisher.BNpcBaseId, 0);
                TryObservedInput(finisher, model, now);
            }
            return null;
        }
        // At the final bar a paid Enshroud can leave no time to consume Harvest's
        // Perfectio Occulta. Bloom Harvest on a free GCD before this last cycle.
        if (phase == EdenPhase.Pandora && Rotation(input.Seat) == PartyRole.MeleeDpsB &&
            encounter is IFruCombatTimeline { TimeUntilPandoraRelease: > 0 and < 22 } &&
            model.Resource("ENSHROUDED") == 0 && model.Resource("PERFECTIO_OCCULTA") == 0 &&
            model.Resource("PERFECTIO_PARATA") == 0 && model.Resource("IMMORTAL_SACRIFICE") > 0)
        {
            if (input.Action == 24394 && model.Resource("BLOODSOWN_CIRCLE") == 0) return null;
            if (input.Action is 24373 or 24374 or 24375 or 24378 or 24380 or 24382 or 24383 &&
                model.Resource("EXECUTIONER") == 0 && model.Resource("SOUL_REAVER") == 0 && model.Actions(24385).Any(a => a.Ready))
                input = input with { Action = 24385 };
        }
        // Keep the recorded Soul Slice on the return and carry gauge through a fast kill.
        if (phase == EdenPhase.Both && now - entered >= 148.6f && Rotation(input.Seat) == PartyRole.MeleeDpsB && input.Action == 24394 &&
            encounter is not IFruCombatTimeline { NeedsJointEnrageBurst: true } &&
            (encounter.DamageTargets.Sum(target => (long)target.Health) < 2_500_000 ||
             encounter.DamageTargets.All(target => target.Casting.ActionId is not (40245 or 40305)) &&
             CombatInputs().Skip(cursor).Any(next => next.Seat == input.Seat && next.Action == 24380))) return null;
        if (phase is EdenPhase.Usurper or EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora && npc.Proxy?.ClassJob == 39 &&
            (input.Action == 24394 && (phase != EdenPhase.Pandora || model.Resource("IDEAL_HOST") == 0 && model.Resource("SHROUD") < 50) &&
             due.Any(prior => prior.Seat == input.Seat && prior.TimeMs < input.TimeMs && prior.Action == 24385) ||
             input.Action is 24395 or 24396 && model.Resource("ENSHROUDED") == 0 &&
             (phase == EdenPhase.Usurper || model.Resource("SHROUD") >= 50 || model.Resource("IDEAL_HOST") > 0) &&
             due.Any(prior => prior.Seat == input.Seat && prior.TimeMs < input.TimeMs && prior.Action == 24394))) return null;
        return input;
    }

    private Input? ResolveNinjaSequence(SimCharacter npc, CombatJobModelBridge model, Input input, float now, out uint? playerMudra)
    {
        playerMudra = null;
        if (phase == EdenPhase.Both && input.TimeMs >= NinjaPlans.ReturnMs && input.Action is 2259 or 18805 or 2264 &&
            CombatAttackTarget.FirstReachable(npc, encounter.DamageTargets, 20) == null) return null;
        // Protect the proc through a delayed weave. An underfunded P2 return
        // still needs a weaponskill to build Ninki before Bunshin can release.
        if (input.Action == 25774 && (phase == EdenPhase.Oracle || phase == EdenPhase.Usurper && model.Resource("NINKI") >= 50) &&
            due.Any(other => other.Seat == input.Seat && other.Action == 16493)) return null;
        if (phase == EdenPhase.Usurper && input.Action == 7402 && (now - entered) * 1000 - input.TimeMs > SupportRetryMs(phase, input) &&
            !CombatJobActionPolicy.WeaveFits(CombatJobActionPolicy.GcdRemaining(model), .7)) return null;
        if (phase == EdenPhase.Both && input.Action == 7402 &&
            NinjaPlans.CrowdsJointWeaponskill(input, due, CombatJobActionPolicy.GcdRemaining(model))) return null;
        if (model.JobRotationProfile == CombatNinja90Rotation.Level100 && input.Action is 7402 or 36960 && model.Resource("NINKI") < 100)
        {
            var elapsedMs = (now - entered) * 1000;
            if ((NinjaPlans.ReserveForBunshin(phase, elapsedMs) && encounter is not IFruCombatTimeline { NeedsJointEnrageBurst: true }) ||
                due.Any(other => other.Seat == input.Seat && other.Action == 16493)) return null;
            var plan = CombatInputs();
            bool earnsFive = false;
            // A carried P1 cooldown can push Bunshin beyond the ordinary six-second
            // lookahead. Give planned P2 spenders the same horizon as spare weaves.
            float reserveThrough = phase == EdenPhase.Usurper ? NinjaPlans.ReserveThrough(phase, elapsedMs) : elapsedMs + 6000;
            for (int next = cursor; next < plan.Count && plan[next].TimeMs <= reserveThrough; next++)
            {
                var button = plan[next];
                if (button.Seat != input.Seat) continue;
                if (button.Action == 16493)
                {
                    bool inReach = earnsFive && CombatAttackTarget.FirstReachable(npc, encounter.DamageTargets, 3) is { } enemy &&
                        (encounter.TargetableFor(enemy) ?? double.PositiveInfinity) > (button.TimeMs - elapsedMs) / 1000d;
                    if (!CombatNinja90Rotation.CanPayForBunshinAfterSpender(model.Resource("NINKI"), inReach)) return null;
                    break;
                }
                if (button.Action == 2240) earnsFive = true;
            }
        }
        if (npc.Proxy?.ClassJob == 30 &&
            due.Any(prior => prior.Seat == input.Seat && prior.TimeMs < input.TimeMs && IsNinjutsuInput(prior.Action))) return null;
        // Retail records later mudras as 18805-7. The original job model accepts
        // Ten/Chi/Jin on the same buttons and validates the resulting sequence.
        if (npc.Proxy?.ClassJob == 30 && input.Action is >= 18805 and <= 18807)
        {
            if (model.Resource("TEN_CHI_JIN") != 0 || (model.Resource("MUDRA") == 0 && model.Resource("KASSATSU") == 0)) return null;
            if (npc is SimPlayer) playerMudra = input.Action;
            input = input with { Action = MudraButton(input.Action) };
        }
        return input;
    }

    private static Input? ResolveDanceStep(SimCharacter npc, CombatJobModelBridge model, Input input)
    {
        if (npc.Proxy?.ClassJob != 38 || input.Action is not (>= 15999 and <= 16002 or 16192 or 16196)) return input;
        // Use the current pull's steps. The recording supplies timing only.
        bool standard = model.Resource("STANDARD_STEP") > 0;
        bool technical = model.Resource("TECHNICAL_STEP") > 0;
        if (!standard && !technical) return null;
        uint steps = (uint)model.Resource(standard ? "STANDARD_DANCE" : "TECHNICAL_DANCE");
        return input.Action switch
        {
            16192 => standard && steps == 2 ? input : null,
            16196 => technical && steps == 4 ? input : null,
            _ when steps < (standard ? 2u : 4u) => input with { Action = 15999u + steps },
            _ => null
        };
    }
}
