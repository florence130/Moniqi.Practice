using System;
using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Core.Game.Party.PartyRole;

namespace AnoMech.Scenarios.Tea.P3AlexanderPrime;

internal static class TeaInceptionAi
{
    internal static void ScheduleSentence(SimWorld world, TeaP3AlexanderPrimeState state, float elapsed, Vector2 left,
        Action<PartyRole, Vector2> move)
    {
        foreach (var time in new[] { 78f, 78.7f, 79.3f })
            world.Events.Add(time - elapsed, () => CoverSentence(world, state, left, move));
    }

    private static void CoverSentence(SimWorld world, TeaP3AlexanderPrimeState state, Vector2 left,
        Action<PartyRole, Vector2> move)
    {
        var party = world.Party;
        if (party.Get(state.SharedSentence) is not { } holder || !holder.IsAlive() || party.IsBotDriven(holder) ||
            !holder.ShowsStatus(TeaConstants.StatusId.SharedSentence) ||
            party.Get(state.RestrainingOrderDps) is not { } partner || !partner.IsAlive()) return;
        var point = new Vector2(holder.Position.X, holder.Position.Z);
        if (Vector2.Dot(point, left) < 15 || point.Length() > 19 ||
            Vector2.Distance(point, new(partner.Position.X, partner.Position.Z)) < 31) return;
        foreach (var role in new[] { MainTank, OffTank })
            if (party.Get(role) is { } tank && tank.IsAlive() && party.IsBotDriven(tank) &&
                Vector2.Distance(point, new(tank.Position.X, tank.Position.Z)) > 1.5f)
                move(role, point);
    }
}
