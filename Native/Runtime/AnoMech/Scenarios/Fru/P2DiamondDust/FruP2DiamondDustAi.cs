using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Fru.P2DiamondDust.FruP2DiamondDustState;

namespace AnoMech.Scenarios.Fru.P2DiamondDust;

public sealed class FruP2DiamondDustAi : IScenarioAi<FruP2DiamondDustState>
{
    public string Name => "国服 · 冰花换位，双组同向跑圈";
    public string Group => "CN";

    private static readonly int[] Clocks = [0, 2, 6, 4, 5, 3, 7, 1];
    private const float SlideDistance = 32f;
    private const float SlideSeconds = 1f;
    private const float PuddleRadius = 6f;
    private const float NeedleCircleRadius = 5f;
    private const float NeedleLineHalfWidth = 2.5f;
    private const float EdgeRadius = 19f;
    private const float EdgeSearchOctants = 25f / 45f;
    private static readonly Vector3[] SlideOffsets = Enumerable.Range(0, 720)
        .Select(degree => Point(degree / 90f, SlideDistance)).ToArray();

    private FruP2DiamondDustState state = null!;
    private SimWorld world = null!;
    private float startedAt;
    private readonly List<(int Wave, Vector3 Position)> puddles = [];

    public void Run(FruP2DiamondDustState stateParam, SimWorld worldParam)
    {
        state = stateParam;
        world = worldParam;
        startedAt = world.Events.Elapsed;
        puddles.Clear();
        var ai = new AiManager(world);
        world.Teaching.Explain(15.3f, 8f, "钻石星尘 · 踢击与冰石", "本轮点名整组 T/H 或整组 DPS。", role =>
            (state.Axe ? "斧踢打近处，先远离。" : "镰踢是月环，先靠近。") +
            (state.Marked(role) ? "你有冰石，避开首轮冰柱方向，" : "你无冰石，沿首轮冰柱方向，") +
            $"去{FruConstants.OctantName(Clock(role))}侧{(state.Marked(role) ? "向外放圈" : "留在内侧")}。");
        world.Teaching.Explain(23.35f, 8f, "钻石星尘 · 击退", "按机制位分成两组。", role =>
            $"你在第 {(GroupOne(role) ? 1 : 2)} 组，靠中朝{FruConstants.OctantName(KnockbackOctant(role))}侧吃击退，落点避开冰石十字。");
        world.Teaching.Explain(30.1f, 9.9f, "钻石星尘 · 连续分摊", "每次分摊后留地火。", role =>
            $"{(MirrorOffset == 0 ? "冰花判定后立即沿内圈" : "第一轮分摊后沿场边")}{(RunDegrees > 0 ? "顺" : "逆")}时针跑 {Math.Abs(RunDegrees)}°，" +
            $"到{FruConstants.OctantName(FinishOctant(role))}侧，结冰前背对场边的首领。");
        world.Teaching.Explain(43f, 6.5f, "钻石星尘 · 滑冰", "两次攻击的安全侧相反。", _ =>
            $"以{FruConstants.OctantName(state.MirrorOctant)}侧镜像的朝向为准，" +
            (state.Stillness ? "先打身前，躲到背后，第一击后滑到身前。" : "先打背后，留在身前，第一击后滑到背后。"));
        ai.Move(15.3f, () => ByRole(KickSpot), arrivalTime: 20.6f);
        ai.Move(20.7f, () => ByRole(StoneSpot), arrivalTime: 23.3f);
        ai.Move(23.35f, () => ByRole(KnockbackSpot), jitter: 0f, arrivalTime: 27.4f);
        ai.Move(29.05f, () => ByRole(NeedleSafeEdgeSpot), jitter: 0f, arrivalTime: 30.05f);
        ai.Move(30.1f, () => ByRole(role => HolySpot(role, 0)), jitter: 0, arrivalTime: HolyAt(0) - FruHolyPuddles.SnapshotBeforeHit, precise: true);
        for (var wave = 0; wave < HolyWaves; wave++)
        {
            var w = wave;
            world.Events.Add(HolyAt(w) - FruHolyPuddles.SnapshotBeforeHit, () => RememberHolyPuddles(w));
            ai.Move(HolyAt(w), () => ByRole(role => HolySpot(role, w + 1)), jitter: 0, arrivalTime: HolyAt(w + 1) - FruHolyPuddles.SnapshotBeforeHit, precise: true);
        }
        ai.Move(HolyAt(HolyWaves), () => ByRole(role => Point(FinishOctant(role), 17)), jitter: 0, arrivalTime: 39.85f, precise: true);
        world.Events.Add(39.9f, FaceAwayFromGaze);
        world.Events.Add(IceStart + 0.2f, () => SlideBots(behind: false, recovery: true));
        world.Events.Add(45.05f, () => SlideBots(behind: state.Stillness));
        world.Events.Add(47.4f, () => SlideBots(behind: !state.Stillness));
        world.Events.Add(IceEnd, puddles.Clear);
        ai.Move(IceEnd + 0.3f, () => ByRole(_ => new Vector3(0, 0, 4)));
    }

    private int MirrorOffset => (state.MirrorOctant - KnockbackOctant(PartyRole.MainTank) + 8) % 4;
    private int RunDegrees => MirrorOffset switch { 0 => 180, 1 => -135, 2 => 90, _ => 135 };
    private int FinishOctant(PartyRole role) => (KnockbackOctant(role) + RunDegrees / 45 + 8) % 8;

    private static bool GroupOne(PartyRole role) => ((int)role & 1) == 0;

    private int Clock(PartyRole role)
    {
        var original = Clocks[(int)role];
        var requiredParity = (state.FirstIcicle + (state.Marked(role) ? 1 : 0)) & 1;
        return (original + ((original & 1) == requiredParity ? 0 : (int)role < 4 ? 7 : 1)) % 8;
    }

    private Vector3? KickSpot(PartyRole role) => Point(Clock(role), (state.Axe ? 16 : 0) + (state.Marked(role) ? 3 : 1));

    private Vector3? StoneSpot(PartyRole role)
        => Point(Clock(role), state.Marked(role) ? state.Axe ? 19 : 8 : state.Axe ? 4 : 1);

    private int KnockbackOctant(PartyRole role)
    {
        var groupOne = state.FirstIcicle == 0 ? 0 : state.FirstIcicle + 4;
        return (groupOne + (GroupOne(role) ? 0 : 4)) % 8;
    }

    private Vector3? KnockbackSpot(PartyRole role) => Point(NeedleSafeEdgeOctant(role), 3);

    private Vector3? NeedleSafeEdgeSpot(PartyRole role) => Point(NeedleSafeEdgeOctant(role), EdgeRadius);

    private float NeedleSafeEdgeOctant(PartyRole role)
    {
        var holyOctant = KnockbackOctant(role);
        var stars = Enum.GetValues<PartyRole>().Where(state.Marked).Select(r => StoneSpot(r)!.Value).ToList();
        return Enumerable.Range(-50, 101)
            .Select(step => holyOctant + step / 50f * EdgeSearchOctants)
            .OrderByDescending(octant => NeedleClearance(Point(octant, EdgeRadius), stars))
            .ThenBy(octant => MathF.Abs(octant - holyOctant))
            .First();
    }

    private static float NeedleClearance(Vector3 spot, List<Vector3> stars)
    {
        var clearance = float.PositiveInfinity;
        foreach (var star in stars)
        {
            var offset = spot - star;
            clearance = MathF.Min(clearance, offset.Length() - NeedleCircleRadius);
            for (var line = 0; line < 4; line++)
            {
                var along = Point(line, 1);
                var across = MathF.Abs(offset.X * along.Z - offset.Z * along.X);
                clearance = MathF.Min(clearance, across - NeedleLineHalfWidth);
            }
        }
        return clearance;
    }

    private Vector3 HolySpot(PartyRole role, int step)
    {
        var start = KnockbackOctant(role);
        if (MirrorOffset == 0)
        {
            var angle = step switch { 0 => 25, 1 => 54, 2 => 83, 3 => 112, _ => 146 };
            return Point(start + angle / 45f, step is 1 or 2 ? 15.5f : 17);
        }
        var stride = MirrorOffset == 2 ? 22.5f : 26f * Math.Sign(RunDegrees);
        return Point(start + step * stride / 45f, 18);
    }

    private void RememberHolyPuddles(int wave)
    {
        foreach (var healer in new[] { PartyRole.RegenHealer, PartyRole.ShieldHealer })
            if (world.Party.Get(healer) is { } member && member.IsAlive()) puddles.Add((wave, member.Position));
    }

    private IEnumerable<Vector3> LivePuddles()
        => puddles.Where(p => PuddleFadesAt(p.Wave) > world.Events.Elapsed - startedAt).Select(p => p.Position);

    private IEnumerable<SimCharacter> Bots()
        => world.Party.ActiveMembers().Where(world.Party.IsBotDriven).ToList();

    private void FaceAwayFromGaze()
    {
        foreach (var bot in Bots())
        {
            bot.StopMoving();
            bot.Face(2 * bot.Position - state.GazePosition);
        }
    }

    private void SlideBots(bool behind, bool recovery = false)
    {
        var live = LivePuddles().ToArray();
        foreach (var bot in Bots())
        {
            var skip = recovery
                ? BehindMirror(bot.Position) || Vector3.Dot(bot.Position, state.MirrorPosition) <= 0
                : BehindMirror(bot.Position) == behind;
            var start = bot.Position;
            if (skip || SlideDestination(start, behind, live, prepareNextSlide: recovery) is not { } destination) continue;
            bot.IceSlideTo(destination, SlideSeconds);
            if (bot is SimPlayer)
            {
                // Some client builds play the ice animation without starting local travel.
                // Recover only a stationary, AI-controlled slider during the same ice window.
                world.Events.Add(.2f, () =>
                {
                    if (!bot.IsAlive() || !world.Party.IsBotDriven(bot) || Vector3.DistanceSquared(bot.Position, start) > .25f) return;
                    var remaining = destination - bot.Position;
                    bot.Push(MathF.Atan2(remaining.X, remaining.Z), remaining.Length(), SlideSeconds - .2f);
                });
            }
        }
    }

    private bool BehindMirror(Vector3 position)
    {
        var offset = position - state.MirrorPosition;
        return offset.LengthSquared() > 0.001f
            && Vector3.Dot(Vector3.Normalize(offset), Vector3.Normalize(state.MirrorPosition)) > MathF.Sqrt(0.5f);
    }

    private Vector3? SlideDestination(Vector3 from, bool behind, Vector3[] live, bool prepareNextSlide = false)
    {
        Vector3? best = null;
        var bestMargin = float.NegativeInfinity;
        foreach (var offset in SlideOffsets)
        {
            var end = from + offset;
            if (end.Length() > 19 || BehindMirror(end) != behind) continue;
            var clearance = live.Length == 0 ? 20f : float.PositiveInfinity;
            foreach (var puddle in live)
                clearance = MathF.Min(clearance, DistanceToSegment(puddle, from, end) - PuddleRadius);
            if (clearance < 0.35f) continue;
            var relative = end - state.MirrorPosition;
            var backDot = Vector3.Dot(Vector3.Normalize(relative), Vector3.Normalize(state.MirrorPosition));
            var coneMargin = (behind ? backDot - MathF.Sqrt(0.5f) : MathF.Sqrt(0.5f) - backDot) * relative.Length();
            var margin = MathF.Min(MathF.Min(20 - end.Length(), clearance), coneMargin);
            if (margin > bestMargin && (!prepareNextSlide || SlideDestination(end, true, live) != null))
            {
                bestMargin = margin;
                best = end;
            }
        }
        return best;
    }

    private static float DistanceToSegment(Vector3 point, Vector3 from, Vector3 to)
    {
        var line = to - from;
        var t = line.LengthSquared() > 0 ? Math.Clamp(Vector3.Dot(point - from, line) / line.LengthSquared(), 0, 1) : 0;
        return Vector3.Distance(point, from + t * line);
    }

    private static Vector3 Point(float octant, float radius) => FruP2DiamondDustState.Point(octant, radius);

    private static IAiMove ByRole(Func<PartyRole, Vector3?> at)
        => AiMove.Create(Enum.GetValues<PartyRole>().Select(role => at(role) is { } p ? new Vector2(p.X, p.Z) : (Vector2?)null).ToArray()).NaturalOrder();
}
