#nullable enable
using System;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

internal sealed partial class CombatLevel100Effects
{
    private CombatScholarFairy? fairy;
    private CombatScholarFairy Fairy => fairy ??= new(world, transport, () => Active, report, observeSettlement,
        $"{LegacyLevel100Seed}.scholar.fairy.healing");

    internal ulong ExpectedStackHealth(SimCharacter actor, float snapshot) => Fairy.ExpectedStackHealth(actor, snapshot);
    internal bool FairyScanDue(float now) => Fairy.FairyScanDue(now);
    internal void TickScholarFairy(float now, SimCharacter scholar, CombatJobModelBridge model,
        Action<SimCharacter, CombatJobModelBridge, float>? onMissing = null, Func<bool>? ended = null) =>
        Fairy.TickScholarFairy(now, scholar, model, onMissing, ended);

    internal static SimCharacter? FairyTarget(SimWorld world, Vector3 petPosition) =>
        CombatScholarFairy.FairyTarget(world, petPosition);
}
