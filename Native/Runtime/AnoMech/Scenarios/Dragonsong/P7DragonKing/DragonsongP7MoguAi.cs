using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong.P7DragonKing;

// Mogu part 6. Movement reads the same live snapshots as the casting helpers.
public sealed class DragonsongP7MoguAi : IScenarioAi<DragonsongP7State>
{
    public string Name => "国服 · 莫古力";
    public string Group => "CN";

    private const float ExplosionClear = 7f;
    internal Func<PartyRole> FirstTank { get; init; } = () => PartyRole.MainTank;
    private static readonly string[] SeatNames = ["MT", "ST", "H1", "H2", "D1", "D2", "D3", "D4"];

    private static readonly PartyRole[] All = Enum.GetValues<PartyRole>();

    private AiManager ai = null!;
    private int catcher;
    private PartyRole[] catchers = DragonsongP7State.Catchers;
    private static readonly string[] Directions = ["北", "东北", "东", "东南", "南", "西南", "西", "西北"];

    internal PartyRole[] SwordOrder { get; private set; } = [];

    internal static string SwordInstruction(int rank, Vector3[] spots)
    {
        if (rank < 0) return "";
        if (rank >= 6) return "留场中继续输出，不进塔。";
        var spot = spots[rank % 3];
        var direction = Directions[(int)MathF.Round(MathF.Atan2(spot.X, -spot.Z) * 4 / MathF.PI) & 7];
        return rank < 3 ? $"第一轮进{direction}塔。" : $"先留场中，第一轮结算后进第二轮{direction}塔。";
    }

    internal void PositionForSwords(SimWorld world, Vector3[] spots)
    {
        // Mogu part 6, 15:14–15:21. Assignments stay fixed even when a seat is dead.
        // Only actual occupants of each sword are sacrificed.
        var targets = DragonsongTargets.For(world);
        PartyRole[] order = targets?.Has("p7.swords") == true
            ? All.OrderBy(role => targets.Choice("p7.swords", (int)role), StringComparer.Ordinal).ToArray()
            : [PartyRole.RegenHealer, PartyRole.ShieldHealer, PartyRole.OffTank,
                PartyRole.PhysRangedDps, PartyRole.CasterDps, PartyRole.MainTank, PartyRole.MeleeDpsA, PartyRole.MeleeDpsB];
        SwordOrder = order;
        world.Teaching.Explain(0, DragonsongP7State.FirstSwordDelay + DragonsongP7State.SwordInterval,
            "龙王 · 处刑塔", "", role => SwordInstruction(Array.IndexOf(order, role), spots));
        void Position(int wave) => ai.Move(0, () => ByRole(role =>
        {
            var rank = Array.IndexOf(order, role);
            if (rank < 0 || world.Party.Get(role) is not { } member || !world.Party.IsBotDriven(member)) return null;
            var tower = rank - 3 * wave;
            if (tower is >= 0 and < 3) return spots[tower];
            // The next trio waits on its own spoke, well outside the current 4y circles.
            return wave == 0 && rank is >= 3 and < 6 ? spots[rank - 3] * .25f : Vector3.Zero;
        }), jitter: 0, precise: true);
        Position(0);
        // Only enter after the first three have actually fallen.
        // The remaining two stay outside every circle and continue attacking.
        secondSwordPosition = () => Position(1);
    }
    private Action? secondSwordPosition;
    internal void AdvanceSwords() => secondSwordPosition?.Invoke();

    public void Run(DragonsongP7State state, SimWorld world)
    {
        SwordOrder = [];
        secondSwordPosition = null;
        ai = new AiManager(world);
        DragonsongFight.Of(world)?.SetFinalMovementForecast(ai.NextImmediateMoveIn);
        DragonsongFight.Of(world)?.SetFinalScheduledMovementForecast(ai.NextScheduledMoveIn);
        catcher = 0;
        var targets = DragonsongTargets.For(world);
        catchers = targets?.Has("p7.trinity") == true
            ? All.Where(r => !r.IsTank()).OrderBy(r => targets.Choice("p7.trinity", (int)r), StringComparer.Ordinal).ToArray()
            : DragonsongP7State.Catchers;
        var opening = state.Cycles[0].StartingFacing;
        world.Teaching.Explain(0, state.Cycles[0].ExaflareCastAt, "龙王 · 拉面向", "一仇把龙王拉向 A 或 C，读条开始后锁定方向。",
            role => role == PartyRole.MainTank ? "先到正点拉面向，等地火起读再去背后。" : "确认龙王背后的位置，准备躲地火。");
        ai.Move(0f, () => ByRole(role => DragonsongP7Cycle.Relative(opening, 0, role == PartyRole.MainTank ? 7 : -6)), jitter: 0, precise: true);
        for (var c = 0; c < state.Cycles.Count; c++)
        {
            var cycle = state.Cycles[c];
            world.Teaching.Explain(cycle.ExaflareCastAt, cycle.Step(3) - cycle.ExaflareCastAt, "龙王 · 连续地火",
                "以龙王背后的地火为准，一炸后进圆心，二炸后向后退。", _ =>
                (cycle.Ice[0] ? "月环靠内。" : "钢铁靠外。") + "四炸后双坦和接刀人直线进场。");
            for (var k = 0; k <= 2; k++)
            {
                var step = k;
                var at = k switch { 0 => cycle.ExaflareCastAt + .12f, 1 => cycle.InOut1At + .04f, _ => cycle.Step(1) + .04f };
                ai.Move(at, () =>
                {
                    var stop = ExaflareStop(cycle, step);
                    return ByRole(_ => stop);
                }, sprint: k != 0, jitter: 0, precise: true, casterArrivalTime: k == 0 ? cycle.ExaflareFirstAt - .8f : null);
            }
            TrinityPair(world, cycle.Step(3) + .05f, cycle.TrinityA, () => cycle.ExaflareFacing, afterFire: true);
            Towers(cycle, world, ai, c);
            TrinityPair(world, cycle.TowerAt[^1] + .2f, cycle.TrinityB, () => cycle.TowerFacing + MathF.PI);
            if (c == state.Cycles.Count - 1) break;
            Gigaflares(cycle, world);
            TrinityPair(world, cycle.GigaflareAt[2] + .2f, cycle.TrinityC,
                () => cycle.Gigaflare(2).Z > 0 ? MathF.PI : 0, casterArrivalTime: cycle.TrinityC[0] - 1f);
        }
    }

    internal void Provoke(SimWorld world, PartyRole next, Func<SimEnemy?> boss)
    {
        var seat = world.Party.SwapJobSeat(next);
        if (DragonsongFight.AutomaticPartyMember(world, seat) != null)
            DragonsongFight.Plan(world, .45f, seat, DragonsongFight.Move.Provoke, boss, patience: 5.5f);
    }

    private void TrinityPair(SimWorld world, float moveAt, float[] hits, Func<float> facing, bool afterFire = false, float? casterArrivalTime = null)
    {
        var first = catchers[catcher++ % catchers.Length];
        var second = catchers[catcher++ % catchers.Length];
        world.Teaching.Explain(moveAt, hits[1] - moveAt + .4f, "龙王 · 三位一体剑",
            $"{SeatNames[(int)first]} → {SeatNames[(int)second]} 进脚下接刀，双坦分开。",
            role => role == first ? "第一刀贴近龙王，判定后退回人群。" : role == second ? "第一刀后进脚下接第二刀。" :
                role.IsTank() ? "一仇拉正，二仇等下一机制起读后挑衅。" : "避开双坦和接刀人。");
        IAiMove Formation(bool secondHit)
        {
            var holder = FirstTank();
            var axis = facing();
            if (secondHit) axis = MathF.Cos(axis) < 0 ? MathF.PI : 0;
            var bait = secondHit ? second : first;
            return ByRole(role =>
            {
                if (role == bait) return Vector3.Zero;
                if (!role.IsTank()) return DragonsongP7Cycle.Relative(axis, 0, -6.5f);
                if (afterFire && !secondHit) return DragonsongP7Cycle.Relative(axis, role == holder ? -5 : 5, -5);
                return DragonsongP7Cycle.Relative(axis, role == holder ? 0 : 6, role == holder ? 7 : 0);
            });
        }
        ai.Move(moveAt, () => Formation(false), sprint: true, jitter: 0, precise: true, casterArrivalTime: casterArrivalTime);
        ai.Move(hits[0] + .2f, () => Formation(true), jitter: 0, sprint: true, precise: true, casterArrivalTime: hits[1] - .5f);
    }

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

    // The rear origin is safe at step one. Stepping farther back clears the two diagonal
    // lanes converging on the origin at steps two and three, regardless of arrow rolls.
    internal static Vector3 ExaflareStop(DragonsongP7Cycle cycle, int step)
    {
        var axis = cycle.ExaflareFacing;
        return step switch
        {
            0 when cycle.Ice[0] => DragonsongP7Cycle.Relative(axis, 0, -1),
            0 => DragonsongP7Cycle.Relative(axis, 7.2f, -7),
            1 => DragonsongP7Cycle.Relative(axis, 0, -8),
            2 or 3 => DragonsongP7Cycle.Relative(axis, 0, -13),
            _ => DragonsongP7Cycle.Relative(axis, 0, -6.5f),
        };
    }

    internal static PartyRole? SoloRear(SimWorld world, int index)
    {
        if (index == 0 || DragonsongTargets.For(world)?.Has(index == 1 ? "p7.tower2" : "p7.tower3") == true) return null;
        var off = world.Party.Get(PartyRole.OffTank);
        var warriorOff = (off is SimPartyNpc npc ? npc.ClassJob : off?.Proxy?.ClassJob) == 21;
        return (index == 2) == warriorOff ? PartyRole.OffTank : PartyRole.MainTank;
    }

    internal static bool SaveDiveInvulnerability(SimWorld world, PartyRole role)
    {
        if (DragonsongFight.Of(world) is not { SourceOwnsActions: true, SourceOwnsP6Healing: true }) return false;
        if (SoloRear(world, 1) == role) return true;
        var tank = world.Party.Get(role);
        return SoloRear(world, 2) == role && (tank is SimPartyNpc npc ? npc.ClassJob : tank?.Proxy?.ClassJob) != 21;
    }

    internal static void Towers(DragonsongP7Cycle cycle, SimWorld world, AiManager ai, int index = 0)
    {
        var targets = DragonsongTargets.For(world);
        var id = $"p7.tower{index + 1}";
        var rear = SoloRear(world, index);
        bool Left(PartyRole role) => targets?.Has(id) == true ? targets.Choice(id, (int)role) == "left"
            : role is PartyRole.RegenHealer or PartyRole.MeleeDpsA or PartyRole.PhysRangedDps;
        int Group(PartyRole role) => rear.HasValue
            ? !role.IsTank() ? 0 : role == rear ? 2 : 1
            : role.IsTank() ? 2 : Left(role) ? 0 : 1;
        string Hint(PartyRole role) => rear.HasValue
            ? Group(role) switch { 0 => "六人去左前。", 1 => "右前单吃，开全减伤。", _ => "正后单吃，开无敌覆盖全部伤害。" }
            : role.IsTank() ? "双坦去正后。" : Left(role) ? "去左前方。" : "去右前方。";
        world.Teaching.Explain(cycle.AkhMornCastAt, cycle.TowerAt[^1] - cycle.AkhMornCastAt, "龙王 · 死亡轮回",
            $"{(rear.HasValue ? "116" : "332")}，以龙王面向为正前，分摊 {cycle.TowerHits} 次。二仇起读后挑衅。", role =>
            Hint(role) +
            (cycle.Ice[1] ? "月环，在目标圈内分摊。" : "钢铁，在目标圈外接第一击，随后向内收。"));
        IAiMove Soak(float radius)
        {
            var spots = DragonsongP7Cycle.Triangle(cycle.TowerFacing, radius);
            return ByRole(role =>
            {
                var group = Group(role);
                var rank = All.Count(r => r < role && Group(r) == group);
                var centre = spots[group];
                var tangent = Vector3.Normalize(new Vector3(-centre.Z, 0, centre.X));
                var offset = rear.HasValue ? role.IsTank() ? 0f : (rank - 2.5f) * .65f
                    : role.IsTank() ? (rank - .5f) * 1.5f : rank - 1f;
                return centre + tangent * offset;
            });
        }
        ai.Move(cycle.AkhMornCastAt + .2f, () => Soak(cycle.Ice[1] ? 6f : 10f), arrivalTime: cycle.TowerAt[0] - 2f, jitter: 0, precise: true,
            useArrivalTime: member => member is not SimPlayer || DragonsongFight.Of(world) is not { SourceOwnsActions: true, HasFinalRaidPlan90: true });
        if (!cycle.Ice[1]) ai.Move(cycle.InOut2At + .1f, () => Soak(6f), casterArrivalTime: cycle.TowerAt[1] - .5f, jitter: 0, precise: true);
    }

    // Aim for at least 20y from the meteor, consistent with the recorded
    // party positions. The exact falloff curve is unknown. Each helper is
    // 14y out. Tangential offsets leave room for .3y jitter inside Ice.
    internal static Vector3 GigaflareSpot(DragonsongP7Cycle cycle, int index, PartyRole role, bool selected90)
    {
        var away = -Vector3.Normalize(cycle.Gigaflare(index));
        if (selected90 && (index != 0 || cycle.Ice[2]))
        {
            var across = new Vector3(-away.Z, 0, away.X);
            return away * 6.6f + across * ((int)role - 3.5f) * .28f;
        }
        var radius = index == 0 && cycle.Ice[2] ? 6f : 12f;
        return away * radius + DragonsongConstants.Bearing((int)role * 45f, 1f);
    }

    private void Gigaflares(DragonsongP7Cycle cycle, SimWorld world)
    {
        for (var i = 0; i < 3; i++)
        {
            var index = i;
            var moveAt = i == 0 ? cycle.GigaflareCastAt + DragonsongP7Cycle.GigaflareOmenDelay(0) + .15f : cycle.GigaflareAt[i - 1] + 0.1f;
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
