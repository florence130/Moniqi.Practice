using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed partial class FruPartyCombat
{
    private float nextEosRequest;
    protected override SimCharacter? Scholar => world.Party.Get(Owner(PartyRole.ShieldHealer));
    protected override bool CombatEnded => encounter.CombatPhase is EdenPhase.Clear or EdenPhase.Wipe or EdenPhase.StagePracticeComplete;
    protected override void OnMissingFairy(SimCharacter scholar, CombatJobModelBridge model, float now)
    {
        // Give the recorded P1 request one full GCD first. A cancelled cast must still
        // pay the normal MP, cast and GCD on retry. Direct entries skip that recording.
        if (encounter is FruEncounterScenario entry && entry.StartingPhase == phase &&
            now >= nextEosRequest && model.MissingPersistentPetSpell() is { ActionId: 17215 } &&
            (phase != EdenPhase.Fatebreaker || !preparing || now - entered >= 3.7f && scholar.ReadyForStationaryCast(now, 1.5f)) &&
            TryInput(new(0, Owner(PartyRole.ShieldHealer), 17215, -(int)Owner(PartyRole.ShieldHealer) - 1, 0), now))
            nextEosRequest = now + 2.5f;
    }
}
