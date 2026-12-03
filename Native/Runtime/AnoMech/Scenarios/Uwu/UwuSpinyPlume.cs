using System;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Scenarios.Uwu.UwuConstants;

namespace AnoMech.Scenarios.Uwu;

internal sealed class UwuSpinyPlume : IDisposable
{
    private static readonly EnemyAction Cyclone = new(11077)
    {
        Effects = [Damage()],
        Timing = new() { DamageDelay = .49f },
    };
    private readonly SimWorld world;
    private readonly SimEnemy garuda, plume;
    private readonly UwuGarudaThermal thermal = new();
    private readonly AiManager? moves;
    private readonly float firstCycloneReady;
    private SimCharacter? holder;
    private SimTether? tether;
    private bool timedOut;

    private readonly UwuPlumeParty? party;
    public void Dispose() => party?.Dispose();

    internal UwuSpinyPlume(SimWorld world, SimEnemy garuda, bool ai, UwuSatinPlumes? satins)
    {
        this.world = world;
        this.garuda = garuda;
        firstCycloneReady = world.Events.Elapsed + 7.2f;
        moves = ai ? new(world) : null;
        plume = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.SpinyPlume, BNpcNameId.SpinyPlume,
            Level: 70, Placement: new(new(-10, 0, 0), 0), Targetable: true, MaxHealth: 71878))
            ?? throw new InvalidOperationException("Unable to spawn Spiny Plume");
        if (satins != null) party = new(world, plume, garuda, satins.Birds);
        thermal.BindPlume(world, garuda, plume);
        if (party != null) thermal.ScheduleOpening(ai);
    }

    internal void OnActionResolved(ActionResolved action) => thermal.OnActionResolved(action);

    internal void OnPlayerAction(PlayerAction action)
    {
        if (action is { Step: PlayerActionStep.Resolved, ActionType: ActionType.Action, ActionId: 7533 } &&
            action.TargetId == plume.GameObjectId.Id && world.Party.Player is { } player &&
            player.Proxy?.ClassJob is 19 or 21 or 32 or 37) Engage(player);
    }

    internal void OnDamageApplied(DamageApplied hit)
    {
        if (hit.Target.Actor != plume || hit.ActualDelta == 0 || hit.Source?.Actor is not ISimPartyMember) return;
        if (hit.HealthAfter > 0) { Engage(hit.Source.Actor); return; }
        tether?.Despawn();
        var center = new Vector2(plume.Position.X, plume.Position.Z);
        var escape = center.LengthSquared() > 1 ? center - Vector2.Normalize(center) * 10f : new Vector2(-10, -3);
        moves?.Move(0, () => AiMove.All(escape), jitter: 0);
        world.Events.Add(8f, () =>
        {
            if (!plume.Dead) world.Fail("刺羽的大气爆发未释放。");
        });
    }

    private void Engage(SimCharacter source)
    {
        if (holder != null || !source.IsAlive() || !plume.Targetable || !plume.IsAlive()) return;
        holder = source;
        tether = world.Tether(plume, source, 17);
        plume.Follow(source);
        world.Events.Add(MathF.Max(5.8f, firstCycloneReady - world.Events.Elapsed), CastCyclone);
    }

    private void CastCyclone()
    {
        if (holder == null || !holder.IsAlive() || !plume.IsAlive() || plume.Health == 0) return;
        plume.Cast(Cyclone, holder);
        world.Events.Add(9.15f, CastCyclone);
    }

    internal void OnActionReleased(ActionReleased action)
    {
        if (action.Caster == plume && action.Action == Cyclone && holder != null &&
            ActionActorSnapshot.Capture(holder) is { } hit)
        {
            world.Events.Add(Cyclone.Timing.DamageDelay, () =>
            {
                if (hit.IsCurrent) hit.Actor.AddStatus(StatusId.ThermalLow, 0, 1, false, default,
                    broadcastAddEvent: true, hidden: false, appliedBy: (Cyclone, plume))?.ShownAsFrom(plume);
            });
        }
        thermal.OnActionReleased(action);
        if (action.Caster != plume || action.Action.ActionId != 11078) return;
        var center = new Vector2(plume.Position.X, plume.Position.Z);
        if (holder is ISimPartyMember member)
            moves?.Move(MathF.Max(1f, 44.5f - world.Events.Elapsed), () => AiMove.Single(member.Role, center), jitter: 0);
        world.Events.Add(29f, () =>
        {
            thermal.CloseField();
            if (!garuda.HasStatus(StatusId.AetheriallyCharged) && !garuda.HasStatus(StatusId.Woken)) world.Fail("刺羽未能给迦楼罗提供第一次双层充能。");
        });
    }

    internal void Tick(float delta, float elapsed)
    {
        if (!timedOut && elapsed >= 74.1f && (holder != null || party != null) && plume.IsAlive() && plume.Health > 0)
        {
            timedOut = true;
            world.Fail("刺羽未在本次开场练习中被击倒。", freeze: true);
        }
        if (!timedOut) party?.Tick(holder);
        thermal.Tick(delta, elapsed);
    }
}
