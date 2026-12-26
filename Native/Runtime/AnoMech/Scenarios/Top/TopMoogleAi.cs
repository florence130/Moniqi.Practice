using System;
using System.Collections.Generic;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Core.Game.Party.PartyRole;

namespace AnoMech.Scenarios.Top;

internal static class TopMoogleAi
{
    private static readonly PartyRole[] Order =
    [
        RegenHealer, MainTank, OffTank, MeleeDpsA, MeleeDpsB, PhysRangedDps, CasterDps, ShieldHealer
    ];

    internal static IReadOnlyList<PartyRole> Priority { get; } = Array.AsReadOnly(Order);
    internal static int Rank(PartyRole role) => Array.IndexOf(Order, role);

    internal static void FaceMonitor(SimWorld world, PartyRole role, float facing, float duration)
    {
        if (world.Party.Get(role) is not { } member || !world.Party.IsBotDriven(member) ||
            !member.IsAlive() || member.MovementLocked || member.IsForcedMoving || member.ActorControl.Confused) return;
        if (member is SimPlayer player) player.PrepareAiFacing(facing, 0, duration);
        else member.SimulatedWalk?.AssignFacing(facing, world.Events.Elapsed, duration);
        member.TurnTo(facing);
    }

    internal static void Regroup(SimWorld world, float south) =>
        new AiManager(world).Move(0, () => AiMove.All(new(0, south)), _ => 4,
            jitter: .25f, arrivalTime: 4);
}
