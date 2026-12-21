using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private bool TryPreparePartyRecovery(SimPartyNpc source, CombatJobModelBridge model,
        DragonsongFight fight, out DsrNpcSupportPlan? support)
    {
        support = null;
        var world = game.World;
        var now = world.Events.Elapsed;
        var risks = PartyRecovery.Forecast(world, transport!, Scenarios.Dragonsong.DragonsongFight.ForecastRaidwide);
        var transition = risks.Length == 0 && fight.NeedsTransitionRecovery(world);
        if (!transition && risks.Length == 0) return false;
        bool Covered(SimCharacter member) => modelPlans.Values.Any(p => p.Source != source && p.Healing &&
            activeModelPlans.Contains(p.Source) && p.Source.IsAlive() && p.Target == member &&
            PartyRecovery.Direct(p.Source.ClassJob).Contains(p.Action.ActionId));
        var patients = transition
            ? world.Party.ActiveMembers().Where(m => m.Health > 0 && m.Health < m.MaxHealth)
                .OrderBy(m => (double)m.Health / m.MaxHealth).Select(m => new PartyRecovery.Risk(m, float.PositiveInfinity, 0)).ToArray()
            : risks;
        if (patients.Length == 0) return false;
        if (patients.Length >= 2)
        {
            foreach (var id in PartyRecovery.Area(source.ClassJob, 90))
            {
                if (NpcModelActionMetadata(source, id) is not { EffectRange: > 0 } row ||
                    Vector3.Distance(source.Position, patients[0].Target.Position) > row.EffectRange ||
                    patients.Count(p => Vector3.Distance(source.Position, p.Target.Position) <= row.EffectRange) < 2 ||
                    model.Actions(id).FirstOrDefault(a => a.ActionId == id && PartyRecovery.Fits(a, source, now, patients[0].In)) is not { } action ||
                    !BuildModelPlan(source, source, model, action, true, out var area, observedGroupRecovery: true)) continue;
                support = ModelSupport(area!);
                return true;
            }
        }
        foreach (var patient in patients.OrderBy(p => Covered(p.Target)))
        {
            if (transition && Covered(patient.Target)) continue;
            foreach (var id in PartyRecovery.Direct(source.ClassJob))
            {
                if (NpcModelActionMetadata(source, id) is not { } row || !PartyRecovery.Reaches(source, patient.Target, row) ||
                    model.Actions(id).FirstOrDefault(a => a.ActionId == id && PartyRecovery.Fits(a, source, now, patient.In)) is not { } action ||
                    !BuildModelPlan(source, patient.Target, model, action, true, out var single, rescueDeficit: true)) continue;
                support = ModelSupport(single!);
                return true;
            }
            if (!transition && TryPrepareEmergencyBenediction(source, model, patient.Target, patient.In, out support)) return true;
        }
        return false;
    }
}
