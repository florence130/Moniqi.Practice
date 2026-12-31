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
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Scenarios.Tea.TeaArena;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea.P2BruteJustice;

internal sealed partial class BruteJustice
{
    // D1 and D2 keep their north/south circles. D3 and D4 flex only when
    // the two counters would otherwise be in the same group.
    private bool SwapRanged => counters is [4, 6] or [5, 7];
    private bool NorthCounter(int i) => i is 2 or 4 || i == (SwapRanged ? 7 : 6);
    private int FirstRanged => SwapRanged && Color(Seat(6)) >= 0 ? 7 : 6;

    private void PlanMissileRoute()
    {
        Move(55.6f, MissileBait);
        Move(59.65f, i => i switch { 6 => new(10.5f, 6.5f), 7 => new(13, 5), _ => null }, true);
        Move(61.65f, i => i == FirstRanged ? Enumeration(i) : null, true);
        Move(62.05f, i => i >= 6 && i != FirstRanged ? Enumeration(i) : null, true);
        Move(66.6f, i => i switch
        {
            0 => new(0, -12), 1 => new(0, 11.5f),
            6 or 7 => new(3, NorthCounter(i) ? -3.2f : 3.2f),
            _ => null
        }, true);
        Move(68.5f, i => i switch
        {
            1 => new(10.5f, 6.5f), 4 => new(0, -12),
            6 or 7 => new(0, NorthCounter(i) ? -3.2f : 3.2f),
            _ => null
        }, true);
        Move(70.1f, i => i switch
        {
            1 => new(13, 5), 4 => new(5, -9),
            6 or 7 => new(6, NorthCounter(i) ? -3.2f : 3.2f),
            _ => null
        }, true);
        Move(71, i => i is 1 or 5 ? new(7, 11) : null, true);
        Move(73.15f, i => i switch { 0 => JusticePull, 1 => new(2, 12), _ => null }, true);
    }

    private Vector2? LeaveFirstCompression(int i) => i switch
    {
        6 => new(-4, 3), 7 => new(6, 4), _ => MissileBait(i)
    };

    private Vector2? MissileBait(int i) => i switch
    {
        0 => new(-11, -8), 1 => new(-11, 8),
        6 => new(0, 18), 7 => new(16, 10),
        _ => Enumeration(i)
    };

    private Vector2? Enumeration(int i) => i switch
    {
        0 or 1 => null,
        2 => new(0, -3.2f), 3 => new(0, 3.2f),
        4 => new(0, -7.8f), 5 => new(0, 7.8f),
        _ => new(3, NorthCounter(i) ? -5.5f : 5.5f)
    };
}
