using System;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Scenarios.Top;

// The timestamps in the pinned pull are releases, relative to each local
// opening. A swing uses the current holder and cannot interrupt a cast.
internal static class TopAutoAttacks
{
    private static EnemyAction Swing(uint actionId, bool faceTarget = false) => new(actionId)
    {
        Cast = new() { AnimationLock = .1f, FaceTarget = faceTarget },
        Timing = new() { DamageDelay = actionId == ActionId.BeetleAuto ? .536f : .804f },
        Effects = [EnemyActionEffects.Damage()]
    };

    internal static void Schedule(SimWorld world, Func<SimEnemy?> actor, uint actionId, params float[] times)
    {
        if (world.Numbers is not TopEncounterNumbers numbers) return;
        var swing = Swing(actionId);
        foreach (var at in times)
        {
            var impact = world.Events.Elapsed + at + swing.Timing.DamageDelay;
            TopEncounterNumbers.PendingSwing? pending = null;
            world.Events.Add(MathF.Max(0, at - 3), () =>
            {
                if (actor() is { IsActive: true } enemy)
                    pending = numbers.TrackSwing(enemy, actionId, impact);
            });
            world.Events.Add(at, () =>
            {
                if (!numbers.ConfirmsIncomingDamage ||
                    actor() is not { Targetable: true, IsCasting: false, AnimationLock: false } enemy ||
                    !enemy.IsAlive() || enemy.PacketSpawnPending || enemy.Health <= enemy.HealthFloor ||
                    world.SimEvents.Listener is not IPartyEnmitySource enmity ||
                    enmity.EnmityHolder(enemy) is not { } holder || !holder.IsAlive())
                {
                    if (pending != null) numbers.ForgetSwing(pending);
                    return;
                }
                if (pending != null) pending.ReleasedOn = holder;
                enemy.SetTarget(holder, follow: false);
                enemy.Cast(swing, holder);
            });
            world.Events.Add(at + swing.Timing.DamageDelay, () =>
            {
                if (pending != null) numbers.ForgetSwing(pending);
            });
        }
    }

    // Omega's nine swings already have a presentation timeline. Keep one
    // release per swing, including in the separate mechanics-only scenario.
    internal static readonly EnemyAction OmegaSwing = Swing(ActionId.Unknown7c02, faceTarget: true);
}
