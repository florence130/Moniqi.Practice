using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.Encounter;
using static AnoMech.Scenarios.Fru.P3UltimateRelativity.FruP3UltimateRelativityState;

namespace AnoMech.Scenarios.Fru.P3UltimateRelativity;

public sealed class FruP3UltimateRelativityAi : IScenarioAi<FruP3UltimateRelativityState>
{
    public string Name => "国服 · 黄灯基准";
    public string Group => "CN";

    private const float S = 1f / 2.358f;

    private static readonly PartyRole[] DpsPriority = [PartyRole.MeleeDpsA, PartyRole.MeleeDpsB, PartyRole.PhysRangedDps, PartyRole.CasterDps];
    private static readonly PartyRole[] SupportPriority = [PartyRole.MainTank, PartyRole.OffTank, PartyRole.RegenHealer, PartyRole.ShieldHealer];

    private FruP3UltimateRelativityState state = null!;

    public void Run(FruP3UltimateRelativityState stateParam, SimWorld world)
    {
        state = stateParam;
        var ai = new AiManager(world);
        world.Teaching.Explain(AssignAt, 15f - AssignAt, "时间压缩 · 绝", "按黄灯基准和火冰计时分配沙漏。", role =>
            role == state.IceHolder ? "你有冰点名，不用出人群放火。等沙漏连线确定方向。" :
            $"你是第 {FireWave(state.Debuff(role)) + 1} 轮火，计时结束前要离开人群。先看沙漏连线。");
        const float returnToCenter = 49.1f;
        world.Teaching.Explain(15f, returnToCenter - 15f, "时间压缩 · 沙漏", "单独的黄线沙漏当 12 点，各自引导最近的激光。", role =>
        {
            int clock = Clock(role);
            int wave = FireWave(state.Debuff(role));
            string timer = wave switch { 0 => "短", 1 => "中", _ => "长" };
            string duty = role == state.IceHolder ? $"你是冰点名，按{timer}火位处理" : $"你是{timer}火，第 {wave + 1} 轮向外放火";
            var local = (clock + 4) % 8;
            string[] bearings = ["正上", "右上", "正右", "右下", "正下", "左下", "正左", "左上"];
            var save = state.DarkEruption(role) ? "第一次激光前在灯下偏内记录分散圈" :
                state.DarkWater(role) ? "第一次激光前在中间记录水分摊" : "第二次激光前在中间记录眼睛";
            return $"单黄灯在{FruConstants.OctantName(state.North + 4)}，当 12 点。{duty}，站{bearings[local]}（{FruConstants.OctantName(clock + state.North)}）。" +
                $"第 {Wave(clock) + 1} 轮贴沙漏引激光。{save}。";
        });
        world.Teaching.Explain(returnToCenter, StunAt - returnToCenter, "时间压缩 · 回中背对",
            "第三轮激光锁定后回中，眩晕前朝外。", role =>
                $"回中后面向{FruConstants.OctantName(Clock(role) + state.North)}，保持朝外，等待回返。");
        // A distinct lesson retires the center waypoint during Return. A live marker here
        // would direct the four spread holders back into the party before their circles hit.
        world.Teaching.Explain(StunAt, StunEndAt - StunAt, "时间压缩 · 回返判定",
            "回到各自记录点后，四人分散，另四人分摊水。", role =>
                state.DarkEruption(role) ? "回到外侧记录点单独放分散圈，炸完再集合。" :
                state.DarkWater(role) ? "回到场中记录点，和三个眼睛点名一起分摊水。" :
                "回到场中记录点，保持朝外，和水点名一起分摊。");
        ai.Move(1f, () => ByRole(CenterSpot), arrivalTime: AssignAt,
            useArrivalTime: member => FruPositioning.CanTimeRecordedCast(world, member),
            castWindowEnd: member => FruPositioning.CanTimeRecordedCast(world, member) ? AssignAt : null);
        ai.Move(19.2f, () => ByRole(role => FireSpot(role, 0)), arrivalTime: FireAt(0));
        MoveAfterFire(ai, 0, 23.9f, ReturnAt(earlyReturn: true));
        LeaveLaserNowOthersArriveBy(ai, 28.6f, 0, role => FireSpot(role, 1, intermediate: true), arrivalTime: 30.6f);
        ai.Move(30.6f, () => ByRole(role => FireSpot(role, 1)), jitter: 0f, arrivalTime: FireAt(1));
        MoveAfterFire(ai, 1, 34f, ReturnAt(earlyReturn: false));
        LeaveLaserNowOthersArriveBy(ai, 38.7f, 1, role => FireSpot(role, 2), arrivalTime: FireAt(2));
        MoveAfterFire(ai, 2, 45f, LaserHitAt(2, 0));
        LeaveLaserNowOthersArriveBy(ai, returnToCenter, 2, CenterSpot, arrivalTime: 51f);
        const float faceAt = 51f;
        const float turnLead = 1f;
        world.Events.Add(faceAt - turnLead, () =>
        {
            foreach (var (role, member) in world.Party.FilledSlots())
            {
                if (!world.Party.IsBotDriven(member) || !member.IsAlive()) continue;
                var outward = Direction(role);
                var rotation = MathF.Atan2(outward.X, outward.Z);
                if (member is SimPlayer player) player.PrepareAiFacing(rotation, turnLead, StunAt - faceAt + .25f);
                else member.SimulatedWalk?.AssignFacing(rotation, world.Events.Elapsed + turnLead, StunAt - faceAt + .25f);
            }
        });
        world.Events.Add(faceAt, () => FaceOutwardForShadoweye(world));
        world.Events.Add(StunAt - .15f, () =>
        {
            if (world.Party.Player is { } player && world.Party.IsBotDriven(player))
                TurnPlayerOutward(player, .4f);
        });
        world.Events.Add(StunAt, () =>
        {
            if (world.Party.Player is { } player && world.Party.IsBotDriven(player))
                TurnPlayerOutward(player, .25f);
        });
        ai.Move(StunEndAt + 0.1f, () => ByRole(role => Direction(role) * 0.5f), arrivalTime: 59.2f);
    }

    private void MoveAfterFire(AiManager ai, int wave, float setupAt, float arriveBy)
    {
        bool ReturnNow(PartyRole role) => state.HasFire(role, wave) &&
            (role.IsTank() || role is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB);
        ai.Move(FireAt(wave) + .8f, () => ByRole(role => ReturnNow(role) ? BaitSpot(role, wave) : null), jitter: 0f, precise: true);
        ai.Move(setupAt, () => ByRole(role => ReturnNow(role) ? null : BaitSpot(role, wave)), jitter: 0f, precise: true, arrivalTime: arriveBy);
    }

    private void LeaveLaserNowOthersArriveBy(AiManager ai, float othersAt, int laserWave, Func<PartyRole, Vector3?> at, float arrivalTime)
    {
        // The first shot locks its direction and victims before damage is applied.
        // Give the baiter the full escape window, including the round trip for a remote seat.
        ai.Move(LaserHitAt(laserWave, 0) + .1f, () => ByRole(role => BaitedLaser(role, laserWave) ? at(role) : null), jitter: 0f, precise: true);
        ai.Move(othersAt, () => ByRole(role => BaitedLaser(role, laserWave) ? null : at(role)), jitter: 0f, precise: true, arrivalTime: arrivalTime);
    }

    private bool BaitedLaser(PartyRole role, int wave) => Wave(Clock(role)) == wave;

    private void FaceOutwardForShadoweye(SimWorld world)
    {
        foreach (var role in Enum.GetValues<PartyRole>())
            if (world.Party.Get(role) is { } member && member.IsAlive() && world.Party.IsBotDriven(member))
            {
                member.StopMoving();
                if (member is SimPlayer player) TurnPlayerOutward(player, StunAt - 51f + .25f);
                else member.Face(member.Position + Direction(role) * 100f);
            }
    }

    private void TurnPlayerOutward(SimPlayer player, float remaining)
    {
        if (!player.IsAlive() || player.MovementLocked || player.IsForcedMoving || player.ActorControl.Confused) return;
        var outward = Direction(player.Role);
        float rotation = MathF.Atan2(outward.X, outward.Z);
        player.PrepareAiFacing(rotation, 0f, remaining);
        if (player.HoldingAiFacing && MathF.Abs(MathF.IEEERemainder(player.Rotation - rotation, MathF.Tau)) > .01f)
            player.TurnTo(rotation);
    }

    private int Clock(PartyRole role)
    {
        var debuff = state.Debuff(role);
        return debuff switch
        {
            RelativityDebuff.ShortDps => IsWestOfPair(role, DpsPriority) ? 3 : 5,
            RelativityDebuff.ShortSupport => 0,
            RelativityDebuff.MediumDps => 6,
            RelativityDebuff.MediumSupport => 2,
            RelativityDebuff.LongSupport => IsWestOfPair(role, SupportPriority) ? 1 : 7,
            _ => 4,
        };
    }

    private bool IsWestOfPair(PartyRole role, PartyRole[] priority)
        => priority.First(r => state.Debuff(r) == state.Debuff(role)) == role;

    private Vector3 Direction(PartyRole role) => state.Direction(Clock(role));
    private Vector3 At(PartyRole role, float radius) => Direction(role) * radius;

    private Vector3 Bait(PartyRole role)
    {
        var direction = Direction(role);
        var tangent = new Vector3(-direction.Z, 0f, direction.X);
        return direction * (24.2f * S) + tangent * (state.Clockwise(Clock(role)) ? -1f : 1f) * (4.1f * S);
    }

    private Vector3? FireSpot(PartyRole role, int wave, bool intermediate = false)
    {
        return At(role, state.HasFire(role, wave) ? (intermediate ? 20.5f : 32.5f) * S : 3f * S);
    }

    private Vector3? BaitSpot(PartyRole role, int wave)
    {
        if (BaitedLaser(role, wave)) return Bait(role);
        if (wave == 0) return At(role, state.DarkEruption(role) ? 20.5f * S : 3f * S);
        if (wave == 1 && state.Debuff(role) is RelativityDebuff.MediumDps or RelativityDebuff.MediumSupport) return At(role, 10.25f * S);
        return At(role, 3f * S);
    }

    private Vector3? CenterSpot(PartyRole role) => At(role, 3f * S);

    private static IAiMove ByRole(Func<PartyRole, Vector3?> at)
        => AiMove.Create(Enum.GetValues<PartyRole>().Select(role => at(role) is { } p ? new Vector2(p.X, p.Z) : (Vector2?)null).ToArray()).NaturalOrder();
}
