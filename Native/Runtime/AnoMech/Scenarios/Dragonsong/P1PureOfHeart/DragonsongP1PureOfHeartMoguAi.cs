using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P1PureOfHeart.DragonsongP1PureOfHeartState;

namespace AnoMech.Scenarios.Dragonsong.P1PureOfHeart;

// CN party-finder Mogu (莫古力) Pure of Heart (frames P1 09m52s-11m14s; the guide's board is drawn
// rotated 180°): healers, ranged, melee, then tanks step up on Ser Charibert's east side (2y; the rest
// wait 8y north) so the cones point away from the group. Healers and ranged drop Skyblind west of the
// group, melee and tanks behind Ser Charibert, and each pair is back before its puddle goes off; a pair
// reaches its drop spot after the previous pair's puddle there has gone off.
public sealed class DragonsongP1PureOfHeartMoguAi(float waitingDistance = 8f, Vector3? finalGatheringSpot = null) : IScenarioAi<DragonsongP1PureOfHeartState>
{
    public string Name => "国服 · 莫古力";
    public string Group => "CN";

    // 2y east of Ser Charibert, 22° either side, so neither stands in the other's 15° cone.
    private static readonly Vector3[] BaitSpots = [Charibert + Bearing(68f, 2f), Charibert + Bearing(112f, 2f)];
    // Waves 1-2 (healers, ranged) west of the group, 7y+ from Ser Charibert; waves 3-4 (melee, tanks)
    // behind him to the southwest: 3.8y+ from him (the next pair stands at 2y), 4.3y+ from the bait
    // spots, 5y between partners. All within the 9y prison.
    private static readonly Vector3[][] DropSpots =
    [
        [PrisonCenter + Bearing(250f, 7.5f), PrisonCenter + Bearing(300f, 7.5f)],
        [PrisonCenter + Bearing(250f, 7.5f), PrisonCenter + Bearing(300f, 7.5f)],
        [Charibert + new Vector3(-1.5f, 0, 3.5f), Charibert + new Vector3(-5.5f, 0, 0.5f)],
        [Charibert + new Vector3(-1.5f, 0, 3.5f), Charibert + new Vector3(-5.5f, 0, 0.5f)],
    ];

    private DragonsongP1PureOfHeartState state = null!;

    public void Run(DragonsongP1PureOfHeartState stateParam, SimWorld world)
    {
        state = stateParam;
        var ai = new AiManager(world);
        var fight = DragonsongFight.Of(world);
        var firstPrison = fight is { Phase: "P1.5", SourceOwnsActions: true, SourceOwnsP1Support: true };
        var staggerDrops = firstPrison || finalGatheringSpot.HasValue && fight != null;
        var waiting = Charibert + new Vector3(0, 0, firstPrison ? -3.5f : -waitingDistance);
        ai.Move(PrisonAt + 1.5f, () => All(waiting));
        for (var wave = 0; wave < BrightwingWaves; wave++)
        {
            var w = wave;
            var at = BrightwingAt(w);
            ai.Move(at - 3.5f, () => Pair(w, BaitSpots), jitter: 0.1f, arrivalTime: staggerDrops ? at - 1.8f : at - 0.4f);
            var sharedDrop = staggerDrops && w % 2 == 1;
            var rescueRanged = w == 1 && fight is { Phase: "P4.5", SourceOwnsActions: true, SourceOwnsP1Support: true };
            if (rescueRanged)
            {
                var clear = BaitSpots.Zip(DropSpots[w], (bait, drop) => Vector3.Lerp(bait, drop, .42f)).ToArray();
                ai.Move(at + .2f, () => Pair(w, clear), jitter: 0f, precise: true);
            }
            ai.Move(at + (sharedDrop ? 3f : .2f), () => Pair(w, DropSpots[w]), jitter: .1f,
                arrivalTime: rescueRanged ? null : at + (sharedDrop ? 5f : staggerDrops ? 3.5f : 5f));
            var returnSpot = w == BrightwingWaves - 1 ? finalGatheringSpot ?? waiting : waiting;
            ai.Move(at + 5.6f, () => Pair(w, [returnSpot, returnSpot]), arrivalTime: staggerDrops ? null : at + 7.5f);
        }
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
