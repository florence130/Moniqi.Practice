using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.UserActions;

namespace AnoMech.Core.SimObjects;

// Coordinates here are arena-local. Only the input boundary uses client coordinates.
internal readonly record struct LimitBreakAim(SimEnemy? Enemy = null, Vector3? Ground = null, int? RequiredBars = null)
{
    internal int Level => RequiredBars ?? 3;
}

internal interface IEncounterLimitBreak
{
    bool OwnsLimitBreak { get; }
    LimitBreakAim? AssignedLimitBreak(SimCharacter actor);
    IReadOnlyList<SimEnemy> LimitBreakTargets(SimCharacter actor);
    uint LimitBreakDamage(uint action, SimEnemy target);
    float CasterLimitBreakDelay(uint action) => SimParty.CasterLimitBreakDelay;
    void LimitBreakReleased(ActionReleased release, int level);
}

public sealed partial class SimParty
{
    internal const float MeleeLimitBreakDelay = 2.23f;
    internal const float CasterLimitBreakDelay = 3.16f;
    internal const float CasterLimitBreakRange = 25f;

    internal IEncounterLimitBreak? LimitBreakEncounter =>
        world?.SimEvents.Listener is IEncounterLimitBreak { OwnsLimitBreak: true } encounter ? encounter : null;

    internal bool TryAssignedLimitBreak(SimCharacter user, LimitBreakAim aim)
    {
        if (LimitBreak.BotUsageDisabled || aim.Level is < 1 or > 3 || LimitBreak.FilledBars != aim.Level || pendingLimitBreak != null ||
            !IsBotDriven(user) || user is SimPartyNpc { AiEnabled: false } || user.Casting.IsBusy ||
            user.HasTravelToDestination || user.Proxy is not { } actor ||
            Player?.Proxy is { IsCasting: true } player && LimitBreakHandler.IsLimitBreak(player.CastActionId)) return false;
        return TryEncounterLimitBreak(user, LimitBreakHandler.ActionId(actor.ClassJob, aim.Level), aim, 0);
    }

    internal bool ReleaseEncounterLimitBreak(SimPlayer player, PlayerAction action)
    {
        if (world == null || action.SourceSequence == 0 || !ReferenceEquals(Player, player) ||
            LimitBreakEncounter is not { } encounter) return false;
        LimitBreakAim aim = default;
        if (LimitBreakHandler.IsCasterDamage(action.ActionId))
        {
            if (action.GroundPosition is not { } point) return false;
            aim = new(Ground: world.Coordinates.ToLocal(point));
        }
        else if (LimitBreakHandler.IsDamageLimitBreak(action.ActionId))
            aim = new(encounter.LimitBreakTargets(player).FirstOrDefault(e => e.GameObjectId.Id == action.TargetId));
        return TryEncounterLimitBreak(player, action.ActionId, aim, action.SourceSequence);
    }

    internal bool ReleasePeerTargetLimitBreak(SimCharacter actor, SimEnemy target, uint id, ushort sequence) =>
        world != null && !ReferenceEquals(Player, actor) && sequence != 0 &&
        LimitBreakHandler.IsDamageLimitBreak(id) && !LimitBreakHandler.IsCasterDamage(id) &&
        TryEncounterLimitBreak(actor, id, new(target), sequence);

    internal bool ReleasePeerGroundLimitBreak(SimCharacter actor, PlayerAction action) =>
        world != null && !ReferenceEquals(Player, actor) && action is { Step: PlayerActionStep.Resolved,
            SourceSequence: > 0, GroundPosition: { } point } && LimitBreakHandler.IsCasterDamage(action.ActionId) &&
        TryEncounterLimitBreak(actor, action.ActionId, new(Ground: world.Coordinates.ToLocal(point)), action.SourceSequence);

    private bool TryEncounterLimitBreak(SimCharacter user, uint id, LimitBreakAim aim, ushort sequence)
    {
        if (world is not { } arena || LimitBreakEncounter is not { } encounter ||
            user is not ISimPartyMember seat || Get(seat.Role) != user || user.ActionsLocked ||
            !LimitBreakHandler.CanUse(this, user, id) || !AllowsActionLevel(id) ||
            Natives.Data.Action(id) is not { ActionCategory: 9 } row ||
            ActionActorSnapshot.Capture(user) is not { } source) return false;
        var level = LimitBreak.FilledBars;
        var manual = sequence != 0;
        var context = arena.DamageContext;
        var melee = LimitBreakHandler.IsMeleeDamage(id);
        var caster = LimitBreakHandler.IsCasterDamage(id);
        var ranged = LimitBreakHandler.RangedDamage(id);
        var hostile = melee || ranged.Damage > 0;
        var target = aim.Enemy == null ? null : ActionActorSnapshot.Capture(aim.Enemy);
        var targetWindow = aim.Enemy?.TargetabilityRevision;
        bool ValidAim()
        {
            if (arena.DamageContext != context || LimitBreakEncounter != encounter || !source.IsCurrent) return false;
            if (caster) return aim.Ground is { } point && Vector3.Distance(point, user.Position) <= CasterLimitBreakRange;
            if (!hostile) return aim == default;
            return aim.Enemy is { } enemy && target is { IsCurrent: true } && enemy.TargetabilityRevision == targetWindow &&
                encounter.LimitBreakTargets(user).Contains(enemy) &&
                Vector3.Distance(user.Position, enemy.Position) <= (melee ? LimitBreakHandler.MeleeThreeRange : row.EffectRange)
                    + user.HitboxRadius + enemy.HitboxRadius;
        }
        if (!ValidAim()) return false;
        var pending = new PendingLimitBreak(user, level, user.Position, source, LimitBreak.CastRevision, source.Proxy.ClassJob);
        var releaseOffset = !manual && row.CastSeconds > 0 ? CastSpec.ActionEffectOffset : 0;
        var healer = LimitBreakHandler.IsHealerLimitBreak(id, out _);
        var action = new EnemyAction(id)
        {
            CaptureActorState = true,
            PlayerSourceSequence = sequence,
            CanRelease = () => ValidAim() && (manual || ReferenceEquals(pendingLimitBreak, pending) && ValidLimitBreak(pending)),
            OnNativeRelease = release =>
            {
                if (ReferenceEquals(pendingLimitBreak, pending)) pendingLimitBreak = null;
                LimitBreakHandler.Resolve(this, user, id);
                if (healer) LimitBreakHandler.ApplyFallbackLimitBreakEffect(arena, this, user, id, 0);
                encounter.LimitBreakReleased(release, level);
            },
        };
        if (hostile || caster)
        {
            action = action with
            {
                Cast = new() { AnimationLock = ranged.Lock > 0 ? ranged.Lock : 3.7f },
                CanReceiveDelayedHit = enemy => LimitBreakEncounter == encounter && encounter.LimitBreakTargets(user).Contains(enemy),
                Area = new() { AdjustTargets = (ctx, _) =>
                {
                    if (!ValidAim()) return [];
                    if (melee) return [aim.Enemy!];
                    var shape = new AoeQuery(id, ctx.Origin, casterHitboxRadius: caster ? 0 : user.HitboxRadius);
                    return encounter.LimitBreakTargets(user)
                        .Where(e => shape.SignedDistance(e.Position) <= e.HitboxRadius).Cast<SimCharacter>().ToArray();
                } },
                Effects = [new DamageLimitBreakHit(enemy => encounter.LimitBreakDamage(id, enemy))],
                Timing = new() { DamageDelay = releaseOffset + (ranged.Delay > 0 ? ranged.Delay :
                    caster ? encounter.CasterLimitBreakDelay(id) : MeleeLimitBreakDelay) }
            };
        }
        else
        {
            if (!TankLimitBreak.Actions.TryGetValue(id, out var effect) && !healer) return false;
            action = action with
            {
                Cast = new() { AnimationLock = healer ? 6 : 3.86f, ListSelf = true },
                Area = new() { AdjustTargets = (_, _) => AllMembers().Where(m => m.IsAlive() &&
                    Vector3.Distance(m.Position, user.Position) <= row.EffectRange + m.HitboxRadius).ToArray() },
                Effects = healer ? [] : [EnemyActionEffects.ApplyImpactStatus(effect.Status, effect.Duration)],
                Timing = new() { DamageDelay = releaseOffset + LimitBreakHandler.SupportImpactDelay(id) }
            };
        }
        CastTarget at = aim.Ground is { } location ? location : (SimCharacter?)aim.Enemy ?? user;
        if (manual)
        {
            if (!actionHandlers.TryGetValue(user, out var handler))
                actionHandlers[user] = handler = new EnemyActionHandler(user, user.Casting, arena);
            return handler.TryResolveAndReleaseNow(action, at, 0);
        }
        user.StopMoving();
        if (aim.Enemy != null) user.Face(aim.Enemy.Position);
        pendingLimitBreak = pending;
        LimitBreakHandler.StartCast(this, user, id);
        Act(user, action, at);
        return true;
    }
}
