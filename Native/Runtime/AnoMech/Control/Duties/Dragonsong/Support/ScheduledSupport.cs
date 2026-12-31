#nullable enable
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;
using AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private SupportDecision ScheduledSupport(SupportInput input, NpcCombatPreset preset, Fight fight, RoutineRecoveryTiming timing)
    {
        var source = input.Source;
        var model = input.Model;
        if (source.ClassJob is 24 or 28 && fight.SourceOwnsActions)
        {
            var raidwide = PrepareIncomingDamage(input, fight);
            if (raidwide.Complete) return raidwide;
            if (UsesP6SupportPlan(preset))
            {
                var twins = PrepareTwinRecovery(input, fight);
                if (twins.Complete) return twins;
            }
        }
        if (ResummonWhenSafe(input, fight) is { } summon) return SupportDecision.Selected(summon);
        if (source.ClassJob is 24 or 28 && PreparePhaseRecovery(input, fight) is { } phase) return SupportDecision.Selected(phase);
        if (fight.Phase == "P1" || UsesP1ReferenceHealer(source, model))
        {
            var opening = PrepareKnightSupport(input, fight, preset);
            if (opening.Complete) return opening;
        }
        if (UsesP6SupportPlan(preset) && TryPrepareP6HealerSupport(source, model, out var planned))
            return SupportDecision.Selected(planned!);
        if (source.ClassJob is 24 or 28 && fight is { SourceOwnsActions: true, Phase: not "P1" } &&
            RaidwideSupport.Scheduled(input, fight) is { } group) return SupportDecision.Selected(group);
        if (timing == RoutineRecoveryTiming.AfterPlan && TryPrepareInjuryRecovery(source, model, false, out var injury))
            return SupportDecision.Selected(injury!);
        return DragonsongUtility.HoldMeteorGcd(input, fight) ? SupportDecision.Wait : SupportDecision.Continue;
    }

    private SupportDecision PrepareIncomingDamage(SupportInput input, Fight fight)
    {
        var before = RaidwideSupport.BeforeRaidwide(input, fight);
        if (before.Complete) return before;
        if (fight is { Phase: "P7", HasFinalRaidPlan90: true, TrinityTankImpactAt: { } impact } &&
            impact - input.World.Events.Elapsed is > 0 and <= 6f and var until &&
            TryPrepareTrinityTankRecovery(input.Source, input.Model, until, out var trinity)) return SupportDecision.Selected(trinity!);
        if (fight.AkhMornRecoveryRemaining(input.World) is { } remaining &&
            PrepareAkhMornRecovery(input, remaining) is { } tower) return SupportDecision.Selected(tower);
        return SupportDecision.FromPlan(RaidwideSupport.ObservedRaidwide(input, fight));
    }

    private SupportDecision PrepareTwinRecovery(SupportInput input, Fight fight)
    {
        var source = input.Source;
        var model = input.Model;
        if (fight.P6InterludeRecovery(input.World) is { } interlude)
        {
            if (TryPrepareP6InterludeRecovery(source, model, interlude, out var heal)) return SupportDecision.Selected(heal!);
            // Only the final mitigation plan reserves the entire interlude.
            if (fight.AlternativeEndRecovery != null) return SupportDecision.Wait;
        }
        if (TryPreparePostPlumeTankRecovery(source, model, out var plan) || TryPrepareSharedOrbRecovery(source, model, out plan) ||
            TryPrepareAfahRecovery(source, model, out plan) || TryPrepareTouchdownRecovery(source, model, out plan) ||
            TryPrepareBreathAndDiveRecovery(source, model, out plan)) return SupportDecision.Selected(plan!);
        return SupportDecision.Continue;
    }

    private static PartySupportPlan? ResummonWhenSafe(SupportInput input, Fight fight)
    {
        static bool Critical(SimCharacter member) => member.MaxHealth > 0 && member.Health <= .3m * member.MaxHealth;
        if (input.World.Party.AllMembers().Any(member => !member.Dead && Critical(member)) ||
            fight.RescueRecipient is { IsCurrent: true } rescue && Critical(rescue.Actor)) return null;
        return input.Prepare(input.Model.MissingPersistentPetSpell());
    }

    private PartySupportPlan? PreparePhaseRecovery(SupportInput input, Fight fight)
    {
        if (fight is { Phase: "P4", SourceOwnsActions: true, SourceOwnsP1Support: true } &&
            fight.LogTime(input.World) is { } clock && PrepareMirageRecovery(input, fight, clock) is { } heal) return heal;
        var scenario = game.ActiveScenario is DragonsongRun run ? run.Current : game.ActiveScenario;
        var mightTank = fight.Phase == "P2" && scenario is DragonsongP2StrengthOfTheWardScenario thordan
            ? input.World.Party.Get(thordan.MightTank) : null;
        return PhaseRecovery.Select(input, fight, mightTank);
    }

    private SupportDecision PrepareKnightSupport(SupportInput input, Fight fight, NpcCombatPreset preset)
    {
        var source = input.Source;
        var model = input.Model;
        var reference = UsesP1ReferenceHealer(source, model);
        var time = fight.LogTime(input.World);
        if (reference && time is (>= 4f and < 18f) or (>= 29f and < 38f) or (>= 69f and < 125f) &&
            TryRecoverP1KnightTank(source, model, out var tank)) return SupportDecision.Selected(tank!);
        if (UsesP1SupportPlan(preset) && TryPrepareP1Support(source, model, out var plan)) return SupportDecision.Selected(plan!);
        if (!reference) return SupportDecision.Continue;
        if (source.ClassJob is 24 or 28 && time is { } clock &&
            input.Prepare(P1RecoveryBeforeImpact(source, model, input.Metadata, clock, source.MoveDestination != null)) is { } heal)
            return SupportDecision.Selected(heal);
        return SupportDecision.Wait;
    }
}
