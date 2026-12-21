using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P1PureOfHeart.DragonsongP1PureOfHeartState;

namespace AnoMech.Scenarios.Dragonsong.P1PureOfHeart;

public sealed class DragonsongP1PureOfHeartMoguAi(Vector3? finalGatheringSpot = null) : IScenarioAi<DragonsongP1PureOfHeartState>
{
    public string Name => "国服 · 莫古力";
    public string Group => "CN";

    private static readonly Vector3[] Behind = [Charibert + Bearing(248f, 2f), Charibert + Bearing(292f, 2f)];
    private static readonly Vector3[] InFront = [Charibert + Bearing(112f, 2f), Charibert + Bearing(68f, 2f)];
    private static readonly Vector3[] Drop =
    [
        PrisonCenter + new Vector3(-6.2f, 0, -2.3f), PrisonCenter + new Vector3(6.2f, 0, -2.3f),
        Charibert + new Vector3(-4.8f, 0, .3f), Charibert + new Vector3(4.8f, 0, .3f)
    ];
    private static readonly string[] DropNames = ["人群右侧", "人群左侧", "沙里贝尔背后", "沙里贝尔正面"];

    private DragonsongP1PureOfHeartState state = null!;

    public void Run(DragonsongP1PureOfHeartState stateParam, SimWorld world)
    {
        state = stateParam;
        var ai = new AiManager(world);
        var fight = DragonsongFight.Of(world);
        var firstPrison = fight is { Phase: "P1.5", SourceOwnsActions: true, SourceOwnsP1Support: true };
        var waiting = firstPrison || state.Rescue && fight != null ? Charibert - Vector3.UnitZ * 3.5f : PrisonCenter;
        const float gatherBy = 8f;
        bool CanFinishSuccor(SimCharacter member) => firstPrison &&
            member is SimPartyNpc { ClassJob: 28, Casting.ActionId: 186 } &&
            world.Party.CastRemainingForNavigation(member) > 0 &&
            Vector3.Distance(DragonsongHelpers.Flat(member.Position), PrisonCenter) < PrisonRadius;
        ai.Move(PrisonAt + 1.5f, () => All(waiting), arrivalTime: gatherBy,
            useArrivalTime: CanFinishSuccor, castWindowEnd: _ => gatherBy);
        for (var wave = 0; wave < BrightwingWaves; wave++)
        {
            var w = wave;
            var at = state.WingAt(w);
            var bait = w % 2 == 0 ? Behind : InFront;
            var returnSpot = w == BrightwingWaves - 1 ? finalGatheringSpot ?? waiting : waiting;
            var drop = Drop[w];
            var release = world.Events.Elapsed + at;
            var (first, second) = state.BaitPairs[w];
            bool DroppingPrevious(PartyRole role) => w > 0 &&
                (role == state.BaitPairs[w - 1].Item1 || role == state.BaitPairs[w - 1].Item2) &&
                world.Party.Get(role)?.HasStatus(StatusId.Skyblind) == true;
            var until = w + 1 < BrightwingWaves ? state.WingAt(w + 1) - 3.5f : at + 5.65f;
            world.Teaching.Explain(at - 3.5f, until - at + 3.5f, $"光翼闪 · 第 {w + 1} 轮", "面向沙里贝尔，最近的两人分开诱导扇形，判定后叠放刻印。",
                role =>
                {
                    if (DroppingPrevious(role)) return $"在{DropNames[w - 1]}叠放刻印，黄圈出现后回人群。";
                    if (role != first && role != second) return "在牢狱内集合，给诱导组让出近身位置。";
                    if (world.Events.Elapsed < release) return $"靠近沙里贝尔{(w % 2 == 0 ? "背后" : "正面")}，两人拉开诱导。";
                    return $"去{DropNames[w]}叠放刻印，黄圈出现后回人群。";
                },
                role => DroppingPrevious(role) ? Drop[w - 1] : role != first && role != second ? waiting :
                    world.Events.Elapsed >= release ? drop : bait[role == first ? 0 : 1]);
            ai.Move(at - 3.5f, () => Pair(w, bait), jitter: 0, arrivalTime: at - 1.8f, precise: true);
            ai.Move(at + .2f, () => Pair(w, [drop, drop]), jitter: 0, precise: true, casterArrivalTime: at + 4f);
            bool ReadyToReturn(PartyRole role) => (role == first || role == second) &&
                world.Party.Get(role)?.HasStatus(StatusId.Skyblind) == false;
            ai.Move(at + 5.65f, () => ByRole(role => ReadyToReturn(role) ? returnSpot : null), jitter: 0, precise: true);
            world.Events.Add(at + 5.65f, () =>
            {
                foreach (var role in new[] { first, second })
                {
                    if (world.Party.Get(role) is not { } member || member.FindStatus(StatusId.Skyblind) is not { } mark) continue;
                    var life = member.LifeRevision;
                    void WaitForDrop()
                    {
                        if (member.LifeRevision != life || !member.IsAlive() || !ReferenceEquals(world.Party.Get(role), member)) return;
                        if (ReferenceEquals(member.FindStatus(StatusId.Skyblind), mark))
                            world.Events.Add(Math.Clamp(mark.RemainingTime, .05f, .25f), WaitForDrop);
                        else if (ReadyToReturn(role))
                            ai.Move(0, () => AiMove.Single(role, new Vector2(returnSpot.X, returnSpot.Z)), jitter: 0, precise: true);
                    }
                    WaitForDrop();
                }
            });
        }
        if (finalGatheringSpot is { } gather)
            ai.Move(40.5f, () => ByRole(role => world.Party.Get(role)?.HasStatus(StatusId.Skyblind) == true ? null : gather),
                jitter: .1f, casterArrivalTime: 44f);
    }

    private IAiMove Pair(int wave, Vector3[] spots)
    {
        var (first, second) = state.BaitPairs[wave];
        return ByRole(role => role == first ? spots[0] : role == second ? spots[1] : null);
    }

    private static IAiMove All(Vector3 at) => ByRole(_ => at);

    private static IAiMove ByRole(Func<PartyRole, Vector3?> at)
        => AiMove.Create(Enum.GetValues<PartyRole>().Select(role => at(role) is { } p ? new Vector2(p.X, p.Z) : (Vector2?)null).ToArray()).NaturalOrder();
}
