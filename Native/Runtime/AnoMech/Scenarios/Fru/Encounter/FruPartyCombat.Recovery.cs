using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed partial class FruPartyCombat
{
    private void RecoverBeforeImpact(float now)
    {
        // Absolute Zero and Memory's End release a second actor's damage action.
        // Leave variable-size stacks and mechanic execution failures to their own rules.
        var risks = PartyRecovery.Forecast(world, transport, id => id switch
        {
            40170 => id, 40224 => 40333, 40300 => 40335, _ => 0
        });
        if (risks.Length == 0) return;
        foreach (var healer in world.Party.ActiveMembers().OfType<SimPartyNpc>())
        {
            if (CombatHealerJobs.Find(healer.ClassJob) == null || !healer.AiEnabled || !world.Party.IsBotDriven(healer) ||
                !AutomaticPartyInput(healer) || healer.ActionsLocked || !healer.IsAlive() || healer.Casting.IsBusy ||
                casting.ContainsKey(healer) || swiftRaise?.Spell.Caster == healer || world.Party.IsUsingLimitBreak(healer) ||
                Model(healer) is not { Faulted: false } model) continue;
            AdvanceModel(healer, model, now);
            if (model.Faulted || !model.SourceCanAct) continue;
            var patients = risks.Where(p => !casting.Any(c => c.Value.Target == p.Target &&
                PartyRecovery.Direct(c.Key.ClassJob).Contains(c.Value.Input.Action))).ToArray();
            if (patients.Length == 0) return;
            if (patients.Length >= 2 && PartyRecovery.Area(healer.ClassJob, 100).Any(id => Submit(id, patients[0], true))) return;
            foreach (var patient in patients)
            {
                if (PartyRecovery.Direct(healer.ClassJob).Any(id => Submit(id, patient, false))) break;
                if (healer.ClassJob == 24 && Submit(140, patient, false)) break;
            }

            bool Submit(uint id, PartyRecovery.Risk patient, bool group)
            {
                if (Metadata(healer, id) is not { } row ||
                    model.Actions(id).FirstOrDefault(a => a.ActionId == id && PartyRecovery.Fits(a, healer, now, patient.In)) is not { } action)
                    return false;
                var target = group ? healer : patient.Target;
                if (target is not ISimPartyMember member || !PartyRecovery.Reaches(healer, target, row)) return false;
                if (group && (Vector3.Distance(healer.Position, patient.Target.Position) > row.EffectRange ||
                    patients.Count(p => Vector3.Distance(healer.Position, p.Target.Position) <= row.EffectRange) < 2)) return false;
                var input = new FruPartyProfile.Input((int)((now - entered) * 1000), healer.Role, id, -(int)member.Role - 1, 0);
                if (!SubmitNpc(healer, target, model, row, action, input, null, now)) return false;
                usedSeats.Add(healer.Role);
                ObserveRecordedInput?.Invoke(input, model, true);
                return true;
            }
        }
    }
}
