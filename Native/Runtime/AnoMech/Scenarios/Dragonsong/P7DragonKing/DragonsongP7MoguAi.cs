using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong.P7DragonKing;

// CN party-finder Mogu (莫古力) P7 (frames P7 00m07s-15m37s):
// - Exaflare's Edge: the party moves as one through the explosions (searched step by step: every
//   stop 7y+ from that step's explosions, in or out of 8y for Ice/Flames), then forms up for Trinity
//   where the last steps still clear: tanks 4y either side, the catcher 4y nearer the Dragon-king;
// - Trinity: catchers take turns (melee, ranged, healers), the tanks hold the dark/light hits;
// - Akh Morn's Edge: tanks in the axis tower, H1/D1/D3 west, H2/D2/D4 east ("死亡轮回三组分摊"),
//   2y inside or outside the tower's centre for Ice/Flames;
// - Gigaflare's Edge: the party stands across from each spot as it goes off.
// UNVERIFIED: the frames' exact stops are not read; the search keeps each stop clear by 1y.
public sealed class DragonsongP7MoguAi : IScenarioAi<DragonsongP7State>
{
    public string Name => "国服 · 莫古力";
    public string Group => "CN";

    private const float ExplosionClear = 7f;
    private const float StepReach = 10f;
    private const float Formation = 4f;

    private static readonly PartyRole[] All = Enum.GetValues<PartyRole>();

    private AiManager ai = null!;
    private int catcher;
    private readonly Dictionary<PartyRole, ulong> bossDamage = [];

    internal void RecordBossDamage(PartyRole role, uint amount) => bossDamage[role] = bossDamage.GetValueOrDefault(role) + amount;

    internal PartyRole[] SwordOrder { get; private set; } = [];

    internal static string SwordInstruction(int rank, Vector3[] spots)
    {
        if (rank < 0) return "";
        if (rank >= 6) return "留场中继续输出，不进塔。";
        var spot = spots[rank % 3];
        var direction = (spot.X < 0 ? "西" : spot.X > 0 ? "东" : "") + (spot.Z < 0 ? "北" : "南");
        return rank < 3 ? $"第一轮进{direction}塔。" : $"先留场中，第一轮结算后进第二轮{direction}塔。";
    }

    internal void PositionForSwords(SimWorld world, Vector3[] spots)
    {
        // Snapshot the party's actual P7 contribution once, keeping the last two damage dealers attacking.
        PartyRole[] tieBreak = [PartyRole.RegenHealer, PartyRole.ShieldHealer, PartyRole.MainTank, PartyRole.OffTank,
            PartyRole.PhysRangedDps, PartyRole.CasterDps, PartyRole.MeleeDpsA, PartyRole.MeleeDpsB];
        var order = tieBreak.Where(role => world.Party.Get(role).IsAlive()).OrderBy(role => bossDamage.GetValueOrDefault(role)).ToArray();
        SwordOrder = order;
        world.Teaching.Explain(0, DragonsongP7State.FirstSwordDelay + DragonsongP7State.SwordInterval,
            "龙王 · 处刑塔", "", role => SwordInstruction(Array.IndexOf(order, role), spots));
        void Position(int wave) => ai.Move(0, () => ByRole(role =>
        {
            var rank = Array.IndexOf(order, role);
            if (rank < 0 || world.Party.Get(role) is not { } member || !world.Party.IsBotDriven(member)) return null;
            var tower = rank - 3 * wave;
            return tower is >= 0 and < 3 ? spots[tower] : Vector3.Zero;
        }), jitter: 0, precise: true);
        Position(0);
        // Start from the centre after the first three have actually fallen. The second set is 8y away.
        // The remaining two stay outside every circle and continue attacking.
        secondSwordPosition = () => Position(1);
    }
    private Action? secondSwordPosition;
    internal void AdvanceSwords() => secondSwordPosition?.Invoke();

    public void Run(DragonsongP7State state, SimWorld world)
    {
        SwordOrder = [];
        bossDamage.Clear();
        secondSwordPosition = null;
        ai = new AiManager(world);
        DragonsongFight.Of(world)?.SetFinalMovementForecast(ai.NextImmediateMoveIn);
        DragonsongFight.Of(world)?.SetFinalScheduledMovementForecast(ai.NextScheduledMoveIn);
        catcher = 0;
        ai.Move(0f, () => ByRole(role => FormationSpot(role, new Vector3(0, 0, 9), DragonsongP7State.Catchers[0])));
        for (var c = 0; c < state.Cycles.Count; c++)
        {
            var cycle = state.Cycles[c];
            world.Teaching.Explain(cycle.ExaflareCastAt, cycle.Step(3) - cycle.ExaflareCastAt, "龙王 · 连续地火", "全队根据地火方向和冰火读条移动。", _ =>
                (cycle.Ice[0] ? "冰判定时靠内。" : "火判定时靠外。") + "等地火爆炸后进入刚炸过的位置。");
            var plan = PlanExaflares(cycle);
            if (plan != null)
            {
                // Straight to the first stop (clear of every start): timed to arrive just before
                // Flames/Ice, the path crossed a start as it went off whenever the client lagged.
                Vector3[]? opening = null;
                Vector3 Stop(int step) => DragonsongFight.Of(world) is { SourceOwnsActions: true, HasFinalRaidPlan90: true }
                    ? (opening ??= MeleeExaflares(cycle, plan))[step] : plan[step];
                ai.Move(cycle.ExaflareCastAt + 0.2f, () => ByRole(_ => Stop(0)), jitter: 0.2f, casterArrivalTime: cycle.ExaflareFirstAt - .8f);
                for (var k = 1; k < 4; k++)
                {
                    var step = k;
                    // The first stop holds through Flames/Ice, 0.27s after the first explosions.
                    ai.Move(k == 1 ? cycle.InOut1At + 0.05f : cycle.Step(k - 1) + 0.05f, () => ByRole(_ => Stop(step)), sprint: true, jitter: 0.2f);
                }
            }
            var trinityAt = plan?[4] ?? new Vector3(0, 0, 9);
            TrinityPair(cycle.Step(3) + 0.05f, trinityAt, cycle.TrinityA);
            Towers(cycle, world, ai);
            TrinityPair(cycle.TowerAt[^1] + 0.2f, new Vector3(0, 0, cycle.Up ? -9f : 9f), cycle.TrinityB);
            if (c == state.Cycles.Count - 1) break;
            Gigaflares(cycle, world);
            TrinityPair(cycle.GigaflareAt[2] + 0.2f, new Vector3(0, 0, 9), cycle.TrinityC,
                casterArrivalTime: cycle.TrinityC[0] - 1f);
        }
    }

    // Two Trinities from `centre`: first catcher out, then the next.
    private void TrinityPair(float moveAt, Vector3 centre, float[] hits, float? casterArrivalTime = null)
    {
        var first = DragonsongP7State.Catchers[catcher++ % DragonsongP7State.Catchers.Length];
        var second = DragonsongP7State.Catchers[catcher++ % DragonsongP7State.Catchers.Length];
        ai.Move(moveAt, () => ByRole(role => FormationSpot(role, centre, first)), sprint: true, jitter: 0.2f, casterArrivalTime: casterArrivalTime);
        ai.Move(hits[0] + 0.3f, () => ByRole(role => FormationSpot(role, centre, second)), jitter: 0.2f, casterArrivalTime: hits[1] - .5f);
    }

    // The group on `centre`; the catcher 4y nearer the Dragon-king, the tanks 4y either side.
    public static Vector3 FormationSpot(PartyRole role, Vector3 centre, PartyRole catcherRole)
    {
        var toKing = centre.Length() < 0.1f ? new Vector3(0, 0, -1) : -Vector3.Normalize(centre);
        var side = new Vector3(-toKing.Z, 0, toKing.X);
        return role switch
        {
            PartyRole.MainTank => centre + side * Formation,
            PartyRole.OffTank => centre - side * Formation,
            _ when role == catcherRole => centre + toKing * Formation,
            _ => centre - toKing * 0.5f,
        };
    }

    private static Vector3[] FormationPoints(Vector3 centre)
        => [.. new[] { PartyRole.MainTank, PartyRole.OffTank, PartyRole.MeleeDpsA, PartyRole.CasterDps }
            .Select(r => FormationSpot(r, centre, PartyRole.MeleeDpsA))];

    // A target jump can pull a player off a reached stop while the navigator is waiting
    // for the next explosion. Check the upcoming snapshot along the inward path. The
    // first stop also has to hold its Ice/Flames assignment until that cast resolves.
    internal static bool UnsafeExaflareJump(DragonsongP7Cycle cycle, float clock, Vector3 from, float bossRadius)
    {
        if (clock < cycle.ExaflareCastAt || clock > cycle.Step(5) + .5f) return false;
        from.Y = 0;
        var distance = from.Length();
        if (distance <= bossRadius || distance < .01f) return false;
        var landing = from * (Math.Max(0f, bossRadius) / distance);
        var segment = landing - from;
        if (clock <= cycle.InOut1At + .5f && !cycle.Ice[0] && landing.Length() < 9f) return true;
        for (var step = 0; step <= 5; step++)
        {
            if (clock > cycle.Step(step) + .5f) continue;
            foreach (var blast in cycle.Explosions(step))
            {
                var fraction = Math.Clamp(Vector3.Dot(blast - from, segment) / segment.LengthSquared(), 0f, 1f);
                if (Vector3.Distance(from + fraction * segment, blast) < ExplosionClear) return true;
            }
            // The same formation is held through the last two explosion steps.
            if (step != 4) break;
        }
        return false;
    }

    internal static Vector3[] MeleeExaflares(DragonsongP7Cycle cycle, Vector3[] path)
    {
        const float radius = 10.6f;
        const float reach = StepReach - .4f;
        if (cycle.Ice[0] || path[0].Length() <= radius) return path;
        var starts = cycle.Spots;
        var next = cycle.Explosions(1).ToArray();
        var first = new List<Vector3>();
        var second = new List<Vector3>();
        for (var x = -10; x <= 10; x++)
            for (var z = -10; z <= 10; z++)
            {
                var point = new Vector3(x, 0, z);
                if (point.Length() > radius) continue;
                if (point.Length() >= 9.5f && starts.All(b => Vector3.Distance(point, b) >= ExplosionClear)) first.Add(point);
                if (path[1].Length() > radius && Vector3.Distance(point, path[2]) <= reach &&
                    next.All(b => Vector3.Distance(point, b) >= ExplosionClear)) second.Add(point);
            }
        if (path[1].Length() <= radius) second.Add(path[1]);
        var best = float.MaxValue;
        var result = path;
        foreach (var a in first)
            foreach (var b in second)
            {
                var hop = Vector3.Distance(a, b);
                var cost = hop + Vector3.Distance(b, path[2]);
                if (hop > reach || cost >= best) continue;
                best = cost;
                if (ReferenceEquals(result, path)) result = [.. path];
                result[0] = a;
                result[1] = b;
            }
        return result;
    }

    // The party's stop at each explosion step 0..3, then the Trinity centre held through steps 4
    // and 5; null when no route clears.
    public static Vector3[]? PlanExaflares(DragonsongP7Cycle cycle)
    {
        var grid = new List<Vector3>();
        for (var x = -19; x <= 19; x++)
            for (var z = -19; z <= 19; z++)
                grid.Add(new Vector3(x, 0, z));
        var blasts = Enumerable.Range(0, 6).Select(k => cycle.Explosions(k).ToArray()).ToArray();
        bool Clear(Vector3 p, int k) => blasts[k].All(e => Vector3.Distance(e, p) >= ExplosionClear);
        bool InOut(Vector3 p) => cycle.Ice[0] ? p.Length() <= 6.5f : p.Length() >= 9.5f;

        var safe = new List<Vector3>[5];
        safe[0] = grid.Where(p => Clear(p, 0) && InOut(p)).ToList();
        for (var k = 1; k < 4; k++) safe[k] = grid.Where(p => Clear(p, k)).ToList();
        safe[4] = grid.Where(p => p.Length() >= 7f && FormationPoints(p).All(f => Clear(f, 4) && Clear(f, 5)
            && MathF.Abs(f.X) <= 20f && MathF.Abs(f.Z) <= 20f)).ToList();

        // Reachable sets forward, then walk back from any reachable Trinity centre.
        var reach = new List<Vector3>[5];
        reach[0] = safe[0];
        for (var k = 1; k < 5; k++)
        {
            var prev = reach[k - 1];
            reach[k] = safe[k].Where(p => prev.Any(q => Vector3.Distance(p, q) <= StepReach)).ToList();
            if (reach[k].Count == 0) return null;
        }
        var path = new Vector3[5];
        path[4] = reach[4].OrderBy(p => p.Length()).First();
        for (var k = 3; k >= 0; k--)
            path[k] = reach[k].Where(p => Vector3.Distance(p, path[k + 1]) <= StepReach).OrderBy(p => Vector3.Distance(p, path[k + 1])).First();
        return path;
    }

    // Tanks in the axis tower, H1's group in the west one, H2's in the east; 2y in for Ice, out for Flames.
    internal static void Towers(DragonsongP7Cycle cycle, SimWorld world, AiManager ai)
    {
        world.Teaching.Explain(cycle.AkhMornCastAt, cycle.TowerAt[^1] - cycle.AkhMornCastAt, "龙王 · 死亡轮回踩塔", "双坦同塔，另两组各三人。", role =>
            (role.IsTank() ? "你进双坦塔。" : role is PartyRole.RegenHealer or PartyRole.MeleeDpsA or PartyRole.PhysRangedDps ? "你进西塔。" : "你进东塔。") + (cycle.Ice[1] ? "冰向内靠。" : "火向外靠。"));
        var spots = cycle.Spots;
        var west = spots.Where(s => s != cycle.TankTower).OrderBy(s => s.X).First();
        var east = spots.Where(s => s != cycle.TankTower).OrderBy(s => s.X).Last();
        var r = cycle.Ice[1] ? 6f : 10f;
        Vector3 Soak(Vector3 tower) => Vector3.Normalize(tower) * r;
        ai.Move(cycle.AkhMornCastAt + 0.2f, () => ByRole(role => role switch
        {
            PartyRole.MainTank or PartyRole.OffTank => Soak(cycle.TankTower),
            PartyRole.RegenHealer or PartyRole.MeleeDpsA or PartyRole.PhysRangedDps => Soak(west),
            _ => Soak(east),
        }), arrivalTime: cycle.TowerAt[0] - 0.8f, jitter: 0.3f,
            useArrivalTime: member => member is not SimPlayer || DragonsongFight.Of(world) is not { SourceOwnsActions: true, HasFinalRaidPlan90: true });
    }

    // Selected level90 output keeps the first Flames/Ice position, then returns inside melee
    // reach opposite each remaining proximity. The first in/out has already resolved by arrival.
    // Only melee seats delay the first departure. Casters retain their existing cast/movement
    // schedule; a party-wide delay cost seven BLM GCDs in the210s trace.
    // Legacy scenario-only and unowned combat retain their original positions.
    internal static Vector3 GigaflareSpot(DragonsongP7Cycle cycle, int index, PartyRole role, bool selected90)
    {
        var radius = index == 0 ? (cycle.Ice[2] ? 6f : 12f) : selected90 ? 6f : 12f;
        return -Vector3.Normalize(cycle.Gigaflares[index]) * radius + DragonsongConstants.Bearing((int)role * 45f, 1f);
    }

    private void Gigaflares(DragonsongP7Cycle cycle, SimWorld world)
    {
        for (var i = 0; i < 3; i++)
        {
            var index = i;
            var moveAt = i == 0 ? cycle.TrinityB[1] + 0.5f : cycle.GigaflareAt[i - 1] + 0.1f;
            ai.Move(moveAt, () => ByRole(role => GigaflareSpot(cycle, index, role,
                DragonsongFight.Of(world) is { SourceOwnsActions: true, HasFinalRaidPlan90: true })), sprint: true,
                arrivalTime: index == 0 ? cycle.GigaflareAt[0] - .8f : null,
                casterArrivalTime: cycle.GigaflareAt[index] - .8f,
                useArrivalTime: member => member is ISimPartyMember seat && world.Party.SwapJobSeat(seat.Role) is
                    (PartyRole.MainTank or PartyRole.OffTank or PartyRole.MeleeDpsA or PartyRole.MeleeDpsB) &&
                    DragonsongFight.Of(world) is { SourceOwnsActions: true, HasFinalRaidPlan90: true });
        }
    }

    private static IAiMove ByRole(Func<PartyRole, Vector3?> at)
        => AiMove.Create(All.Select(role => at(role) is { } p ? new Vector2(p.X, p.Z) : (Vector2?)null).ToArray()).NaturalOrder();
}
