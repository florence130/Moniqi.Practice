using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrNpcActions
{
    private readonly Dictionary<int, float> interruptReadyAt = new();
    private float lastElapsed;

    internal bool TryInterrupt(Rules.DsrEncounter encounter, SimWorld world)
    {
        var now = world.Events.Elapsed;
        if (now < lastElapsed) interruptReadyAt.Clear();
        lastElapsed = now;
        if (encounter.CurrentCast("SerAdelphel") is not { Interruptible: true } || encounter.Paused) return false;
        var knight = world.Children.OfType<SimEnemy>().FirstOrDefault(actor => actor.IsActive && actor.SpawnConfig.BNpcBaseId == 0x3139);
        if (knight == null) return false;
        for (var slot = 0; slot < 2; slot++)
        {
            if (world.Party.Get(slot) is not SimPartyNpc { AiEnabled: true } bot || bot.Dead || bot.ActionsLocked ||
                bot.ClassJob is not (19 or 21 or 32 or 37) || interruptReadyAt.GetValueOrDefault(slot) > now ||
                Vector3.Distance(bot.Position, knight.Position) > knight.HitboxRadius) continue;
            interruptReadyAt[slot] = now + 30;
            world.Party.Act(bot, new EnemyAction(7538)
            {
                Cast = new() { CastSecondsOverride = 0 },
                Effects = [new InterruptEffect(encounter, slot, knight)]
            }, knight);
            return true;
        }
        return false;
    }

    private sealed class InterruptEffect(Rules.DsrEncounter encounter, int slot, SimEnemy target) : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
        {
            if (ctx.Target != target || encounter.CurrentCast("SerAdelphel") is not { Interruptible: true }) return;
            ctx.MarkHit(target);
            encounter.Interrupt(slot);
            target.CancelCast(CastCancelReason.Interrupted);
        }
    }
}
