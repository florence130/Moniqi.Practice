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

    private void RefreshSwiftRaise()
    {
        if (swiftRaise is { } held && (preparing || !held.Current(world) || !AutomaticPartyInput(held.Spell.Caster) ||
            !models.TryGetValue(held.Spell.Caster, out var model) || model != held.Spell.Model)) swiftRaise = null;
    }

    // Recorded raises and live healer decisions share the same party-wide admission check.
    private bool RaiseBusy() => playerRaise?.Spell.AwaitingApplication == true ||
        casting.Any(pair => pair.Value.Resurrection && !models[pair.Key].Faulted) ||
        world.Party.Players().Any(member => member.ResurrectionPending);

    private bool CurrentRaise(SimPartyNpc caster, SimCharacter target, string key) => target is not (SimPlayer or SimNetworkPuppet) ||
        playerRaise is { } raise && raise.Key == key && raise.Spell.Caster == caster && raise.Spell.Current(world, target);

    private void TryRaisePlayer(float now)
    {
        if (RaiseBusy()) return;
        if (swiftRaise is { Spell: var held })
        {
            TryHealer(held.Caster.Role, held.Target, false);
            return;
        }
        foreach (var target in PartyHealerRaise.Candidates(world))
        {
            var regen = Owner(PartyRole.RegenHealer);
            var shield = Owner(PartyRole.ShieldHealer);
            if (TryHealer(regen, target, false) || TryHealer(shield, target, false) ||
                TryHealer(regen, target, true) || TryHealer(shield, target, true)) return;
        }

        bool TryHealer(PartyRole seat, SimCharacter target, bool allowHardcast)
        {
            if (usedSeats.Contains(seat) || world.Party.Get(seat) is not SimPartyNpc { ClassJob: 24 or 28 } healer ||
                !world.Party.IsBotDriven(healer) || !AutomaticPartyInput(healer) || !healer.IsAlive() || healer.ActionsLocked ||
                healer.Casting.IsBusy || casting.ContainsKey(healer) || target is not ISimPartyMember member ||
                Model(healer) is not { Faulted: false } model) return false;
            AdvanceModel(healer, model, now);
            var id = PartyHealerRaise.RaiseId(healer);
            if (model.Faulted || Metadata(healer, id) is not { } row ||
                model.Actions(id).FirstOrDefault(a => a.Ready && a.Resurrection) is not { } raise ||
                PartyHealerRaise.Next(healer, target, model, raise, row.EffectiveRange, now, swiftRaise != null, allowHardcast) is not { } next)
                return false;
            var swift = next.ActionId == PartyHealerRaise.Swiftcast;
            var spell = swift ? PartyHealerRaise.Prepare(world, transport, healer, target, model, raise) : null;
            if (swift && spell == null) return false;
            var input = new FruPartyProfile.Input((int)((now - entered) * 1000), seat, next.ActionId,
                -(int)(swift ? seat : member.Role) - 1, 0);
            if (!TryInput(input, now)) return false;
            swiftRaise = spell?.Reserve(world);
            usedSeats.Add(seat);
            ObserveRecordedInput?.Invoke(input, model, true);
            return true;
        }
    }
}
