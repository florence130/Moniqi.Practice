using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.SimObjects;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Scenarios.Tea.TeaArena;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea.P2BruteJustice;

internal sealed partial class BruteJustice
{
    // The damage radius and push distance are known. Arming, travel speed and the
    // failure deadline use the drill's timing until a failed retail pull is available.
    private const float DrainRadius = 6, DrainArmDelay = 2;
    private static readonly EnemyAction Drainage = TeaHits.Hit(TeaSkill.WaterDrain) with
    {
        Effects = [Damage(), Push(10, 30)],
        DeathExplanation = "靠近水龙卷，受到排水的伤害和击退。"
    };
    private SimEnemy? tornado, ice;
    private float drainReady;
    private int insideTornado;

    internal void PlaceTornado(Vector2 position)
    {
        if (tornado is { IsActive: true } prior)
        {
            prior.Cast(TeaHits.Hit(TeaSkill.Contamination, Severity.Lethal) with
            {
                DeathExplanation = "上一次压缩水留下的水龙卷未及时冻结或清除。"
            });
            RemoveTornado();
        }
        tornado = Spawn(BNpcBaseId.LiquidRage, BNpcNameId.LiquidRage, position);
        drainReady = Time + DrainArmDelay;
        insideTornado = 0;
    }

    private void MonitorTornado()
    {
        if (tornado is not { IsActive: true } column || Time < drainReady) return;
        var center = Flat(column);
        var inside = 0;
        for (int i = 0; i < 8; i++)
            if (Seat(i) is { } actor && Within(Flat(actor), center, DrainRadius)) inside |= 1 << i;
        // Moving back inside can trigger a second pulse. A single overlap cannot fire every frame.
        if ((inside & ~insideTornado) != 0) column.Cast(Drainage);
        insideTornado = inside;
    }

    internal void FreezeTornado(Vector2 impact)
    {
        if (tornado is not { IsActive: true } column || !Within(impact, Flat(column), FrozenRadius)) return;
        var point = Flat(column);
        RemoveTornado();
        ice = Spawn(BNpcBaseId.GelidGaol, BNpcNameId.GelidGaol, point);
    }

    private void RemoveTornado()
    {
        tornado?.Despawn();
        tornado = null;
    }

    private void ClearObstacles()
    {
        RemoveTornado();
        ice?.Despawn();
        ice = null;
    }
}
