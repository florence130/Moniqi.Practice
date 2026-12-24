using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat.ActionCombat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.ActionLab;

internal sealed record LabWarning(SimEnemy Enemy, ActionArea Area, string Name, float Start, float End)
{
    internal bool Showing(float now) => End > now && Enemy.IsAlive() && Enemy.IsCasting;
}

internal sealed class LabOpponent(SimEnemy enemy, bool ranged, float first)
{
    internal const uint Line = 6523, Fan = 2762, Fire = 855, Circle = 24413;
    internal const uint Dummy = 11744, Knight = 5801, Stone = 5800;
    internal static uint NameId(uint id) => id switch { Dummy => 541, Knight => 5009, Stone => 5008, _ => 0 };
    private static readonly uint[] ClosePattern = [Line, Fan, Fire, Circle];
    private static readonly uint[] FarPattern = [Fire, Line, Fire];
    private int beat;
    private float next = first;
    private bool chasing;
    private EnemyAction? attack;
    private Guid? snapshot;
    private ActionDefense? result;
    internal LabWarning? Warning { get; private set; }
    internal SimEnemy Actor => enemy;
    internal string Title => ranged ? "石像" : "骑士";

    internal static string? Validate(IGameData data)
    {
        foreach (uint id in new[] { Dummy, Knight, Stone })
            if (data.BNpcBase(id) is not { ModelChara: > 0 } || data.BNpcName(NameId(id)) == null)
                return $"缺少练习场目标数据 {id}，请检查客户端资源。";
        if (data.Action(Line) is not { CastType: CastType.Rectangle2, XAxisModifier: 4, EffectRange: 20, CastSeconds: > .3f } ||
            data.Action(Fan) is not { CastType: CastType.Cone2, EffectRange: 12, CastSeconds: > .3f } ||
            data.Action(Fire) is not { CastType: CastType.Circle, TargetArea: true, EffectRange: 5, CastSeconds: > .3f } ||
            data.Action(Circle) is not { CastType: CastType.Circle, EffectRange: 8, CastSeconds: > .3f })
            return "练习场招式范围与客户端数据不一致，请检查版本。";
        return null;
    }

    internal void Tick(ActionLabScenario run, SimPlayer player)
    {
        if (!enemy.IsAlive() || !enemy.Targetable || enemy.AnimationLock || enemy.ActionsLocked || enemy.IsForcedMoving) return;
        var distance = Vector3.Distance(player.Position, enemy.Position);
        if (run.Duration < next)
        {
            // PvP Bind (1345) has no LockMovement bit on the CN status row.
            bool pursue = !enemy.MovementLocked && enemy.FindStatus(1345) == null && !ranged && distance > enemy.HitboxRadius + 2.2f;
            if (pursue == chasing) return;
            chasing = pursue;
            if (pursue) enemy.Follow(player, 4.5f);
            else enemy.StopMoving();
            return;
        }
        enemy.StopMoving();
        chasing = false;
        var pattern = ranged ? FarPattern : ClosePattern;
        uint id = pattern[beat++ % pattern.Length];
        if (id == Circle && distance > 8 || id == Fan && distance > 12 + enemy.HitboxRadius ||
            id == Line && distance > 20 + enemy.HitboxRadius) id = Fire;
        var row = Natives.Data.Action(id)!;
        var facing = enemy.Placement().Face(player.Position);
        enemy.SetRotation(facing.Rotation);
        var origin = id == Fire ? new Placement(player.Position, facing.Rotation) : facing;
        float reach = row.EffectRange + (row.CastType.AddsCasterHitbox() ? enemy.HitboxRadius : 0);
        var area = new ActionArea(origin, row.CastType, reach, id == Fan ? MathF.PI / 4 : 0, row.XAxisModifier * .5f);
        // The lab deliberately accelerates the sheet's windup. The same bar
        // drives the native telegraph, the overlay and the defensive snapshot.
        float bar = (row.CastSeconds - CastSpec.ActionEffectOffset) * (ranged ? .70f : .58f);
        string name = id switch { Line => "直刺", Fan => "扇斩", Fire => "落焰", _ => "震地" };
        Warning = new(enemy, area, name, run.Now, run.Now + bar);
        snapshot = null;
        result = null;
        attack = new(id)
        {
            Cast = new() { CastSecondsOverride = bar },
            Area = new()
            {
                Size = id == Fan ? area.HalfAngle : null,
                AdjustTargets = (_, hits) =>
                {
                    if (!run.PartyEngaged || !player.IsAlive()) return [];
                    bool hit = hits.Contains(player);
                    result = run.Kit.Defend(run.Now, hit, !hit && area.Covers(run.Kit.StepOrigin));
                    return result == ActionDefense.Evaded ? [] : hits;
                }
            },
            Effects = [EnemyActionEffects.Damage()],
            Timing = new() { DamageDelay = .43f }
        };
        if (id == Fire) enemy.Cast(attack, origin.Position);
        else enemy.Cast(attack);
        next = run.Duration + bar + (ranged ? 2.3f : beat % 2 == 0 ? 1.8f : 1.15f);
    }

    internal void Resolve(ActionResolved e)
    {
        if (e.Caster == enemy && ReferenceEquals(attack, e.Action) && result.HasValue) snapshot = e.ExecutionId;
    }

    internal ActionDefense? Release(ActionReleased e)
    {
        if (e.Sequence == 0 || e.Caster != enemy || !ReferenceEquals(attack, e.Action) || snapshot != e.ExecutionId) return null;
        snapshot = null;
        return result;
    }

    internal void Stop()
    {
        Warning = null;
        snapshot = null;
        attack = null;
        if (!enemy.IsActive || enemy.PacketSpawnPending) return;
        enemy.CancelCast(CastCancelReason.Cancelled);
        enemy.StopMoving();
    }
}

internal sealed class LabNumbers(SimWorld world, PvpEffects effects) : IDutyNumbers
{
    public bool ConfirmsIncomingDamage => world.PrepareEnemyDamageAbsorption != null;
    public bool OwnsHealingStatusExpiry => true;
    public IncomingHit? Hit(EnemyAction action, SimCharacter caster)
    {
        int percent = action.ActionId switch
        {
            LabOpponent.Line => 21, LabOpponent.Fan => 18, LabOpponent.Fire => 16, LabOpponent.Circle => 23, _ => 0
        };
        if (percent == 0 || world.Party.Player is not { } player) return null;
        uint damage = (uint)((ulong)player.BaseMaxHealth * (uint)percent / 100);
        damage = effects.IncomingDamage(caster, damage);
        return new(damage, damage, damage, damage);
    }
}
