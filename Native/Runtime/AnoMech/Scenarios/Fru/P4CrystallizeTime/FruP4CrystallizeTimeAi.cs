using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Fru.FruConstants;
using static AnoMech.Scenarios.Fru.P4CrystallizeTime.FruP4CrystallizeTimeRoutes;
using static AnoMech.Scenarios.Fru.P4CrystallizeTime.FruP4CrystallizeTimeState;

namespace AnoMech.Scenarios.Fru.P4CrystallizeTime;

internal enum CrystallizeTimeAssignment { AeroWest, IceWest, Eruption, Ice, Darkness, Water, AeroEast, IceEast }

public sealed class FruP4CrystallizeTimeAi : IScenarioAi<FruP4CrystallizeTimeState>
{
    public string Name => "国服 · 17Y（Y 字击退、死亡轮回一七）";
    public string Group => "CN";

    private const float RunSpeed = 6f;
    private const float AeroKnockbackEndsAt = 27.45f;
    private const float StopCleansingAt = 41.1f;
    private const float ArrivalMargin = 0.25f;

    private static readonly PartyRole[] Priority =
        [PartyRole.RegenHealer, PartyRole.ShieldHealer, PartyRole.MainTank, PartyRole.OffTank,
         PartyRole.MeleeDpsA, PartyRole.MeleeDpsB, PartyRole.PhysRangedDps, PartyRole.CasterDps];

    private FruP4CrystallizeTimeState state = null!;
    private SimWorld world = null!;
    private readonly Dictionary<PartyRole, CrystallizeTimeAssignment> assignments = new();
    private readonly Dictionary<PartyRole, CrystallizeTimeAssignment> puddleTargets = new();
    private readonly HashSet<PartyRole> knockedByAero = [];
    private readonly HashSet<PartyRole> holdingClaw = [];
    private readonly HashSet<PartyRole> holdingFang = [];
    private readonly Dictionary<PartyRole, int> moveOrders = new();
    private float elapsed;
    private CrystallizeTimeAssignment? teachingPuddle;

    public void Run(FruP4CrystallizeTimeState stateParam, SimWorld worldParam)
        => Run(stateParam, worldParam, encounterReturn: false);

    internal void Run(FruP4CrystallizeTimeState stateParam, SimWorld worldParam, bool encounterReturn)
    {
        state = stateParam;
        world = worldParam;
        elapsed = 0f;
        teachingPuddle = null;
        puddleTargets.Clear();
        knockedByAero.Clear();
        holdingClaw.Clear();
        holdingFang.Clear();
        moveOrders.Clear();
        AssignSidesByPriority();
        world.Teaching.Explain(DebuffsAt, 15.5f - DebuffsAt, "时间结晶", "红风、红冰、蓝火、蓝冰、蓝暗或蓝水。", role => assignments[role] switch
        {
            CrystallizeTimeAssignment.AeroWest or CrystallizeTimeAssignment.AeroEast => RedPair(role, "红风"),
            CrystallizeTimeAssignment.IceWest or CrystallizeTimeAssignment.IceEast => RedPair(role, "红冰"),
            CrystallizeTimeAssignment.Eruption => "蓝火要单独放地火，等北侧慢沙漏连线。",
            CrystallizeTimeAssignment.Ice => "蓝冰是月环，和蓝水、蓝暗抱团分摊，等慢沙漏连线。",
            CrystallizeTimeAssignment.Darkness => "蓝暗要先分摊水，再带队分摊暗，等慢沙漏连线。",
            _ => "蓝水要和蓝暗、蓝冰分摊，等慢沙漏连线。"
        });
        world.Teaching.Explain(15.5f, StopCleansingAt - 15.5f, "时间结晶 · 龙头与沙漏",
            "红色接龙头消爪，蓝色踩龙头留下的圈消牙。", DragonInstruction);

        world.Events.Add(15.5f, () => FollowRoute(state.SlowNorthwest ? PRE_HG_1_NW : PRE_HG_1_NE, arriveBy: 22.7f));
        world.Events.Add(23.3f, () => FollowRoute(state.SlowNorthwest ? POST_HG_1_NW : POST_HG_1_NE, arriveBy: 25.9f));
        world.Events.Add(25.9f, RememberWhoAeroKnocksBack);
        world.Events.Add(26f, () => FollowRoute(PUDDLE_DODGE));
        world.Events.Add(26.7f, () => FollowRoute(state.SlowNorthwest ? POST_KB_NW : POST_KB_NE, arriveBy: 28.2f));
        world.Events.Add(28.5f, () => FollowRoute(state.SlowNorthwest ? POST_HG_2_NW : POST_HG_2_NE, arriveBy: 28.8f));
        world.Events.Add(29.8f, () => FollowRoute(state.East ? POST_UD_E : POST_UD_W, arriveBy: 31.5f));
        world.Events.Add(31.5f, () => FollowRoute(state.East ? POST_EARLY_SOAK_E : POST_EARLY_SOAK_W, arriveBy: 32f));
        world.Events.Add(33.6f, () => FollowRoute(state.East ? POST_HG_3_E : POST_HG_3_W, arriveBy: 34.1f));
        world.Events.Add(34.6f, () => FollowRoute(state.East ? POST_EXA_2_E : POST_EXA_2_W, arriveBy: 36.1f));
        world.Events.Add(36.5f, () => FollowRoute(state.Corner switch
        {
            CrystallizeCorner.NW => POST_EXA_3_NW,
            CrystallizeCorner.NE => POST_EXA_3_NE,
            CrystallizeCorner.SE => POST_EXA_3_SE,
            _ => POST_EXA_3_SW,
        }, arriveBy: 38.1f));
        world.Events.Add(38.9f, () => FollowRoute(state.Corner switch
        {
            CrystallizeCorner.NW => POST_EXA_4_NW,
            CrystallizeCorner.NE => POST_EXA_4_NE,
            CrystallizeCorner.SE => POST_EXA_4_SE,
            _ => POST_EXA_4_SW,
        }, arriveBy: 40.5f));
        var resistFirst = encounterReturn && world.PrepareEnemyDamageAbsorption != null;
        world.Teaching.Explain(StopCleansingAt, ReturnSavedAt - StopCleansingAt, "时间结晶 · Y 字回返",
            $"以第二组地火起点{(state.North ? " A" : " C")}为 12 点。", role =>
            $"第二组地火从 {(state.North ? "A" : "C")} 起，把它当 12 点。" +
            RewindInstruction(role, resistFirst));
        world.Teaching.Explain(ReturnSavedAt, StunAt - ReturnSavedAt, "时间结晶 · 碎灵一击",
            "碎灵一击点一人，所有人按相对方向分散。", role => "避免重叠，" + (role switch
            {
                PartyRole.MainTank => "沿左前方去场边。",
                PartyRole.OffTank => "沿右前方去场边。",
                PartyRole.PhysRangedDps => "去左上。",
                PartyRole.CasterDps => "去右上。",
                PartyRole.RegenHealer => "去正左。",
                PartyRole.ShieldHealer => "去正右。",
                PartyRole.MeleeDpsA => "去左下。",
                _ => "去右下。"
            }) + (resistFirst ? "碎灵一击后开防击退，挡第一下，吃第二下。" : "回返后吃两次击退。"));
        world.Teaching.Explain(StunEndsAt, 11.5f, "死亡轮回 · 一七分摊", "回中后再分组，四次判定结束再集合。", role =>
            role != PartyRole.MainTank ? "去东侧与 ST 七人分摊。" :
                resistFirst ? "MT 去西侧单吃，提前安排减伤。" : "MT 去西侧单吃，和东组保持距离。");
        world.Events.Add(StopCleansingAt, () => MoveEveryBot(role => RewindSpot(role, resistFirst), arriveBy: 42.5f));
        world.Events.Add(ReturnSavedAt + .05f, () => MoveEveryBot(SpiritTakerSpread, arriveBy: 48.5f));
        if (encounterReturn)
        {
            // Return as Stun ends. On 6MaK/6 the tanks and melee are already in range at +148.367 to +148.990.
            world.Events.Add(StunEndsAt + .15f, () => MoveEveryBot(_ => Vector3.Zero, arriveBy: 63.6f));
            world.Events.Add(65.3f, () => MoveEveryBot(AkhMornSpot, arriveBy: 68.45f));
        }
        else world.Events.Add(61.7f, () => MoveEveryBot(AkhMornSpot, arriveBy: 68.9f));
    }

    public void Tick(FruP4CrystallizeTimeState stateParam, SimWorld worldParam, float delta)
    {
        elapsed += delta;
        foreach (var bot in world.Party.ActiveMembers().Where(b => world.Party.IsBotDriven(b) || b is SimPlayer && world.Teaching.Enabled))
        {
            var role = ((ISimPartyMember)bot).Role;
            ReactToClawCaught(bot, role);
            ReactToFangCleansed(bot, role);
        }
        if (world.Teaching.Enabled && teachingPuddle is { } source && state.DragonPuddles.TryGetValue(RoleOf(source), out var puddle))
            world.Teaching.Point(world.Party.PlayerRole, puddle);
        ChasePuddles();
    }

    private void AssignSidesByPriority()
    {
        assignments.Clear();
        foreach (var role in Enum.GetValues<PartyRole>())
            assignments[role] = state.Debuff(role) switch
            {
                CrystallizeDebuff.RedAero => IsWestOfPair(role) ? CrystallizeTimeAssignment.AeroWest : CrystallizeTimeAssignment.AeroEast,
                CrystallizeDebuff.RedIce => IsWestOfPair(role) ? CrystallizeTimeAssignment.IceWest : CrystallizeTimeAssignment.IceEast,
                CrystallizeDebuff.BlueEruption => CrystallizeTimeAssignment.Eruption,
                CrystallizeDebuff.BlueIce => CrystallizeTimeAssignment.Ice,
                CrystallizeDebuff.BlueDarkness => CrystallizeTimeAssignment.Darkness,
                _ => CrystallizeTimeAssignment.Water,
            };
    }

    private string RedPair(PartyRole role, string debuff)
    {
        var other = Priority.First(r => r != role && state.Debuff(r) == state.Debuff(role));
        return $"你和 {SeatName(other)} 都是{debuff}。按 H1、H2、MT、ST、D1 至 D4 排序，你{(IsWestOfPair(role) ? "在前，去西侧" : "在后，去东侧")}。";
    }

    private string DragonInstruction(PartyRole role)
    {
        var slow = state.SlowNorthwest ? "西北" : "东北";
        var opposite = state.SlowNorthwest ? "东南" : "西南";
        var assignment = assignments[role];
        if (assignment is CrystallizeTimeAssignment.IceWest or CrystallizeTimeAssignment.IceEast)
            return $"红冰的爪先到期，去{(assignment == CrystallizeTimeAssignment.IceWest ? "西" : "东")}侧接第一次龙头，同时放冰，随后让出地面圈。";
        if (assignment is CrystallizeTimeAssignment.AeroWest or CrystallizeTimeAssignment.AeroEast)
        {
            bool west = assignment == CrystallizeTimeAssignment.AeroWest;
            string water = west != state.SlowNorthwest ? "和蓝水组分摊" : "和蓝水组拉开";
            return $"红风去{(west ? "西南" : "东南")}，{water}。让红冰先消爪，放风后接第二次龙头消爪。";
        }
        var side = assignment is CrystallizeTimeAssignment.Eruption or CrystallizeTimeAssignment.Ice ? "西" : "东";
        var source = assignment is CrystallizeTimeAssignment.Eruption or CrystallizeTimeAssignment.Darkness ? "红冰" : "红风";
        var duty = assignment switch
        {
            CrystallizeTimeAssignment.Eruption => $"蓝火去{slow}慢沙漏单独放地火",
            CrystallizeTimeAssignment.Ice => $"蓝冰去{opposite}慢沙漏，分摊水后和队友贴紧躲月环",
            CrystallizeTimeAssignment.Darkness => $"蓝暗去{opposite}慢沙漏，先分摊水，击退后再分摊暗",
            _ => $"蓝水去{opposite}慢沙漏，和蓝暗、蓝冰、同侧红风四人分摊"
        };
        return $"{duty}。随后踩{side}侧{source}留下的圈消牙。";
    }

    private bool IsWestOfPair(PartyRole role) => Priority.First(r => state.Debuff(r) == state.Debuff(role)) == role;

    private PartyRole RoleOf(CrystallizeTimeAssignment assignment) => assignments.First(a => a.Value == assignment).Key;

    private IEnumerable<SimCharacter> Bots() => world.Party.ActiveMembers().Where(world.Party.IsBotDriven).ToList();

    private void FollowRoute(IReadOnlyDictionary<CrystallizeTimeAssignment, CrystallizeTimeDestination> route, float? arriveBy = null)
    {
        foreach (var (assignment, destination) in route)
        {
            var role = RoleOf(assignment);
            puddleTargets.Remove(role);
            if (role == world.Party.PlayerRole)
            {
                teachingPuddle = destination.Puddle;
                if (teachingPuddle == null) world.Teaching.Point(role, destination.Position);
                else world.Teaching.ClearPoint();
            }
            if (world.Party.Get(role) is not { } bot || !bot.IsAlive() || !world.Party.IsBotDriven(bot)) continue;
            if (destination.Puddle is { } source)
            {
                CancelPendingMove(role);
                puddleTargets[role] = source;
            }
            else
            {
                var leaveNoSoonerThan = knockedByAero.Contains(role) ? AeroKnockbackEndsAt : 0f;
                MoveLeavingAsLateAsPossible(bot, role, destination.Position, arriveBy, leaveNoSoonerThan);
            }
        }
    }

    private void MoveEveryBot(Func<PartyRole, Vector3> spot, float arriveBy)
    {
        teachingPuddle = null;
        if (world.Teaching.Enabled && world.Party.Player is { } player) world.Teaching.Point(player.Role, spot(player.Role));
        puddleTargets.Clear();
        foreach (var bot in Bots())
        {
            var role = ((ISimPartyMember)bot).Role;
            MoveLeavingAsLateAsPossible(bot, role, spot(role), arriveBy);
        }
    }

    private void MoveLeavingAsLateAsPossible(SimCharacter bot, PartyRole role, Vector3 destination, float? arriveBy, float leaveNoSoonerThan = 0f)
    {
        // Aero projects small errors in the pre-knockback bait into a different landing point.
        var walk = Vector2.Distance(new Vector2(bot.Position.X, bot.Position.Z), new Vector2(destination.X, destination.Z)) / RunSpeed;
        var leaveAt = MathF.Max(leaveNoSoonerThan, arriveBy is { } deadline ? deadline - ArrivalMargin - walk : 0f);
        var order = CancelPendingMove(role);
        if (leaveAt <= elapsed)
        {
            bot.MovePreciselyTo(destination, RunSpeed);
            return;
        }
        world.Events.Add(leaveAt - elapsed, () =>
        {
            if (moveOrders[role] == order && bot.IsAlive()) bot.MovePreciselyTo(destination, RunSpeed);
        });
    }

    private void MoveNow(SimCharacter bot, PartyRole role, Vector3 destination)
    {
        if (bot is SimPlayer)
        {
            teachingPuddle = null;
            world.Teaching.Point(role, destination);
            if (!world.Party.IsBotDriven(bot)) return;
        }
        CancelPendingMove(role);
        bot.MoveTo(destination, RunSpeed);
    }

    private int CancelPendingMove(PartyRole role) => moveOrders[role] = moveOrders.GetValueOrDefault(role) + 1;

    private void RememberWhoAeroKnocksBack()
    {
        var aeros = state.Holders(CrystallizeDebuff.RedAero).Select(world.Party.Get).OfType<SimCharacter>().ToList();
        foreach (var member in world.Party.ActiveMembers())
            if (member is ISimPartyMember slot && aeros.Any(a => a != member && Vector3.Distance(a.Position, member.Position) <= 15f))
                knockedByAero.Add(slot.Role);
    }

    private void ReactToClawCaught(SimCharacter bot, PartyRole role)
    {
        var holds = bot.HasStatus(StatusId.Wyrmclaw);
        if (holds) { holdingClaw.Add(role); return; }
        if (!holdingClaw.Remove(role) || state.Debuff(role) != CrystallizeDebuff.RedAero) return;
        var escape = state.East ? POST_EARLY_SOAK_E : POST_EARLY_SOAK_W;
        MoveNow(bot, role, escape[assignments[role]].Position);
    }

    private void ReactToFangCleansed(SimCharacter bot, PartyRole role)
    {
        var holds = bot.HasStatus(StatusId.Wyrmfang);
        if (holds) { holdingFang.Add(role); return; }
        if (!holdingFang.Remove(role) || elapsed >= StopCleansingAt) return;
        puddleTargets.Remove(role);
        if (AfterCleanse.TryGetValue(assignments[role], out var next)) MoveNow(bot, role, next.Position);
    }

    private IReadOnlyDictionary<CrystallizeTimeAssignment, CrystallizeTimeDestination> AfterCleanse => state.Corner switch
    {
        CrystallizeCorner.NW => POST_SOAK_TARGET_NW,
        CrystallizeCorner.NE => POST_SOAK_TARGET_NE,
        CrystallizeCorner.SE => POST_SOAK_TARGET_SE,
        _ => POST_SOAK_TARGET_SW,
    };

    private void ChasePuddles()
    {
        foreach (var (role, source) in puddleTargets)
            if (world.Party.Get(role) is { } bot && bot.IsAlive()
                && state.DragonPuddles.TryGetValue(RoleOf(source), out var puddle))
                bot.MoveTo(puddle, RunSpeed);
    }

    private Vector3 Relative(float right, float forward) => new Vector3(right, 0, -forward) * (state.North ? 1 : -1);

    private int FirstWaveSide => state.East == state.North ? 1 : -1;

    private string RewindInstruction(PartyRole role, bool resistFirst)
    {
        if (resistFirst)
            return role switch
            {
                PartyRole.MainTank => "双坦在前引圣翼，你在左前记录，开大减伤。",
                PartyRole.OffTank => "双坦在前引圣翼，你在右前记录，开大减伤。",
                _ => "双坦在前引圣翼，你在人群中线、双坦身后记录回返。"
            };

        var first = FirstWaveSide;
        return $"没有职业防击退，向第一组地火起点{(state.East ? " B" : " D")} 偏移，留出两次击退的距离。" +
            (!role.IsTank() ? "在两坦之间抱团记录。" :
                (role == PartyRole.MainTank ? -1 : 1) == first ? "你靠第一组地火起点记录，引圣翼。" :
                "你靠第二组地火起点记录，引圣翼。");
    }

    private Vector3 RewindSpot(PartyRole role, bool resistFirst)
    {
        var side = (int)role % 2 == 0 ? -1 : 1;
        var first = FirstWaveSide;
        var nearFirst = side == first;
        if (resistFirst)
            return Relative(side * (role.IsTank() ? 6 : .3f), (role.IsTank() ? 8.5f : 3.5f) + (nearFirst ? -.25f : .25f));

        if (role.IsTank()) return nearFirst ? Relative(first * 11.5f, 5.8f) : Relative(first * 7.5f, 13.5f);
        return Relative(first * 8.5f + side * .3f, nearFirst ? 7.85f : 9.15f);
    }

    private Vector3 SpiritTakerSpread(PartyRole role)
    {
        var side = (int)role % 2 == 0 ? -1 : 1;
        return role switch
        {
            PartyRole.MainTank or PartyRole.OffTank => Relative(side * 9.5f, 15.6f),
            PartyRole.PhysRangedDps or PartyRole.CasterDps => Relative(side * 11.5f, 8),
            PartyRole.RegenHealer or PartyRole.ShieldHealer => Relative(side * 5.6f, 2),
            _ => Relative(side * 7.5f, -5),
        };
    }

    private static Vector3 AkhMornSpot(PartyRole role) => new(role == PartyRole.MainTank ? -4.6f : 4.6f, 0, 0);
}
