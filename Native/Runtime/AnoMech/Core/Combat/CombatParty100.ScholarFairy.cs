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
    protected virtual void OnMissingFairy(SimCharacter scholar, CombatJobModelBridge model, float now) { }

    protected ulong ExpectedStackHealth(SimCharacter actor, float snapshot) => effects.ExpectedStackHealth(actor, snapshot);
    internal static SimCharacter? FairyTarget(SimWorld world, Vector3 petPosition) => CombatLevel100Effects.FairyTarget(world, petPosition);

    private void TickScholarFairy(float now)
    {
        if (effects.FairyScanDue(now) && !CombatEnded && Scholar is { Proxy.ClassJob: 28 } scholar && scholar.IsAlive() &&
            Model(scholar) is { Faulted: false } model)
            effects.TickScholarFairy(now, scholar, model, OnMissingFairy, () => CombatEnded);
    }
}
