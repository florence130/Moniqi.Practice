using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed partial class FruPartyCombat
{
    private void RecoverAndRaise(float now)
    {
        // Absolute Zero and Memory's End release a second actor's damage action.
        // Leave variable-size stacks and mechanic execution failures to their own rules.
        var risks = PartyRecovery.Forecast(world, transport, id => id switch
        {
            40170 => id, 40224 => 40333, 40300 => 40335, _ => 0
        });
        var forecast = risks.Length != 0;
        var raiseFirst = !forecast && PartyRecovery.Priority >= 3 &&
            !world.Party.ActiveMembers().Any(PartyRecovery.Critical);
        if (raiseFirst) TryRaisePlayer(now);
        Recover(now, risks);
        if (!raiseFirst) TryRaisePlayer(now);
    }

    private void Recover(float now, PartyRecovery.Risk[] risks)
    {
        var forecast = risks.Length != 0;
        if (!forecast) risks = PartyRecovery.Injuries(world, PartyRecovery.Priority);
        if (risks.Length == 0) return;
        foreach (var healer in world.Party.ActiveMembers())
        {
            if (healer is not ISimPartyMember seat || usedSeats.Contains(seat.Role) ||
                healer.Proxy is not { ClassJob: var job } || CombatHealerJobs.Find(job) == null || !world.Party.IsBotDriven(healer) ||
                !AutomaticPartyInput(healer) || healer.ActionsLocked || !healer.IsAlive() || healer.Casting.IsBusy ||
                healer is SimPartyNpc bot && casting.ContainsKey(bot) || swiftRaise?.Spell.Caster == healer ||
                healer is SimPlayer local && (HasQueuedPlayerInput || delegatedRescue.Reserved(world, local)) ||
                world.Party.IsUsingLimitBreak(healer) ||
                Model(healer) is not { Faulted: false } model) continue;
            AdvanceModel(healer, model, now);
            if (model.Faulted || !model.SourceCanAct || model.AwaitingInputResponse) continue;
            var patients = risks.Where(p => !casting.Any(c => c.Value.Target == p.Target &&
                PartyRecovery.Direct(c.Key.ClassJob).Contains(c.Value.Input.Action))).ToArray();
            if (patients.Length == 0) return;
            if (patients.Length >= (forecast ? 2 : 3) && PartyRecovery.Area(job, 100).Any(id => Submit(id, patients[0], true))) return;
            foreach (var patient in patients)
            {
                if (PartyRecovery.Direct(job).Any(id => Submit(id, patient, false))) break;
                if (job == 24 && (forecast || PartyRecovery.Critical(patient.Target)) && Submit(140, patient, false)) break;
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
                var input = new FruPartyProfile.Input((int)((now - entered) * 1000), seat.Role, id, -(int)member.Role - 1, 0);
                if (healer is SimPlayer player)
                {
                    if (RequestPlayerInput?.Invoke(id, player, target, action.CastSeconds) != true) return false;
                    AcceptedPlayerRequests++;
                }
                else if (healer is not SimPartyNpc npc || !SubmitNpc(npc, target, model, row, action, input, null, now)) return false;
                usedSeats.Add(seat.Role);
                ObserveRecordedInput?.Invoke(input, model, true);
                return true;
            }
        }
    }
}
