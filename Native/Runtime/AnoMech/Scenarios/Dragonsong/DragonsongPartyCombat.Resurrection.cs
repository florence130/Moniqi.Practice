using System.Linq;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong;

public sealed partial class DragonsongPartyCombat
{
    private PartyHealerRaise? releasedRaise;
    private PartyHealerRaise.SwiftWindow? swiftRaise;

    private sealed record PlayerRaise(DragonsongFight Fight, int Generation, PartyHealerRaise Spell)
    {
        public bool Current(SimWorld world, SimCharacter target) => DragonsongFight.Of(world) == Fight &&
            Fight.PhaseGeneration == Generation && Spell.Current(world, target);
    }

    private bool TryRaisePlayer(SimWorld world, DragonsongFight fight, SimPartyNpc source, NpcCombatPreset preset)
    {
        if (!CombatJobModelBridge.SelectedDsrPhase(fight.Phase) || resolver is not ClientCombatRuntime runtime ||
            releasedRaise?.AwaitingApplication == true || pending.Values.Any(c => c.Raise != null) ||
            swiftRaise != null && swiftRaise.Spell.Caster != source) return false;
        foreach (var target in PartyHealerRaise.Candidates(world))
        {
            if (swiftRaise == null && Plugin.Multiplayer?.ReservedForDelegatedRaise(target) == true) continue;
            if (swiftRaise != null && swiftRaise.Spell.Target != target) continue;
            if (runtime.PrepareDragonsongRaise(world, source, preset, target, swiftRaise) is not { } prepared) continue;
            if (prepared.Plan.ActionId is PartyHealerRaise.Swiftcast or PartyHealerRaise.Vercure)
            {
                if (!Begin(world, source, source, preset, prepared.Plan, support: true)) return false;
                swiftRaise = prepared.Spell.Reserve(world, prepared.Plan.ActionId, prepared.Plan.CastSeconds);
                return true;
            }
            var raise = new PlayerRaise(fight, fight.PhaseGeneration, prepared.Spell);
            if (!Begin(world, source, target, preset, prepared.Plan, support: true, raise: raise)) continue;
            swiftRaise = null;
            return true;
        }
        return false;
    }
}
