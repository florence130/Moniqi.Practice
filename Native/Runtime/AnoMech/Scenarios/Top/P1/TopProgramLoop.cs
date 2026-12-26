using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Scenarios.Top.P1;

internal sealed class TopProgramLoop(SimWorld world, SimEnemy boss, TopP1State state) : IWorldEventListener
{
    private readonly float startedAt = world.Events.Elapsed;
    internal float Elapsed => world.Events.Elapsed - startedAt;
    private readonly SimEnemy?[] towerHelpers = new SimEnemy?[2];
    private readonly SimEnemy?[] blasterHelpers = new SimEnemy?[2];
    private readonly SimTower?[] towers = new SimTower?[8];
    private readonly SimEventObject?[] timers = new SimEventObject?[8];
    private readonly SimTether?[] tethers = new SimTether?[2];

    internal void Schedule()
    {
        world.Teaching.Explain(15.8f, 3, "循环程序", "四组依次踩塔和接线", role => $"循环程序，你是{state.Loop.Number(role)}号");
        world.Events.Add(11, () => boss.Cast(ActionId.ProgramLoopCast));
        world.Events.Add(15.74f, Assign);
        world.Events.Add(21, () => boss.Cast(ActionId.BlasterCast));
        world.Events.Add(state.Waves[0].CollectAt, AttachTethers);
        foreach (var wave in state.Waves)
        {
            var markAt = wave.Index == 0 ? wave.ShowAt : state.Waves[wave.Index - 1].BlasterAt + .05f;
            world.Events.Add(markAt, () => TopP1Ai.MarkWave(world, this, state.Loop.Pair(wave.TowerNumber),
                state.Loop.Pair(wave.TetherNumber)));
            world.Teaching.Explain(wave.ShowAt + 2.2f, 3, "循环程序", "按本轮序号行动",
                role => state.Loop.Number(role) == wave.TowerNumber ? "本轮踩塔" :
                    state.Loop.Number(role) == wave.TetherNumber ? "本轮接线，远离人群" : "让开塔和接线位");
            world.Events.Add(wave.ShowAt, () => Show(wave));
            world.Events.Add(wave.TowerAt, () => ResolveTowers(wave));
            world.Events.Add(wave.BlasterAt, () => ResolveTethers(wave));
        }
        world.Events.Add(state.Waves[^1].BlasterAt + .05f, () => world.Party.ClearOwnedMarks(this));
        world.Events.Add(state.Waves[^1].BlasterAt + 2, Retire);
    }

    private void Assign()
    {
        for (var i = 0; i < 2; i++)
        {
            towerHelpers[i] = TopRun.SpawnHelper(world);
            blasterHelpers[i] = TopRun.SpawnHelper(world);
        }
        foreach (var role in Enum.GetValues<PartyRole>())
        {
            if (world.Party.Get(role) is not { } seat || !seat.IsAlive()) continue;
            var ordinal = state.Loop.Number(role);
            var duration = 16f + (ordinal - 1) * 9f;
            seat.AddStatus(TopOrdinals.Status(ordinal), 9999);
            seat.AddStatus(StatusId.Looper, duration);
        }
    }

    private void Show(TopLoopWave wave)
    {
        for (var i = 0; i < 2; i++)
        {
            var slot = wave.Index * 2 + i;
            var point = (i == 0 ? wave.First : wave.Second).Position;
            var placement = new Placement(new Vector3(point.X, 0f, point.Y), 0f);
            towers[slot] = world.SpawnTower(new() { EObjId = EObjId.TowerSolo, Placement = placement },
                [0x08, 0x10], EObjId.TowerStateUnk, Geometry.TowerRadius, TopActions.CanSoakProgramLoop);
            timers[slot] = world.SpawnEventObject(new() { EObjId = EObjId.TowerTimer, Placement = placement, TimelineState = 2 });
        }
    }

    private void AttachTethers()
    {
        for (var i = 0; i < 2; i++)
        {
            // Two continuous lines. The initial holder is the only random assignment.
            var from = world.Party.Get(i == 0 ? state.InitialTethers.First : state.InitialTethers.Second);
            if (from != null && from.IsAlive())
                tethers[i] = world.Tether(End.Passable(from), boss, TetherId.PassableTether);
        }
    }

    private void ResolveTowers(TopLoopWave wave)
    {
        for (var i = 0; i < 2; i++)
        {
            var slot = wave.Index * 2 + i;
            if (towers[slot] is { IsAlive: true } tower && towerHelpers[i] is { } helper)
            {
                helper.SetPosition(tower.Position);
                helper.Cast(tower.Occupants == 1 ? TopActions.ProgramLoopTower : TopActions.StorageViolationObliteration);
            }
            else
                world.Fail("循环程序未能生成塔或判定对象。", freeze: true);
            towers[slot]?.Despawn();
            timers[slot]?.Despawn();
        }
    }

    private void ResolveTethers(TopLoopWave wave)
    {
        boss.Cast(wave.Index == 3 ? ActionId.BlasterLast : ActionId.BlasterRepeat);
        for (var i = 0; i < 2; i++)
        {
            var holder = tethers[i] is { IsActive: true } line ? line.A : null;
            if (wave.Index == 3) tethers[i]?.Despawn();
            if (holder != null && holder.IsAlive() && blasterHelpers[i] is { } helper)
                helper.Cast(TopActions.ProgramLoopBlaster, holder);
            else
                world.Fail("循环程序的冲击波连线丢失。", freeze: true);
        }
    }

    public void OnActionResolved(ActionResolved resolved)
    {
        if (resolved.Action.ActionId != ActionId.StorageViolationSolo || !towerHelpers.Contains(resolved.Caster)) return;
        foreach (var member in resolved.Hits)
            if (member is ISimPartyMember seat && !member.HasStatus(StatusId.Looper))
                member.RemoveStatus(TopOrdinals.Status(state.Loop.Number(seat.Role)));
    }

    public void OnStatusLost(StatusLost lost)
    {
        if (lost is { StatusId: StatusId.Looper, Reason: StatusLossReason.Expired, Holder: ISimPartyMember seat })
            world.Fail($"{seat.Role} 未及时踩塔解除循环程序。");
    }

    internal void Retire()
    {
        world.Party.ClearOwnedMarks(this);
        foreach (var tower in towers) tower?.Despawn();
        foreach (var timer in timers) timer?.Despawn();
        for (var i = 0; i < 2; i++)
        {
            tethers[i]?.Despawn();
            blasterHelpers[i]?.Despawn();
            towerHelpers[i]?.Despawn();
        }
    }
}
