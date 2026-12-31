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
    private const ushort Invulnerable = 775, DirectionalShield = 1125, DamageUp = 290;
    private Vector2 shieldFacing;

    private void ScheduleWhirlwind(float hit, bool empowered = false) => PairAt(hit - 4, () =>
    {
        chaser.Cast(empowered ? TeaHits.Enrage(TeaSkill.Whirlwind) with
        {
            DeathExplanation = "等离子盾未在限时内被击破，巡航驱逐者强化了疾风。"
        } : TeaHits.Hit(TeaSkill.Whirlwind));
    });

    internal void ScheduleShield()
    {
        PairAt(73.15f, ChaseTanks);
        At(76.8f, () => justice.Follow(null));
        PairAt(85.4f, () =>
        {
            chaser.Follow(null);
            var delta = Tank(chaser) is { } tank ? Flat(tank) - Flat(chaser) : Vector2.Zero;
            shieldFacing = delta.LengthSquared() > .01f ? Vector2.Normalize(delta) :
                new Vector2(MathF.Sin(chaser.Rotation), MathF.Cos(chaser.Rotation));
            chaser.Face(Xz(Flat(chaser) + shieldFacing));
            chaser.Cast((uint)TeaSkill.LimitCut);
        });
        PairAt(88, () =>
        {
            var point = Flat(chaser) + shieldFacing * 4;
            shield = Spawn(BNpcBaseId.PlasmaShield, BNpcNameId.PlasmaShield, point, true, rotation: Heading(Flat(chaser), point));
            shield?.AddStatus(DirectionalShield, 6.3f);
            chaser.AddStatus(Invulnerable, 6.3f);
        });
        PairAt(85.5f, () => justice.Cast((uint)TeaSkill.FlameCast));
        PairAt(89.4f, Flarethrower);
        At(94.3f, () =>
        {
            var empowered = shield != null && Numerical && !chaserDown;
            DropShield();
            if (empowered) chaser.AddStatus(DamageUp);
            ScheduleWhirlwind(101.5f, empowered);
        });
        PairAt(102, () => chaser.SetTarget(Tank(chaser)));
        PairAt(122.4f, () =>
        {
            chaser.Follow(null);
            chaser.Cast(TeaHits.Hit(TeaSkill.Wind, Severity.Lethal) with
            {
                Area = new() { AdjustTargets = (_, hits) => hits.Where(member => !Covered(member)).ToArray() },
                DeathExplanation = "没有利用冻结的水柱遮挡螺旋气流。"
            });
        });
        At(131, ClearObstacles);
    }

    private bool Covered(SimCharacter actor) => ice is { IsActive: true } && BehindCover(Flat(chaser), Flat(actor), Flat(ice), 3);

    private void DropShield()
    {
        shield?.Despawn();
        shield = null;
        if (chaser.HasStatus(Invulnerable)) chaser.RemoveStatus(Invulnerable);
    }

    private void Flarethrower()
    {
        var from = Flat(justice);
        if (Alive.MinBy(actor => Vector2.DistanceSquared(Flat(actor), from)) is not { } bait) return;
        var axis = Vector2.Normalize(Flat(bait) - from);
        var hit = TeaHits.Cone(TeaSkill.Flame, 90) with
        {
            Effects = [OnOnly(bait, Damage()), OnAllBut(bait, Damage(Severity.Lethal))]
        };
        Helper(from, rotation: Heading(from, Flat(bait)))?.Cast(hit);
        bool InCone(SimEnemy? obstacle) => obstacle is { IsActive: true } &&
            Vector2.Dot(Vector2.Normalize(Flat(obstacle) - from), axis) >= .7071f;
        if (InCone(ice)) ice!.Despawn();
        if (InCone(tornado)) RemoveTornado();
    }

    internal void ScheduleFinale()
    {
        PairAt(131.5f, ChaseTanks);
        Photon(140.7f, true);
        PairAt(144.7f, () =>
        {
            if (Tank(justice) is { } mt) justice.Cast(TeaHits.Stack(TeaSkill.Punch, 2), mt);
        });
        PairAt(151.9f, () =>
        {
            justice.Follow(null);
            justice.Cast(TeaActions.SuperJump);
        });
        PairAt(156, Jump);
        PairAt(158.3f, Ray);
        PairAt(165.5f, ChaseTanks);
        if (!Numerical)
        {
            At(185, Finish);
            return;
        }
        PairAt(179.6f, () => StartEnrage(justice));
        PairAt(EnrageAt - 8, () => StartEnrage(chaser));
    }

    private void Jump()
    {
        if (Alive.MaxBy(actor => Vector3.DistanceSquared(actor.Position, justice.Position)) is not { } bait) return;
        justice.Cast(TeaActions.SuperJumpLanding, bait);
        justice.SetPosition(bait.Position);
    }

    private void Ray()
    {
        if (Alive.MaxBy(actor => Vector3.DistanceSquared(actor.Position, justice.Position)) is not { } bait) return;
        var from = Flat(justice);
        var heading = Heading(from, Flat(bait));
        justice.Face(bait);
        justice.Cast(TeaActions.ApocalypticRay);
        for (var n = 0; n < 5; n++)
            PairAt(Time + n * 1.1f, () => Helper(from, rotation: heading)?.Cast(TeaActions.ApocalypticRayHit));
    }
}
