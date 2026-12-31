#nullable enable
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private bool TryPrepareRaidwideRecovery(SimPartyNpc source, CombatJobModelBridge model, SimCharacter[] patients,
        out PartySupportPlan? support, bool splitParty = false, float timeToImpact = float.PositiveInfinity, bool coverFirst = false)
    {
        var input = new SupportInput(this, source, model);
        support = patients.Length < 2 ? null : PrepareGroupHeal(input, patients, splitParty, timeToImpact, coverFirst);
        if (support != null) return true;
        foreach (var member in patients)
            if (TryPrepareDirectHealerRecovery(source, model, member, out support, timeToImpact)) return true;
        return false;
    }

    private PartySupportPlan? PrepareGroupHeal(SupportInput input, SimCharacter[] patients, bool split, float deadline, bool coverFirst)
    {
        var fight = Fight.Of(input.World);
        var reserveSoil = fight is { Phase: "P7", SourceOwnsActions: true, HasFinalRaidPlan90: true } && fight.SoilReserved(input.World);
        var untilFlare = reserveSoil ? fight!.UntilSecondGigaflare(input.World) : null;
        foreach (var id in DragonsongRecovery.ImpactGroupHeals(input.Source.ClassJob, split))
        {
            if (id == 3583 && (untilFlare is > -4f and <= 19f || input.Model.Resource("RECITATION") == 0 &&
                (reserveSoil || patients.All(m => m.Health > .3m * m.MaxHealth)) && HoldRecoveryFlow(input))) continue;
            if (id == 16534 && untilFlare is > 2.5f and <= 19f && input.Model.Resource("LILLIES") <= 2) continue;
            if (input.Metadata(id) is not { EffectRange: > 0 } area || ReadyHeal(input, id, deadline) is not { } heal) continue;
            var center = RecoveryTarget.GroupCenter(input.Source, patients, area, id == 131, split, coverFirst);
            if (center != null && input.Prepare(heal, center, observedGroup: split) is { } plan) return plan;
        }
        return null;
    }

    private bool HoldRecoveryFlow(SupportInput input) =>
        ReserveSecondGigaflareFlow(input.Source, input.Model) || HoldsFinalSoilStack(input.Source, input.Model);

    private static CombatJobModelAction? ReadyHeal(SupportInput input, uint id, float deadline) =>
        input.Model.Actions(id).FirstOrDefault(a => a.Ready && a.CastSeconds + .98f < deadline &&
            (a.CastSeconds == 0 || input.Source.MoveDestination == null));

    private bool TryPrepareEmergencyBenediction(SimPartyNpc source, CombatJobModelBridge model, SimCharacter target,
        float timeToImpact, out PartySupportPlan? support)
    {
        support = null;
        var input = new SupportInput(this, source, model);
        if (source.ClassJob != 24 || timeToImpact <= .62f || input.Metadata(140) is not { CanTargetParty: true } row ||
            !RecoveryTarget.InRange(source, target, row)) return false;
        support = input.Prepare(model.Actions(140).FirstOrDefault(a => a.Ready && a.AbsoluteHealing), target);
        return support != null;
    }

    private bool TryPrepareDirectHealerRecovery(SimPartyNpc source, CombatJobModelBridge model, SimCharacter recipient,
        out PartySupportPlan? support, float timeToImpact = float.PositiveInfinity)
    {
        support = null;
        var input = new SupportInput(this, source, model);
        foreach (var id in DragonsongRecovery.ImpactDirectHeals(source.ClassJob))
        {
            if (id == 189 && (Fight.Of(input.World) is { Phase: "P7", SourceOwnsActions: true, HasFinalRaidPlan90: true } p7 &&
                p7.SoilReserved(input.World) || recipient.Health > .3m * recipient.MaxHealth) && HoldRecoveryFlow(input)) continue;
            if (input.Metadata(id) is not { CanTargetParty: true } row || recipient is SimEnemy && !row.CanTargetAlly ||
                !RecoveryTarget.InRange(source, recipient, row)) continue;
            support = input.Prepare(ReadyHeal(input, id, timeToImpact), recipient);
            if (support != null) return true;
        }
        return false;
    }
}
