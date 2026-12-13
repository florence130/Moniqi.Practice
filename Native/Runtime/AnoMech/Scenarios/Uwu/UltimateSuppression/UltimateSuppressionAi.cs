using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Uwu.UwuConstants;

namespace AnoMech.Scenarios.Uwu.UltimateSuppression;

public class UltimateSuppressionAi : IScenarioAi<UltimateSuppressionState>
{
    public string Name => "NAUR";

    private static readonly Placement West = new(new(-18.5f, 0, 0), Geometry.LookAtCenterRotation[DirectionEnum.W]);
    private UltimateSuppressionState state = null!;

    public void Run(UltimateSuppressionState state, SimWorld world)
    {
        this.state = state;

        var ai = new AiManager(world);

        ai.Move(5f, SuppressionStart, jitter: 0);
        ai.Move(15f, Eruptions1, jitter: 0);
        ai.Move(18.3f, Eruptions2, jitter: 0);
        ai.Move(18.8f, Eruptions3, jitter: 0);
        ai.Move(21f, Eruptions4);
        ai.Move(23.25f, FeatherRain1);
        ai.Move(23.6f, MainTankFollowsGaol);
        ai.Move(25.25f, FeatherRain2);
        ai.Move(27.05f, () => AiMove.Single(((ISimPartyMember)state.PlayerLightPillar!).Role, new(6, -5)));
        ai.Move(29.3f, () => AiMove.Single(((ISimPartyMember)state.PlayerLightPillar!).Role, new(6.25f, 0)));
        ai.Move(31f, () => AiMove.All(new(6.7f, 0)));
        ai.Move(33f, () => AiMove.Single(PartyRole.MainTank, new(-5, -7.5f)));
        ai.Move(33.25f, Landslide1);
        ai.Move(35.75f, Landslide2);
        ai.Move(42f, () => AiMove.All(new(7, 5)));
    }

    private IAiMove SuppressionStart()
    {
        var fraction = 90 / (UltimateSuppressionState.SuppressionSpots - 1);
        var spots = state.SuppressionSpotOrder
            .Select(x => RotateSuppresionSpot(fraction * x))
            .ToArray();

        return AiMove.Create(
            new(-5.2f, 8.1f),
            new(-5.8f, 7.6f),
            spots[0],
            spots[1],
            spots[2],
            spots[3],
            spots[4],
            spots[5]
            ).NaturalOrder();
    }

    private IAiMove Eruptions1()
    {
        return AiMove.Create(
            null, null,
            new(0, 0),
            new(0, 0),
            new(0, 0),
            new(0, 0),
            new(0, 0),
            new(0, 0)
            ).NaturalOrder();
    }

    private IAiMove Eruptions2()
    {
        return AiMove.Create(
            null, null,
            new(2, 2),
            new(2, 2),
            new(2, 2),
            new(2, 2),
            new(2, 2),
            new(2, 2)
            )
            .Assignments([
                PartyRole.MainTank,
                PartyRole.OffTank,
                ((ISimPartyMember)state.PlayerLightPillar!).Role,
                ((ISimPartyMember)state.PlayerMistralSongs[0]!).Role,
                ((ISimPartyMember)state.PlayerMistralSongs[1]!).Role,
                ((ISimPartyMember)state.PlayerEruptions[0]!).Role,
                ((ISimPartyMember)state.PlayerEruptions[1]!).Role,
                ((ISimPartyMember)state.PlayerGaol!).Role,
            ]);
    }

    private IAiMove Eruptions3()
    {
        return AiMove.Create(
            null, null,
            new(-8, 10),
            new(-8, 10),
            new(-8, 10),
            new(8, 8),
            new(8, 8),
            new(8, 8)
            )
            .Assignments([
                PartyRole.MainTank,
                PartyRole.OffTank,
                ((ISimPartyMember)state.PlayerLightPillar!).Role,
                ((ISimPartyMember)state.PlayerMistralSongs[0]!).Role,
                ((ISimPartyMember)state.PlayerMistralSongs[1]!).Role,
                ((ISimPartyMember)state.PlayerEruptions[0]!).Role,
                ((ISimPartyMember)state.PlayerEruptions[1]!).Role,
                ((ISimPartyMember)state.PlayerGaol!).Role,
            ]);
    }

    private IAiMove Eruptions4()
    {
        return AiMove.Create(
            null, null,
            null, null, null,
            new(12, -2), new(12, -2),
            null
            )
            .Assignments([
                PartyRole.MainTank,
                PartyRole.OffTank,
                ((ISimPartyMember)state.PlayerLightPillar!).Role,
                ((ISimPartyMember)state.PlayerMistralSongs[0]!).Role,
                ((ISimPartyMember)state.PlayerMistralSongs[1]!).Role,
                ((ISimPartyMember)state.PlayerEruptions[0]!).Role,
                ((ISimPartyMember)state.PlayerEruptions[1]!).Role,
                ((ISimPartyMember)state.PlayerGaol!).Role,
            ]);
    }

    private IAiMove FeatherRain1()
    {
        var gaol = state.PlayerGaol!;
        var gaolPos = new Vector2(gaol.Position.X, gaol.Position.Z);

        return AiMove.Create(
            null,
            gaolPos,
            new(-12, -2),
            gaolPos,
            gaolPos,
            new(6, -5),
            new(6, -5),
            null
            )
            .Assignments([
                PartyRole.MainTank,
                PartyRole.OffTank,
                ((ISimPartyMember)state.PlayerLightPillar!).Role,
                ((ISimPartyMember)state.PlayerMistralSongs[0]!).Role,
                ((ISimPartyMember)state.PlayerMistralSongs[1]!).Role,
                ((ISimPartyMember)state.PlayerEruptions[0]!).Role,
                ((ISimPartyMember)state.PlayerEruptions[1]!).Role,
                ((ISimPartyMember)gaol).Role,
            ]);
    }

    private IAiMove MainTankFollowsGaol()
    {
        var gaol = state.PlayerGaol!;
        return AiMove.Single(PartyRole.MainTank, new(gaol.Position.X, gaol.Position.Z));
    }

    private IAiMove FeatherRain2()
    {
        return AiMove.Create(
            new(6, 4),
            new(6, 4),
            new(-4, -7),
            new(6, 4),
            new(6, 4),
            new(6, 4),
            new(6, 4),
            null
            )
            .Assignments([
                PartyRole.MainTank,
                PartyRole.OffTank,
                ((ISimPartyMember)state.PlayerLightPillar!).Role,
                ((ISimPartyMember)state.PlayerMistralSongs[0]!).Role,
                ((ISimPartyMember)state.PlayerMistralSongs[1]!).Role,
                ((ISimPartyMember)state.PlayerEruptions[0]!).Role,
                ((ISimPartyMember)state.PlayerEruptions[1]!).Role,
                ((ISimPartyMember)state.PlayerGaol!).Role,
            ]);
    }

    private IAiMove Landslide1()
    {
        return AiMove.Create(
            null,
            new(7, 5),
            new(7, 5),
            new(7, 5),
            new(7, 5),
            new(7, 5),
            new(7, 5),
            new(7, 5)
            ).NaturalOrder();
    }

    private IAiMove Landslide2()
    {
        return AiMove.Create(
            null,
            new(6.7f, 0),
            new(6.7f, 0),
            new(6.7f, 0),
            new(6.7f, 0),
            new(6.7f, 0),
            new(6.7f, 0),
            new(6.7f, 0)
            ).NaturalOrder();
    }

    private static Vector2 RotateSuppresionSpot(float rotationDegrees)
    {
        var rot = float.DegreesToRadians(rotationDegrees);
        var placement = West.RotateAroundOrigin(rot);

        return placement.Position2;
    }
}
