using System.Numerics;
using AnoMech.Core.Game.Ai;

namespace AnoMech.Scenarios.Umad.P4KefkaSays;

internal sealed class KefkaElements
{
    internal static readonly KefkaElements Standalone = new(12f, -12f, 1f);
    internal static readonly KefkaElements FullPhase = new(10.5f, 10.5f, 1.5f);

    private readonly Vector2?[] cardinals;
    private readonly float nudge;
    private readonly float soloNudge;

    private KefkaElements(float radius, float supportSoloX, float blizzardNudge)
    {
        cardinals =
        [
            new(0f, -radius), new(0f, -radius), new(0f, -radius), new(supportSoloX, 0f),
            new(0f, radius), new(0f, radius), new(0f, radius), new(-supportSoloX, 0f)
        ];
        nudge = blizzardNudge;
        soloNudge = supportSoloX < 0 ? nudge : -nudge;
    }

    internal IAiMove Arrange(RoleList roles, bool isTrue, MysteryCast? blizzard = null)
    {
        var move = AiMove.Create(cardinals).Assignments([
            roles[0], roles[1], roles[isTrue ? 3 : 2], roles[isTrue ? 2 : 3],
            roles[4], roles[5], roles[isTrue ? 7 : 6], roles[isTrue ? 6 : 7]
        ]);
        if (blizzard == null) return move;
        var direction = blizzard.BlizzardOffset == 0 ? 1f : -1f;
        return move.ApplyPositions(positions =>
        {
            for (var i = 0; i < 3; i++)
            {
                positions.AddX(i, direction * nudge);
                positions.AddX(i + 4, -direction * nudge);
            }
            positions.AddY(3, direction * soloNudge);
            positions.AddY(7, -direction * soloNudge);
        });
    }
}
