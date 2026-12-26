using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Map;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Scenarios.Top.P2PartySynergy;

// Relative to 31544/31545. The M and F references here are the current forms,
// after the actors have swapped during Party Synergy.
internal sealed class TopP2Limitless(SimWorld world, SimEnemy male, SimEnemy female, bool numerical)
{
    internal const float PassageAt = 9.9f;
    internal const float PassageLoopDelay = 1.43f;
    private const ushort PassageLoop = 554;
    internal const float FilterEnd = 5f;
    private const float ArrowAimAt = 10.42f;
    // Native omen delays are encoded in tenths. Round up past the 13.1s bait.
    internal const float ArrowOmenDelay = 2.7f;
    internal TopP2LimitlessState State { get; } = new(world.Rng);
    private readonly List<SimEnemy> actors = [];
    internal bool Owns(SimEnemy actor) => actors.Contains(actor);
    private SimEnemy? north, south, arrow, shield, meteor, opticalUnit;
    private readonly SimEnemy?[] emitters = new SimEnemy?[3];
    internal float PassageTime { get; private set; }
    internal bool PassageStarted { get; private set; }
    internal bool MemoryResolved { get; private set; }
    internal bool Enraged { get; private set; }

    internal void Schedule(AiManager? movement, Action clearFilters, Action onPassage, Action finishExercise)
    {
        PassageTime = world.Events.Elapsed + PassageAt;
        male.Cast(ActionId.LimitlessSynergyM);
        female.Cast(ActionId.LimitlessSynergyF);
        world.Events.Add(FilterEnd, clearFilters);
        world.Events.Add(8.09f, () => world.Map.AddEffect(0x00020001, 0x01));
        world.Events.Add(8.15f, () =>
        {
            Teleport(male, ActionId.Teleport7b42, Vector3.Zero);
            Teleport(female, ActionId.Teleport7b43, new Vector3(0, 0, -10));
        });
        world.Events.Add(PassageAt, () =>
        {
            PassageTime = world.Events.Elapsed;
            male.SetPosition(new Placement(Vector3.Zero, 0));
            female.SetPosition(new Placement(new Vector3(0, 0, -10), 0));
            PassageStarted = true;
            if (male.Health > male.HealthFloor)
            {
                CastOnSelf(male, ActionId.PassageOfArms);
                female.AddStatus(StatusId.Invincibility);
                world.Events.Add(PassageLoopDelay, () =>
                {
                    if (!male.IsActive || !male.Targetable || male.Health <= male.HealthFloor) return;
                    male.SetModelState(0x1F);
                    male.AddStatusParam(StatusId.PassageOfArms, PassageLoop)?.ShownAsFrom(male);
                });
            }
            if (numerical) female.Cast(TopActions.LaserShower);
            onPassage();
        });
        world.Events.Add(8.15f, Spawn);
        world.Events.Add(10f, () =>
        {
            foreach (var clone in new[] { north, south, arrow, shield, meteor }) Reveal(clone);
        });
        world.Events.Add(10.23f, Tethers);
        world.Events.Add(10.34f, () =>
        {
            CastOnSelf(north, ActionId.BladedanceF);
            CastOnSelf(south, ActionId.BladedanceM);
            shield?.Cast(ActionId.SyntheticShield);
            OmegaAttack.Shield.Reshape(shield);
        });
        world.Events.Add(ArrowAimAt, AimArrow);
        world.Events.Add(18.47f, () =>
        {
            Bladedance(State.NorthLine, emitters[0], ActionId.BladedanceSwingF);
            Bladedance(State.SouthLine, emitters[1], ActionId.BladedanceSwingM);
        });
        // Both 160-frame sword tracks outlive their damage. The reference
        // removes the swords 6.82s after the swing and the archer 11.85s after firing.
        world.Events.Add(25.34f, () => { north?.Despawn(); south?.Despawn(); });
        world.Events.Add(30.23f, () => arrow?.Despawn());
        world.Events.Add(24.28f, MarkMeteors);
        world.Events.Add(24.37f, () => meteor?.Cast(ActionId.OptimizedMeteor));
        world.Events.Add(24.46f, () => shield?.Cast(ActionId.BeyondDefense));
        world.Events.Add(29.54f, Charge);
        world.Events.Add(32.45f, Meteors);
        world.Events.Add(32.5f, () => world.Party.ClearOwnedMarks(this));
        world.Events.Add(32.67f, PilePitch);
        world.Events.Add(34.5f, () => { shield?.Despawn(); meteor?.Despawn(); });
        world.Events.Add(34.6f, () =>
        {
            north = Clone(true, new(new Vector3(-4, 0, -14), 0));
            south = Clone(false, new(new Vector3(4, 0, -14), 0));
            opticalUnit = Spawn(new(BNpcBaseId.OpticalUnit, BNpcNameId.OpticalUnit, Level,
                Targetable: false, EnemyList: EnemyListMode.Never, Visibility: SpawnVisibility.HiddenUntilShown,
                LayoutId: BNpcLayoutId.OpticalUnit, Placement: new(new Vector3(0, 0, -45), 0)));
        });
        world.Events.Add(36, () => { Reveal(north); Reveal(south); });
        world.Events.Add(36.29f, () => world.Map.AddEffect(0x00800040, 0x01));
        world.Events.Add(36.38f, () =>
        {
            CastOnSelf(north, ActionId.CosmoMemoryM);
            CastOnSelf(south, ActionId.CosmoMemoryF);
        });
        world.Events.Add(41.34f, () => world.Map.AddEffect(0x08000001, 0x01));
        world.Events.Add(41.43f, () => opticalUnit?.Cast(TopActions.CosmoMemoryP2));
        world.Events.Add(44.5f, () =>
        {
            Retire();
            if (!numerical) finishExercise();
        });
        if (movement != null) TopP2TwinsAi.Limitless(movement, State);
    }

    private static void Reveal(SimEnemy? clone) =>
        clone?.WhenSpawned(() => clone.PlayActionTimeline(ActionTimelineId.WarpEnd));

    private static void Teleport(SimEnemy actor, uint id, Vector3 destination) =>
        actor.Cast(new EnemyAction(id) { Cast = new() { ListSelf = true } },
            CastTarget.GroundMovement(actor, destination));

    // These windups have one self entry in the release packet. The
    // subsequent sword swings have no victims. Only the two helpers deal damage.
    private static void CastOnSelf(SimEnemy? clone, uint id) =>
        clone?.WhenSpawned(() => clone.Cast(new EnemyAction(id) { Cast = new() { ListSelf = true } }, clone));

    private SimEnemy? Spawn(EnemySpawnConfig config)
    {
        var actor = world.SpawnEnemy(config);
        if (actor == null) world.Fail("协作程序LB判定对象生成失败。", freeze: true);
        else actors.Add(actor);
        return actor;
    }

    private SimEnemy? Clone(bool isMale, Placement placement) =>
        Spawn(new(isMale ? BNpcBaseId.OmegaMClone : BNpcBaseId.OmegaFClone,
            isMale ? BNpcNameId.OmegaM : BNpcNameId.OmegaF, Level, Targetable: false,
            InitialModeAttributeFlags: OmegaAttack.SpawnAttributeFlags, EnemyList: EnemyListMode.Never,
            Visibility: SpawnVisibility.HiddenUntilShown,
            LayoutId: isMale ? BNpcLayoutId.OmegaMClone : BNpcLayoutId.OmegaFClone, Placement: placement));

    private void Spawn()
    {
        north = Clone(false, State.North);
        south = Clone(true, State.South);
        arrow = Clone(true, State.Sagittarius);
        shield = Clone(true, TopP2LimitlessState.Edge(State.Shield));
        meteor = Clone(false, TopP2LimitlessState.Edge(State.Shield.Flip()));
        for (var i = 0; i < emitters.Length; ++i)
            emitters[i] = Spawn(new(BNpcBaseId.OmegaHelper, BNpcNameId.OmegaBeetle, 1,
                EnemyList: EnemyListMode.Never, Visibility: SpawnVisibility.InvisibleHelper));
    }

    private void Tethers()
    {
        if (north == null || south == null) return;
        var a = world.Party.Get(State.InitialTethers[0]);
        var b = world.Party.Get(State.InitialTethers[1]);
        if (a == null || b == null || !a.IsAlive() || !b.IsAlive())
        {
            world.Fail("欧米茄刀光剑舞的连线对象缺失。");
            return;
        }
        State.NorthLine = world.Tether(north, End.Passable(a), TetherId.Bladedance);
        State.SouthLine = world.Tether(south, End.Passable(b), TetherId.Bladedance);
    }

    private void AimArrow()
    {
        if (arrow == null || world.Party.Find.RandomMember(world.Rng) is not { } target) return;
        var aim = arrow.Placement().Face(target.Position);
        State.Arrow = aim;
        arrow.SetRotation(aim.Rotation);
        arrow.Cast(TopActions.SagittariusArrow);
    }

    private void Bladedance(SimTether? line, SimEnemy? helper, uint swing)
    {
        if (line is not { IsActive: true, A: SimEnemy clone, B: { } holder } || !holder.IsAlive() || helper == null)
        {
            world.Fail("欧米茄刀光剑舞连线中断。");
            return;
        }
        line.Despawn();
        var aim = clone.Placement().Face(holder.Position);
        clone.SetRotation(aim.Rotation);
        helper.SetPosition(aim);
        helper.Cast(TopActions.BladedanceHit, holder);
        world.Events.Add(.05f, () => clone.Cast(swing));
    }

    private void MarkMeteors()
    {
        var index = 0;
        foreach (var role in State.Meteors.OrderBy(TopMoogleAi.Rank))
        {
            var sign = Sign.Attack1 + index++;
            if (world.Party.Get(role) is not { } member) continue;
            member.AttachLockonVfx(LockonId.OptimizedMeteor);
            world.Party.TryMarkUnassigned(sign, member, this);
        }
    }

    private void Charge()
    {
        if (shield == null || world.Party.Find.RandomClosestN(world.Rng, shield.Position, 2) is not { } target)
        {
            world.Fail("盾连击S没有可用目标。");
            return;
        }
        State.Charged = ((ISimPartyMember)target).Role;
        shield.Cast(TopActions.BeyondDefense, target);
        // The observed follow-up originates about five yalms short of the bait.
        var origin = shield.Placement().Face(target.Position);
        var distance = Vector3.Distance(shield.Position, target.Position);
        shield.MoveTo(origin.MoveForward(MathF.Max(0, distance - 5)).Position, 24, origin.Rotation);
    }

    private void Meteors()
    {
        for (var i = 0; i < State.Meteors.Count; i++)
        {
            var target = world.Party.Get(State.Meteors[i]);
            if (target == null || !target.IsAlive()) world.Fail("欧米茄陨石流星的目标缺失。");
            else emitters[i]?.Cast(TopActions.OptimizedMeteor, target);
        }
    }

    private void PilePitch()
    {
        if (shield != null && world.Party.Find.Closest(shield.Position) is { } target)
            shield.Cast(TopActions.PilePitch, target);
        else world.Fail("能量投射没有可用目标。");
    }

    internal void OnActionResolved(ActionResolved resolved)
    {
        if (resolved.Action.ActionId == ActionId.CosmoMemoryP2 && resolved.Caster is SimEnemy unit && Owns(unit))
            MemoryResolved = true;
        if (resolved.Action.ActionId == ActionId.LaserShower && resolved.Caster == female) Enraged = true;
    }

    internal void Retire()
    {
        world.Party.ClearOwnedMarks(this);
        State.NorthLine?.Despawn();
        State.SouthLine?.Despawn();
        foreach (var actor in actors) actor.Despawn();
        actors.Clear();
    }
}
