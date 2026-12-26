using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed partial class FruPartyCombat
{
    private readonly CombatInputDecisionClock raiseClock = new();
    private (string Key, PartyHealerRaise Spell)? playerRaise;
    private PartyHealerRaise.SwiftWindow? swiftRaise;
    private readonly PartyHealerRaise.PlayerRescue delegatedRescue = new();

    private void RefreshSwiftRaise()
    {
        if (swiftRaise is { } held && (preparing || !held.Current(world) || !AutomaticPartyInput(held.Spell.Caster) ||
            !models.TryGetValue(held.Spell.Caster, out var model) || model != held.Spell.Model)) swiftRaise = null;
    }

    // Recorded raises and live healer decisions share the same party-wide admission check.
    private bool RaiseBusy() => playerRaise?.Spell.AwaitingApplication == true ||
        casting.Any(pair => pair.Value.Resurrection && !models[pair.Key].Faulted);

    private bool CurrentRaise(SimPartyNpc caster, SimCharacter target, string key) =>
        playerRaise is { } raise && raise.Key == key && raise.Spell.Caster == caster && raise.Spell.Current(world, target);

    private void TryRaisePlayer(float now)
    {
        if (RaiseBusy()) return;
        if (swiftRaise is { Spell: var held })
        {
            TryHealer(held.Caster.Role, held.Target, false);
            return;
        }
        if (world.Party.Player is { } local && AutomaticPartyInput(local) && !usedSeats.Contains(local.Role) &&
            !HasQueuedPlayerInput && PartyHealerRaise.RaiseId(local.Proxy?.ClassJob ?? 0) != 0 &&
            world.Party.AllMembers().Any(m => m.Dead) && Model(local) is { Faulted: false } owned)
        {
            AdvanceModel(local, owned, now);
            if (delegatedRescue.Select(world, local, owned, id => Metadata(local, id)) is { } choice &&
                RequestPlayerInput?.Invoke(choice.Action.ActionId, local, choice.Target, choice.Action.CastSeconds) == true)
            {
                delegatedRescue.Submitted(world, local, choice.Action, choice.Target);
                AcceptedPlayerRequests++;
                usedSeats.Add(local.Role);
                return;
            }
        }
        foreach (var target in PartyHealerRaise.Candidates(world))
        {
            if (Plugin.Multiplayer?.ReservedForDelegatedRaise(target) == true) continue;
            var rescuers = world.Party.ActiveMembers().OfType<SimPartyNpc>()
                .Where(caster => PartyHealerRaise.RaiseId(caster) != 0)
                .OrderBy(caster => CombatHealerJobs.Find(caster.ClassJob) != null ? 0 : 1).ToArray();
            foreach (var hardcast in new[] { false, true })
                foreach (var caster in rescuers)
                    if (TryHealer(caster.Role, target, hardcast)) return;
        }

        bool TryHealer(PartyRole seat, SimCharacter target, bool allowHardcast)
        {
            if (usedSeats.Contains(seat) || world.Party.Get(seat) is not SimPartyNpc healer ||
                !world.Party.IsBotDriven(healer) || !AutomaticPartyInput(healer) || !healer.IsAlive() || healer.ActionsLocked ||
                healer.Casting.IsBusy || world.Party.IsUsingLimitBreak(healer) || casting.ContainsKey(healer) || target is not ISimPartyMember member ||
                Model(healer) is not { Faulted: false } model) return false;
            AdvanceModel(healer, model, now);
            var id = PartyHealerRaise.RaiseId(healer);
            if (model.Faulted || Metadata(healer, id) is not { } row ||
                model.Actions(id).FirstOrDefault(a => a.Ready && a.Resurrection) is not { } raise ||
                PartyHealerRaise.Next(healer, target, model, raise, row.EffectiveRange, now, swiftRaise != null, allowHardcast) is not { } next)
                return false;
            var primer = !next.Resurrection;
            var spell = primer ? PartyHealerRaise.Prepare(world, transport, healer, target, model, raise) : null;
            if (primer && spell == null) return false;
            var input = new FruPartyProfile.Input((int)((now - entered) * 1000), seat, next.ActionId,
                -(int)(primer ? seat : member.Role) - 1, 0);
            // A live SMN rescue is not a recorded RDM button. Use the alternate
            // rotation's normal submission path, retaining corpse and cast checks.
            if (UsesAlternateRotation(healer))
            {
                if (Metadata(healer, next.ActionId) is not { } metadata ||
                    !SubmitNpc(healer, primer ? healer : target, model, metadata, next, input, null, now)) return false;
            }
            else if (!TryInput(input, now)) return false;
            swiftRaise = spell?.Reserve(world, next.ActionId, next.CastSeconds);
            usedSeats.Add(seat);
            ObserveRecordedInput?.Invoke(input, model, true);
            return true;
        }
    }
}
