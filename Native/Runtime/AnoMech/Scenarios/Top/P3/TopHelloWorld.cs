using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Top.TopConstants;
using static AnoMech.Scenarios.Top.P3.TopHelloWorldState;

namespace AnoMech.Scenarios.Top.P3;

internal sealed class TopHelloWorld(SimWorld world, SimEnemy boss) : IWorldEventListener
{
    private readonly float startedAt = world.Events.Elapsed;
    internal float Elapsed => world.Events.Elapsed - startedAt;
    private readonly TopHelloWorldAi strategy = new();
    private AiManager? movement;
    // The handoff has no collision radius in the action sheet. Keep this
    // provisional distance separate from the 5y and 20y explosion radii.
    internal const float ContactDistance = 1.5f;
    internal TopHelloWorldState State { get; } = new(world.Rng);
    private readonly List<SimEnemy> actors = [];
    private readonly Dictionary<SimCharacter, SimEnemy> bugs = [];
    private readonly Dictionary<(SimCharacter, ushort), float> blastAt = [];
    private readonly Dictionary<SimCharacter, SimEnemy> patches = [];
    private readonly List<SimTether> lines = [];
    private readonly List<SimEnemy> towers = [];
    private readonly List<(SimCharacter Member, bool Underflow, bool Performance)> contacts = new(8);
    private bool contagious, failed;

    internal float NextImmediateMoveIn(SimCharacter member)
    {
        if (movement == null) return float.MaxValue;
        var next = movement.NextImmediateMoveIn(member);
        // A cast must fit before this member's own explosion, which depends
        // on when they actually received the rot in the previous round.
        var rot = member.FindStatus(StatusId.CriticalUnderflow) ?? member.FindStatus(StatusId.CriticalPerformance);
        return rot != null && member is ISimPartyMember seat &&
            TopHelloWorldAi.ReturnsToCenter(State, seat.Role, Elapsed - Application + rot.RemainingTime)
            ? Math.Min(next, rot.RemainingTime) : next;
    }

    internal void Schedule(bool moveParty)
    {
        if (moveParty) movement = new(world);
        world.Teaching.Explain(FirstCast, 3, "你好，世界", "全队伤害", _ => "你好世界，准备减伤");
        world.Teaching.Explain(Application + CriticalErrorAt, 4, "严重错误", "全队伤害", _ => "场中集合，准备减伤");
        world.Events.Add(FirstCast, () =>
        {
            boss.Cast(TopActions.HelloWorld);
            foreach (var member in world.Party.AllMembers())
            {
                if (Helper() is { } bug) bugs.Add(member, bug);
                if (Helper() is { } patch) patches.Add(member, patch);
            }
            for (var i = 0; i < 4; ++i)
                if (Helper() is { } tower) towers.Add(tower);
        });
        world.Events.Add(Application, () =>
        {
            ApplyOpening();
            world.Events.Add(3, ConvertSmells);
            for (var i = 0; i < 4; ++i)
            {
                var round = i;
                world.Events.Add(i == 0 ? 3 : 24 + 21 * (i - 1), () => StartLines(round, true));
                world.Events.Add(LinesAt(i), () => StartLines(round, false));
                world.Events.Add(FirstTowers + Interval * i, () => StartTowers(round));
            }
            world.Events.Add(CriticalErrorAt, () => boss.Cast(TopActions.CriticalError));
            if (movement != null) strategy.Schedule(State, movement, world);
        });
    }

    private SimEnemy? Helper()
    {
        var actor = TopRun.SpawnHelper(world);
        if (actor == null) world.Fail("你好，世界判定对象生成失败。", freeze: true);
        else actors.Add(actor);
        return actor;
    }

    private void ApplyOpening()
    {
        foreach (var (role, member) in world.Party.FilledSlots())
        {
            if (!member.IsAlive()) { Fail("你好，世界点名时队员已倒下。"); return; }
            member.AddStatus(StatusId.LatentSynchronization, 69);
            member.AddStatus(StatusId.HWPrepLocalTether, LinesAt(State.LineRound(role, true)));
            member.AddStatus(StatusId.HWPrepRemoteTether, LinesAt(State.LineRound(role, false)));
            var kind = State.Opening(role);
            if (kind == BugAssignment.Local) member.AddStatus(StatusId.LatentBug, 27);
            if (kind is not (BugAssignment.Synchronization or BugAssignment.Overflow)) continue;
            member.AddStatus(kind == BugAssignment.Overflow ? StatusId.SmellOverflow : StatusId.SmellSynchronization, 3);
            member.AddStatus(State.Underflow(kind) ? StatusId.SmellUnderflow : StatusId.SmellPerformance, 3);
        }
    }

    private void ConvertSmells()
    {
        foreach (var (role, member) in world.Party.FilledSlots())
        {
            var kind = State.Opening(role);
            if (!member.IsAlive() || kind is not (BugAssignment.Synchronization or BugAssignment.Overflow)) continue;
            ApplyBlast(member, kind == BugAssignment.Overflow ? StatusId.CriticalOverflow : StatusId.CriticalSynchronization, true);
            member.AddStatus(State.Underflow(kind) ? StatusId.CriticalUnderflow : StatusId.CriticalPerformance, 27);
        }
        contagious = true;
    }

    private void ApplyBlast(SimCharacter member, ushort status, bool first = false)
    {
        member.AddStatus(status, 21);
        // Measured from the actual application, the opening blast takes
        // 21.09 s and each subsequent transfer takes 21.05 s. Keep the
        // 21 s status and avoid accumulating a whole extra frame per hop.
        blastAt[(member, status)] = world.Events.Elapsed + (first ? 21.09f : Interval);
    }

    private void StartLines(int round, bool prep)
    {
        foreach (var local in new[] { false, true })
        {
            var pair = world.Party.FilledSlots().Where(s => State.LineRound(s.Item1, local) == round)
                .Select(s => s.Item2).Where(m => m.IsAlive()).ToArray();
            if (pair.Length != 2) { Fail("回归方程的连线对象缺失。"); return; }
            if (prep)
            {
                lines.Add(world.Tether(pair[0], pair[1], local ? TetherId.HWPrepLocal : TetherId.HWPrepRemote, 20));
                continue;
            }
            var link = world.Tether(pair[0], pair[1], local ? TetherId.HWLocal : TetherId.HWRemote,
                10, local ? StatusId.HWLocalTether : StatusId.HWRemoteTether);
            link.BreaksWhen(t => local ? t.StretchLt(Geometry.HwTetherBreakDistance) : t.StretchGt(Geometry.HwTetherBreakDistance));
            lines.Add(link);
        }
    }

    public void OnTetherEnded(TetherEnded ended)
    {
        if (!lines.Remove(ended.Tether)) return;
        var link = ended.Tether;
        if (link.TetherId is TetherId.HWPrepLocal or TetherId.HWPrepRemote && ended.Reason == TetherEndReason.Expired)
            return;
        var action = ended.Reason == TetherEndReason.Stretched ? TopActions.HwTetherBreak : TopActions.HwTetherFail;
        foreach (var end in new[] { link.A, link.B })
        {
            if (end == null || !patches.TryGetValue(end, out var actor)) continue;
            actor.SetPosition(end.Position);
            actor.Cast(action);
        }
    }

    private void StartTowers(int round)
    {
        world.Teaching.Explain(0, 4, $"你好，世界 · 第{round + 1}轮", "先处理塔和分摊，再传毒断线",
            role => TopHelloWorldAi.Duty(State, role, round) switch
            {
                BugAssignment.Overflow => "大圈踩塔，留在标点",
                BugAssignment.Synchronization => "分摊踩塔，留在标点",
                _ when round == 3 => "最后一轮，去分摊侧",
                BugAssignment.Remote => "蓝线，分摊后接毒拉开",
                _ => "近线，大圈后接毒再靠近"
            });
        if (round < 3)
            world.Teaching.Explain(9.95f, 2.5f, "传毒", "持毒不动，连线接毒",
                role => TopHelloWorldAi.Duty(State, role, round) switch
                {
                    BugAssignment.Remote => "接毒，拉开",
                    BugAssignment.Local => "接毒，等蓝线断再靠近",
                    _ => "原地等毒炸完，马上进中"
                });
        boss.Cast(ActionId.LatentDefect);
        foreach (var (site, helper) in State.Towers(round).Zip(towers))
        {
            helper.SetPosition(new Placement(new Vector3(site.Position.X, 0, site.Position.Y),
                MathF.Atan2(-site.Position.X, -site.Position.Y)));
            helper.Cast(site.Underflow ? TopActions.UnderflowTower : TopActions.PerformanceTower);
        }
    }

    public void OnStatusLost(StatusLost lost)
    {
        if (!bugs.TryGetValue(lost.Holder, out var helper) || !Statuses.Contains(lost.StatusId)) return;
        var timedBlast = blastAt.Remove((lost.Holder, lost.StatusId), out var due);
        if (lost.Reason == StatusLossReason.Died) { Fail("你好，世界的错误持有者倒下。"); return; }
        if (lost.Reason != StatusLossReason.Expired) return;
        (EnemyAction? action, ushort immunity) = lost.StatusId switch
        {
            StatusId.CriticalOverflow => (TopActions.Overflow, StatusId.DebugOverflow),
            StatusId.CriticalSynchronization => (TopActions.Synchronization, StatusId.DebugSynchronization),
            StatusId.CriticalUnderflow => (TopActions.Underflow, StatusId.DebugUnderflow),
            StatusId.CriticalPerformance => (TopActions.Performance, StatusId.DebugPerformance),
            _ => (null, (ushort)0)
        };
        if (action == null)
        {
            if (lost.StatusId is StatusId.LatentUnderflow or StatusId.LatentPerformance)
                TowerFailure(lost.Holder.Placement(), lost.StatusId == StatusId.LatentUnderflow
                    ? TopActions.LatentUnderflowExpired : TopActions.LatentPerformanceExpired);
            else if (lost.StatusId is StatusId.LatentSynchronization or StatusId.LatentBug)
                Fail("潜在错误到期前没有受到对应的攻击。");
            return;
        }
        void Release()
        {
            if (!lost.Holder.IsAlive() || !helper.IsActive) return;
            lost.Holder.AddStatus(immunity, 9999);
            helper.SetPosition(lost.Holder.Position);
            helper.Cast(action, lost.Holder);
            if (movement != null && lost.StatusId is StatusId.CriticalUnderflow or StatusId.CriticalPerformance &&
                lost.Holder is ISimPartyMember seat && world.Party.IsBotDriven(lost.Holder) &&
                TopHelloWorldAi.ReturnsToCenter(State, seat.Role, Elapsed - Application))
                movement.Move(0, () => AiMove.Single(seat.Role, Vector2.Zero), jitter: 0, precise: true);
        }
        // An early removal or death never schedules a blast. Only a live
        // expiration can release 31574/31575 and start the next transfer.
        if (timedBlast && due > world.Events.Elapsed)
            world.Events.Add(due - world.Events.Elapsed, Release);
        else Release();
    }

    public void OnActionResolved(ActionResolved resolved)
    {
        var id = resolved.Action.ActionId;
        if (id == ActionId.CriticalError && resolved.Caster == boss)
        {
            if (resolved.TargetSnapshots?.Count(s => s.Statuses.Contains(StatusId.DebugOverflow)) != 8)
                Fail("严重错误结算时未能全员修复上溢。");
            contagious = false;
            return;
        }
        if (id is ActionId.UnderflowTower or ActionId.PerformanceTower && towers.Contains(resolved.Caster))
        {
            if (resolved.Hits.Count == 0)
                TowerFailure(resolved.Origin, id == ActionId.UnderflowTower
                    ? TopActions.UnderflowTowerEmpty : TopActions.PerformanceTowerEmpty);
            return;
        }
        if (id is not (ActionId.CriticalSynchronizationBug or ActionId.CriticalOverflowBug)) return;
        var holder = bugs.FirstOrDefault(pair => pair.Value == resolved.Caster).Key;
        if (holder == null) return;
        var sync = id == ActionId.CriticalSynchronizationBug;
        var immunity = sync ? StatusId.DebugSynchronization : StatusId.DebugOverflow;
        foreach (var hit in resolved.Hits)
        {
            hit.RemoveStatus(sync ? StatusId.LatentSynchronization : StatusId.LatentBug);
            if (hit == holder || !hit.IsAlive()) continue;
            if (hit.HasStatus(immunity)) hit.RemoveStatus(immunity);
            else ApplyBlast(hit, sync ? StatusId.CriticalSynchronization : StatusId.CriticalOverflow);
        }
    }

    private void TowerFailure(Placement origin, EnemyAction action)
    {
        Fail(action.DeathExplanation!);
        // The original tower may still be releasing. An unsoaked tower and
        // an uncleansed status each have their own 100y action.
        if (Helper() is not { } actor) return;
        actor.SetPosition(origin);
        actor.Cast(action);
    }

    internal void Tick()
    {
        strategy.AdvanceTurns(world);
        if (!contagious) return;
        // Sample both colors before applying either. A new receiver becomes a
        // source on the next tick, independent of party slot order. Reporting
        // a failed mechanic must not stop further contacts or hide a second rot.
        contacts.Clear();
        foreach (var member in world.Party.ActiveMembers())
            contacts.Add((member, member.HasStatus(StatusId.CriticalUnderflow), member.HasStatus(StatusId.CriticalPerformance)));
        foreach (var (target, underflow, performance) in contacts)
        {
            bool touchesUnderflow = false, touchesPerformance = false;
            foreach (var (source, hasUnderflow, hasPerformance) in contacts)
            {
                if (target == source || !hasUnderflow && !hasPerformance ||
                    Vector3.DistanceSquared(source.Position, target.Position) > ContactDistance * ContactDistance) continue;
                touchesUnderflow |= hasUnderflow;
                touchesPerformance |= hasPerformance;
            }
            if (touchesUnderflow && !underflow && !target.HasStatus(StatusId.DebugUnderflow))
                target.AddStatus(StatusId.CriticalUnderflow, 27);
            if (touchesPerformance && !performance && !target.HasStatus(StatusId.DebugPerformance))
                target.AddStatus(StatusId.CriticalPerformance, 27);
            if (target.HasStatus(StatusId.CriticalUnderflow) && target.HasStatus(StatusId.CriticalPerformance))
                Fail("严重错误：下溢和性能同时传给了同一人。");
        }
    }

    private void Fail(string reason)
    {
        if (failed) return;
        failed = true;
        world.Fail(reason);
    }

    internal void Retire(bool keepRepairs = false)
    {
        contagious = false;
        foreach (var line in lines) line.Despawn();
        lines.Clear();
        foreach (var actor in actors) actor.Despawn();
        actors.Clear();
        bugs.Clear();
        blastAt.Clear();
        patches.Clear();
        towers.Clear();
        ClearStatuses(world, keepRepairs);
    }

    // The six remaining synchronization repairs and both color repairs
    // survive the phase boundary. The blue-screen cast clears them.
    internal static void ClearStatuses(SimWorld world, bool keepRepairs = false)
    {
        foreach (var member in world.Party.AllMembers())
            foreach (var id in Statuses)
            {
                if (keepRepairs && id is StatusId.DebugSynchronization or StatusId.DebugUnderflow or StatusId.DebugPerformance)
                    continue;
                member.RemoveStatus(id);
            }
    }
}
