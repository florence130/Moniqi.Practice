using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Scenarios.Top.P3;

internal sealed class TopMonitorState
{
    internal bool Left { get; }
    internal IReadOnlyDictionary<PartyRole, ushort> Loading { get; }

    internal TopMonitorState(Rng rng)
    {
        Left = rng.NextBool();
        Loading = rng.Shuffle(Enum.GetValues<PartyRole>()).Take(3).ToDictionary(role => role,
            _ => rng.NextBool() ? StatusId.PlayerMonitorLeft : StatusId.PlayerMonitorRight);
    }
}

// Measured from the start of 31595/31596. Resolve on the real current
// positions and facing of the four emitters, including the manual seat.
internal sealed class TopMonitors(SimWorld world, SimEnemy boss)
{
    // Observed from the 31573 cast start to the 31595/31596 monitor cast
    // start in the pinned continuation sample (310.219 -> 435.030).
    internal const float CastAt = TopHelloWorldState.FirstCast + 124.8f;
    internal const float FaceAt = 8.9f;
    internal const float FireAt = 10.05f;
    internal const float EnrageCastAt = 16.18f;
    internal const float EnrageAt = EnrageCastAt + 10 - CastSpec.ActionEffectOffset;
    internal TopMonitorState State { get; } = new(world.Rng);
    private readonly List<SimEnemy> emitters = [];
    private readonly float startedAt = world.Events.Elapsed;
    internal float Elapsed => world.Events.Elapsed - startedAt;
    internal IReadOnlyList<PartyRole> Targets { get; private set; } = [];

    internal bool HoldsFacing(SimCharacter member, float releaseIn) =>
        member is ISimPartyMember seat && State.Loading.TryGetValue(seat.Role, out var status) &&
        world.Party.Get(seat.Role) == member && world.Party.IsBotDriven(member) && member.HasStatus(status) &&
        world.Events.Elapsed + releaseIn >= startedAt + FaceAt;

    internal void Schedule(bool moveParty)
    {
        world.Teaching.Explain(.1f, 4, "探测式波动炮", "按固定站位处理小电视",
            role => State.Loading.TryGetValue(role, out var side)
                ? side == StatusId.PlayerMonitorLeft ? "你是左电视，确认朝向" : "你是右电视，确认朝向"
                : "你没电视，去分散位");
        boss.SetRotation(MathF.PI);
        boss.Cast(State.Left ? ActionId.OversampledWaveCannonP3Left : ActionId.OversampledWaveCannonP3Right);
        foreach (var (role, status) in State.Loading) world.Party.Get(role)?.AddStatus(status, 9999);
        for (var i = 0; i < 8; ++i)
        {
            if (TopRun.SpawnHelper(world) is not { } helper)
            {
                world.Fail("探测式波动炮判定对象生成失败。", freeze: true);
                return;
            }
            emitters.Add(helper);
        }
        if (moveParty) new TopMonitorsAi().Run(State, world);
        world.Events.Add(FireAt, Fire);
        world.Events.Add(FireAt + 2.5f, Retire);
    }

    private void Fire()
    {
        var picked = new List<SimCharacter>(8);
        void Select(SimCharacter source, bool left) =>
            picked.AddRange(world.Party.Find.OnSideN(world.Rng, source.Placement(), left ? 1 : -1,
                count: 2, exclude: source));
        Select(boss, State.Left);
        foreach (var (role, _) in State.Loading)
        {
            if (world.Party.Get(role) is not { } holder || !holder.IsAlive()) continue;
            if (holder.HasStatus(StatusId.PlayerMonitorLeft)) Select(holder, true);
            else if (holder.HasStatus(StatusId.PlayerMonitorRight)) Select(holder, false);
        }
        ClearLoads();
        if (picked.Count != 8) { world.Fail("探测式波动炮的发射者或目标不足。"); return; }
        Targets = picked.Select(p => ((ISimPartyMember)p).Role).ToArray();
        foreach (var (target, helper) in picked.Zip(emitters))
        {
            helper.SetPosition(target.Position);
            helper.Cast(TopActions.OversampledWaveCannon, target);
        }
    }

    private void ClearLoads()
    {
        world.Party.ClearOwnedMarks(State);
        foreach (var member in world.Party.AllMembers())
        {
            member.RemoveStatus(StatusId.PlayerMonitorLeft);
            member.RemoveStatus(StatusId.PlayerMonitorRight);
        }
    }

    internal void Retire()
    {
        ClearLoads();
        foreach (var helper in emitters) helper.Despawn();
        emitters.Clear();
    }
}
