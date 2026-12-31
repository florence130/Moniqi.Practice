#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;

namespace AnoMech.Control;

public abstract partial class PartyCombatController
{
    private PartyHealerRaise? releasedRaise;
    private PartyHealerRaise.SwiftWindow? swiftRaise;

    private protected readonly record struct RaiseScope(object Owner, long Generation, DamageEventContext? Context, bool CanPrepare)
    {
        internal bool Matches(RaiseScope? other) => other is { } current && ReferenceEquals(Owner, current.Owner) &&
            Generation == current.Generation && Context == current.Context;
    }

    internal sealed record PlayerRaise(PartyHealerRaise Spell, Func<SimWorld, bool> SameEncounter)
    {
        internal bool Current(SimWorld world, SimCharacter target) => SameEncounter(world) && Spell.Current(world, target);
    }

    private bool HasPendingRaise()
    {
        foreach (var cast in pending.Values)
            if (cast.Raise != null) return true;
        return false;
    }

    private bool TryRaisePlayer(SimWorld world, SimPartyNpc source, NpcCombatPreset preset)
    {
        if (CurrentRaiseScope(world) is not { CanPrepare: true } scope || resolver is not ClientCombatRuntime runtime ||
            releasedRaise?.AwaitingApplication == true || HasPendingRaise() ||
            swiftRaise != null && swiftRaise.Spell.Caster != source) return false;
        foreach (var target in PartyHealerRaise.Candidates(world))
        {
            if (swiftRaise == null && Plugin.Multiplayer?.ReservedForDelegatedRaise(target) == true) continue;
            if (swiftRaise != null && swiftRaise.Spell.Target != target) continue;
            if (runtime.PreparePartyRaise90(world, source, preset, target, swiftRaise) is not { } prepared) continue;
            if (prepared.Plan.ActionId is PartyHealerRaise.Swiftcast or PartyHealerRaise.Vercure)
            {
                if (!Begin(world, source, source, preset, prepared.Plan, support: true)) return false;
                swiftRaise = prepared.Spell.Reserve(world, prepared.Plan.ActionId, prepared.Plan.CastSeconds);
                return true;
            }
            var raise = new PlayerRaise(prepared.Spell, live => scope.Matches(CurrentRaiseScope(live)));
            if (!Begin(world, source, target, preset, prepared.Plan, support: true, raise: raise)) continue;
            swiftRaise = null;
            return true;
        }
        return false;
    }
}
