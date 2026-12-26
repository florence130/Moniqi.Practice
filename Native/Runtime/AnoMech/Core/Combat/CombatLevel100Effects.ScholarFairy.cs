#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

internal sealed partial class CombatLevel100Effects
{
    private readonly Dictionary<CombatActorToken, CombatScholarFairy> fairies = [];

    internal ulong ExpectedStackHealth(SimCharacter actor, float snapshot)
    {
        ulong health = actor.Health;
        foreach (var fairy in fairies.Values) health += fairy.PendingHealing(actor, snapshot);
        return Math.Min((ulong)actor.MaxHealth, health) + actor.ConfirmedShieldHp;
    }

    internal void TickScholarFairy(float now, SimCharacter scholar, CombatJobModelBridge model,
        Action<SimCharacter, CombatJobModelBridge, float>? onMissing = null, Func<bool>? ended = null)
    {
        if (!fairies.TryGetValue(model.SourceActor, out var fairy))
        {
            var stream = $"{LegacyLevel100Seed}.scholar.fairy.healing";
            if (fairies.Count > 0 && scholar is ISimPartyMember seat) stream += $".{seat.Role}";
            fairies.Add(model.SourceActor, fairy = new(world, transport, () => Active, report, observeSettlement, stream));
        }
        fairy.TickScholarFairy(now, scholar, model, onMissing, ended);
    }

    internal static SimCharacter? FairyTarget(SimWorld world, Vector3 petPosition) =>
        CombatScholarFairy.FairyTarget(world, petPosition);
}
