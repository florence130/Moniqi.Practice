using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P4Eyes.DragonsongP4EyesState;

namespace AnoMech.Scenarios.Dragonsong.P4Eyes;

public sealed class DragonsongP4EyesMoguAi : IScenarioAi<DragonsongP4EyesState>
{
    public string Name => "国服 · 莫古力";
    public string Group => "CN";

    private static readonly PartyRole[] InitialSlots = [PartyRole.MainTank, PartyRole.OffTank, PartyRole.RegenHealer, PartyRole.ShieldHealer];

    private static readonly Dictionary<PartyRole, Vector3> Wait = new()
    {
        [PartyRole.MainTank] = new(-5, 0, -5), [PartyRole.OffTank] = new(5, 0, -5),
        [PartyRole.RegenHealer] = new(-5, 0, 5), [PartyRole.ShieldHealer] = new(5, 0, 5),
        [PartyRole.MeleeDpsA] = new(-5, 0, -1.5f), [PartyRole.MeleeDpsB] = new(-5, 0, 1.5f),
        [PartyRole.PhysRangedDps] = new(5, 0, -1.5f), [PartyRole.CasterDps] = new(5, 0, 1.5f),
    };
    private static readonly Dictionary<PartyRole, Vector3> YellowPop = new()
    {
        [PartyRole.MeleeDpsA] = new(-16, 0, -.7f), [PartyRole.MeleeDpsB] = new(-16, 0, .7f),
        [PartyRole.PhysRangedDps] = new(16, 0, -.7f), [PartyRole.CasterDps] = new(16, 0, .7f),
    };
    private static readonly Dictionary<PartyRole, PartyRole> Partner = new()
    {
        [PartyRole.MeleeDpsA] = PartyRole.MainTank, [PartyRole.MeleeDpsB] = PartyRole.RegenHealer,
        [PartyRole.PhysRangedDps] = PartyRole.OffTank, [PartyRole.CasterDps] = PartyRole.ShieldHealer,
    };
    private static readonly Dictionary<PartyRole, Vector3> BluePop = new()
    {
        [PartyRole.MainTank] = new(-9.3f, 0, -6.3f), [PartyRole.OffTank] = new(9.3f, 0, -6.3f),
        [PartyRole.RegenHealer] = new(-9.3f, 0, 6.3f), [PartyRole.ShieldHealer] = new(9.3f, 0, 6.3f),
    };
    // Around the blue eye: 1 north-west, 2 north-east, 3 south-east, 4 south-west.
    private static readonly Vector3[] Slots = [new(-14.5f, 0, -4.5f), new(-5.5f, 0, -4.5f), new(-5.5f, 0, 4.5f), new(-14.5f, 0, 4.5f)];

    private DragonsongP4EyesState state = null!;
    private SimWorld world = null!;

    public void Run(DragonsongP4EyesState stateParam, SimWorld worldParam)
    {
        state = stateParam;
        world = worldParam;
        var ai = new AiManager(world);
        var phaseStart = world.Events.Elapsed;
        world.Teaching.Explain(0, DragonsongEyeSouls.ReleaseAt, "双龙眼 · 集合", "承接盟友的增益。", _ => "全员在 C 点集合。");
        world.Teaching.Explain(DragonsongEyeSouls.ReleaseAt + .3f, ColorsAt - DragonsongEyeSouls.ReleaseAt - .3f,
            "双龙眼 · 两列站位", "面向北方，按从北到南的顺序排队。",
            role => Wait[role].X < 0 ? "西列从北到南为 MT、D1、D2、H1。" : "东列从北到南为 ST、D3、D4、H2。", role => Wait[role]);
        ai.Move(0f, () => ByRole(_ => DragonsongEyeSouls.Stack), sprint: true);
        ai.Move(DragonsongEyeSouls.ReleaseAt + .3f, () => ByRole(role => Wait[role]), jitter: 0, precise: true);
        ScheduleOrbs(ai, phaseStart);
        world.Teaching.Explain(BlueBurstAt, DiveAt[0] - BlueBurstAt, "幻象冲 · 站位", "以蓝眼为中心，左上起顺时针为 1 到 4 号位。",
            role => role.IsDps() ? "蓝线在蓝眼中心集合，等第一轮幻象冲落地。" : $"红线去蓝眼 {Array.IndexOf(InitialSlots, role) + 1} 号位。",
            role => role.IsDps() ? DragonsongP4EyesScenario.BlueEye : Slots[Array.IndexOf(InitialSlots, role)]);
        for (var wave = 0; wave < 3; wave++)
        {
            var w = wave;
            world.Events.Add(DiveAt[w] + .25f, () => StartDiveSwap(ai, w, phaseStart));
        }

        // Once the fourth dive has landed, a surviving eye can still finish its raidwide.
        // Stack on the inner edge of the lower-HP eye so melee can help end its cast.
        ai.Move(DiveAt[^1] + 1.25f, () =>
        {
            var eye = FocusEye();
            return ByRole(_ => eye == null ? null : InnerEyePosition(eye));
        });
        ai.Move(SteepInRageAt - 4f, () =>
        {
            var eye = FocusEye();
            return ByRole(_ => eye == null ? new Vector3(0, 0, 2) : InnerEyePosition(eye));
        });
        ai.Move(SteepInRageAt + 1.5f, () =>
        {
            var eye = FocusEye();
            return ByRole(_ => eye == null ? null : InnerEyePosition(eye));
        });
    }

    private SimEnemy? FocusEye() => DragonsongFight.Of(world) is { Phase: "P4", SourceOwnsActions: true,
            SourceOwnsP1Support: true, Progression.IsCurrent: true }
        ? world.Children.OfType<SimEnemy>().Where(eye => eye.IsAlive() && eye.Targetable && DragonsongPhaseActors.Owns(world, eye) &&
            eye.BNpcBaseId is BNpcBaseId.LeftEye or BNpcBaseId.RightEye).OrderBy(eye => eye.Health).FirstOrDefault()
        : null;

    internal static Vector3 InnerEyePosition(SimEnemy eye)
    {
        var towardCenter = -Vector3.Normalize(eye.Position);
        return eye.Position + towardCenter * Math.Min(eye.Position.Length(), eye.HitboxRadius + 1.5f);
    }

    private bool IsRed(PartyRole role) => world.Party.Get(role)?.HasStatus(StatusId.Clawbound) == true;

    private bool IsBlue(PartyRole role) => world.Party.Get(role)?.HasStatus(StatusId.Fangbound) == true;

    private void ScheduleOrbs(AiManager ai, float phaseStart)
    {
        const float approachYellowAt = ColorsAt + 2.5f;
        var destinations = new Dictionary<PartyRole, Vector3>(Wait);
        var departed = new HashSet<PartyRole>();
        bool WrongColour(PartyRole role) => role.IsDps() ? IsBlue(role) : IsRed(role);
        bool YellowPopped(PartyRole role) => state.PoppedYellowOrbs.Contains(YellowOrbX[Wait[role].X < 0 ? 0 : 1]);
        bool SideCleared(int slot) => state.PoppedBlueOrbs.Contains(BlueOrbs[slot]) &&
            state.PoppedBlueOrbs.Contains(BlueOrbs[slot ^ 2]);
        world.Teaching.Explain(ColorsAt, approachYellowAt - ColorsAt, "双龙眼 · 初始连线", "DPS 拿红线，坦克和治疗拿蓝线。",
            role => WrongColour(role) ? "去场中换色，确认颜色改变后回到原位。" : "颜色正确，在本列原位等待。",
            role => WrongColour(role) ? Vector3.Zero : Wait[role]);
        world.Teaching.Explain(approachYellowAt, YellowReadyAt - approachYellowAt, "双龙眼 · 黄球", "黄球变大两次后，两名红线 DPS 一起撞球。",
            role => WrongColour(role) ? "先在场中完成换色。" : !role.IsDps() ? "原位等本组黄球炸开，再去接红线。" :
                Wait[role].X < 0 ? "D1、D2 一起分摊西侧黄球。" : "D3、D4 一起分摊东侧黄球。", role => destinations[role]);
        world.Teaching.Explain(YellowReadyAt, BlueBurstAt - YellowReadyAt, "双龙眼 · 交接与蓝球", "DPS 在黄球处等本组坦克和治疗接线。北坦南奶，各撞一个蓝球。",
            role =>
            {
                if (!YellowPopped(role)) return role.IsDps() ? "两名红线 DPS 一起撞黄球。" : "等本组黄球炸开。";
                if (role.IsDps()) return IsRed(role) ? "留在黄球处，等本组坦克和治疗来换色。" : "拿到蓝线，避开蓝球爆炸后去蓝眼集合。";
                if (departed.Contains(role)) return $"去蓝眼 {Array.IndexOf(InitialSlots, role) + 1} 号位。";
                if (IsBlue(role)) return "去本组黄球处找 DPS 接红线。";
                return role.IsTank() ? "单独撞本侧北方蓝球。" : "单独撞本侧南方蓝球。";
            }, role => destinations[role]);

        void Observe()
        {
            var elapsed = world.Events.Elapsed - phaseStart;
            var changes = new Dictionary<PartyRole, Vector3>();
            void Go(PartyRole role, Vector3 target)
            {
                if (destinations[role] == target) return;
                destinations[role] = changes[role] = target;
            }
            foreach (var (dps, support) in Partner)
            {
                if (!YellowPopped(dps))
                {
                    Go(support, WrongColour(support) ? Vector3.Zero : Wait[support]);
                    Go(dps, WrongColour(dps) ? Vector3.Zero : elapsed < approachYellowAt ? Wait[dps] : YellowPop[dps]);
                    continue;
                }
                var slot = Array.IndexOf(InitialSlots, support);
                if (state.PoppedBlueOrbs.Contains(BlueOrbs[slot]) && elapsed >= BlueReadyAt + 1.1f)
                {
                    departed.Add(support);
                    Go(support, Slots[slot]);
                    if (IsBlue(dps) && SideCleared(slot)) Go(dps, DragonsongP4EyesScenario.BlueEye);
                }
                else Go(support, IsRed(support) ? BluePop[support] : YellowPop[dps]);
            }
            if (changes.Count > 0)
                ai.Move(0, () => ByRole(role => changes.TryGetValue(role, out var at) ? at : null),
                    jitter: 0, sprint: elapsed < approachYellowAt, precise: true);
            if (departed.Count < InitialSlots.Length && elapsed < BlueBurstAt)
                world.Events.Add(.125f, Observe);
        }
        world.Events.Add(ColorsAt + .15f, Observe);
    }

    private static int DiveSlot(Vector3 position) =>
        Enumerable.Range(0, Slots.Length).MinBy(i => Vector3.DistanceSquared(Slots[i], position));

    private void StartDiveSwap(AiManager ai, int wave, float phaseStart)
    {
        var incoming = wave switch
        {
            0 => [PartyRole.MeleeDpsA, PartyRole.MeleeDpsB],
            1 => [PartyRole.PhysRangedDps, PartyRole.CasterDps],
            _ => state.Dived[0].OrderBy(hit => DiveSlot(hit.Position)).Select(hit => hit.Role).ToArray(),
        };
        var hits = state.Dived[wave].OrderBy(hit => DiveSlot(hit.Position)).ToArray();
        var slots = hits.Select(hit => DiveSlot(hit.Position)).ToArray();
        if (incoming.Length != 2 || slots.Length != 2 || slots[0] == slots[1]) return;
        var outgoing = hits.Select(hit => hit.Role).ToArray();
        var exchanged = new HashSet<PartyRole>();
        Vector3? Destination(PartyRole role)
        {
            var index = Array.IndexOf(incoming, role);
            if (index >= 0) return hits[index].Position;
            if (exchanged.Contains(role) || IsBlue(role)) return DragonsongP4EyesScenario.BlueEye;
            var holder = Array.IndexOf(outgoing, role);
            return holder >= 0 ? hits[holder].Position : null;
        }
        world.Teaching.Explain(0, phaseStart + DiveAt[wave + 1] - world.Events.Elapsed, $"幻象冲 · 第 {wave + 1} 轮换位",
            "被冲的人留在原位，确认换成蓝线后回蓝眼。", role =>
            {
                var i = Array.IndexOf(incoming, role);
                if (i >= 0) return IsRed(role) ? $"留在 {slots[i] + 1} 号位。" :
                    $"从{(i == 0 ? " 1 号位顺时针" : " 4 号位逆时针")}数，去 {slots[i] + 1} 号位接红线。";
                if (outgoing.Contains(role) && IsRed(role)) return "留在原位等人接红线，换成蓝线后回蓝眼。";
                return IsRed(role) ? "保持外圈位置。" : "在蓝眼中心集合。";
            }, Destination);
        ai.Move(0, () => ByRole(role => incoming.Contains(role) ? Destination(role) : null),
            jitter: 0f, sprint: true, precise: true);

        // A predicted arrival can precede the actual swap. A still-red holder returning to the blue eye
        // can pass red to a pierced player in the stack. Release each pair only after both colours change.
        void CheckHandoff()
        {
            var returning = new List<PartyRole>(2);
            for (var i = 0; i < slots.Length; i++)
            {
                if (exchanged.Contains(outgoing[i]) || !IsRed(incoming[i]) ||
                    !IsBlue(outgoing[i])) continue;
                exchanged.Add(outgoing[i]);
                returning.Add(outgoing[i]);
            }
            if (returning.Count > 0)
                ai.Move(0, () => ByRole(role => returning.Contains(role) ? DragonsongP4EyesScenario.BlueEye : null), jitter: .2f);
            if (exchanged.Count < 2 &&
                world.Events.Elapsed + .125f < phaseStart + DiveAt[wave + 1])
                world.Events.Add(.125f, CheckHandoff);
        }
        world.Events.Add(.125f, CheckHandoff);
    }

    private static IAiMove ByRole(Func<PartyRole, Vector3?> at)
        => AiMove.Create(Enum.GetValues<PartyRole>().Select(role => at(role) is { } p ? new Vector2(p.X, p.Z) : (Vector2?)null).ToArray()).NaturalOrder();
}
