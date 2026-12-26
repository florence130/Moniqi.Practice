using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

internal partial class CombatParty100
{
    protected virtual SimCharacter? Scholar => world.Party.AllMembers().FirstOrDefault(actor => actor.Proxy?.ClassJob == 28);
    protected virtual bool CombatEnded => false;
    private System.Func<bool>? fairyCombatEnded;
    protected virtual void OnMissingFairy(SimCharacter scholar, CombatJobModelBridge model, float now) { }

    protected ulong ExpectedStackHealth(SimCharacter actor, float snapshot) => effects.ExpectedStackHealth(actor, snapshot);
    internal static SimCharacter? FairyTarget(SimWorld world, Vector3 petPosition) => CombatLevel100Effects.FairyTarget(world, petPosition);

    private void TickScholarFairy(float now)
    {
        if (CombatEnded) return;
        var scripted = Scholar;
        foreach (var scholar in world.Party.ActiveMembers())
        {
            // Model refuses remote owners and non-local seats on guests.
            if (scholar.Proxy?.ClassJob != 28 || Model(scholar) is not { Faulted: false } model) continue;
            effects.TickScholarFairy(now, scholar, model,
                ReferenceEquals(scholar, scripted) && AutomaticPartyInput(scholar) ? OnMissingFairy : null,
                fairyCombatEnded ??= () => CombatEnded);
        }
    }
}
