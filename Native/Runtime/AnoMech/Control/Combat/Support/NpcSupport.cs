#nullable enable
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dragonsong;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private bool TryPrepareModelSupport(SimPartyNpc source, NpcCombatPreset preset, out PartySupportPlan? support)
    {
        support = null;
        if (source.ResurrectionActionLocked || source.ManualActionUntil > game.World.Events.Elapsed ||
            activeModelPlans.ContainsKey(source) || source.Proxy is not { MaxMana: 10000 } ||
            CombatJobCatalog.Find(source.ClassJob) == null || HoldingP3JumpFacing(source)) return false;

        var model = GetOrCreateNpcModel(source, preset);
        if (model == null || model.Faulted) return false;
        if (!IsP1Preparing) CatchUpNpcModel(source, model);
        if (model.Faulted) return false;

        var fight = Fight.Of(game.World);
        var level90 = model.BaseNumericProfile.Level == 90;
        var encounter = LocalEncounter90;
        if (encounter != null && encounter.Sync.SynchronizedLevel() != model.BaseNumericProfile.Level) return false;
        if ((encounter != null || level90 && fight != null) && !model.SourceCanAct) return false;
        if (fight?.OpeningPrecast == true) return false;
        if (IsP1Preparing) return TryPrepareP1Preparation(source, model, out support);
        if (encounter != null && TryPrepareEncounterSupport(source, model, out support)) return true;
        if (TryPrepareBurstMedicine(source, model)) return false;

        var timing = RoutineRecoveryTiming.BeforePlan;
        if (level90 && fight is { SourceOwnsActions: true } && CombatHealerJobs.Find(source.ClassJob) != null)
        {
            timing = fight.RoutineRecovery(game.World, source, model);
            if (TryPreparePartyRecovery(source, model, fight, out support, timing)) return true;
        }

        var input = new SupportInput(this, source, model);
        support = input.Prepare(PrepareEncounterPet(source, model)) ?? input.Prepare(PrepareEncounterReturn(source, model));
        if (support != null) return true;
        if (level90 && PrepareCasterDowntime(input) is { } downtime)
        {
            support = downtime;
            return true;
        }
        // A phase may reserve this input without preparing an action. Never let a
        // fallback consume the reserved resource or manufacture a successful cast.
        if (level90 && fight != null)
        {
            var decision = ScheduledSupport(input, preset, fight, timing);
            if (decision.Complete)
            {
                support = decision.Plan;
                return support != null;
            }
        }
        support = FriendlySupport(input) ?? DiscretionarySupport(input, preset, fight);
        return support != null;
    }

    private PartySupportPlan? PrepareCasterDowntime(SupportInput input)
    {
        var source = input.Source;
        if (source.ClassJob is not (25 or 42)) return null;
        var target = LocalEncounter90 is { } encounter ? encounter.PreferredTarget(source) : DragonsongPartyCombat.Target(input.World);
        if (target != null) return null;
        var model = input.Model;
        if (source.ClassJob == 25 && (LocalEncounter90 != null || model.DsrLeyLinesProfile != CombatDsrLeyLinesRules.Profile90))
        {
            var id = BlackMageRefill(model);
            return id == 0 ? null : input.Prepare(model.Actions(id).FirstOrDefault(a => a.ActionId == id && a.Ready));
        }
        if (!CombatCastMovement.CanWalkDuringCast(source) && source.MoveDestination != null) return null;
        return input.Prepare(CombatJobActionPolicy.PreparePictomancerCanvas(model, _ => false));
    }

    private static uint BlackMageRefill(CombatJobModelBridge model)
    {
        if (model.Resource("ASTRAL_FIRE") > 0) return 149;
        var ice = model.Resource("UMBRAL_ICE");
        if (ice <= 0 || !(CombatJobActionPolicy.GcdRemaining(model) <= .05)) return 0;
        return ice < 3 || model.Resource("UMBRAL_HEART") < 3 || model.Resource("MANA") < 10000 ||
            CombatJobActionPolicy.ResourceRemaining(model, "ENOCHIAN") is > 0 and < 9 ? 16506u : 0u;
    }

    private PartySupportPlan? FriendlySupport(SupportInput input)
    {
        var source = input.Source;
        var model = input.Model;
        if (SelectAutomaticFriendlyLinkAction(model.UnboundFriendlyLinkActions()) is { } link && input.Metadata(link.ActionId) is { } row &&
            SelectFriendlyLinkSupportRecipient(source, input.World.Party.AllMembers(), row) is { } recipient &&
            input.Prepare(link, recipient) is { } linked) return linked;
        if (source.ClassJob == 33)
        {
            if (AstrologianEyeHeal(source, model, input.Metadata) is { } heal &&
                input.Prepare(heal.Action, heal.Target) is { } eye) return eye;
            if (TrySelectAstrologianCard(source, model, input.Metadata, out var card, out var target)) return input.Prepare(card, target);
        }
        if (source.ClassJob != 38 || model.DancePartner != null) return null;
        var closed = model.Actions(16006).FirstOrDefault(a => a.Key == "CLOSED_POSITION" && a.Ready);
        var partner = SelectDancePartner(source, input.Metadata(16006));
        return partner == null ? null : input.Prepare(closed, partner);
    }
}
