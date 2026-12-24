using System.Numerics;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.EnemyActions;

// A cast can aim at a character or a scenario-local ground location. A
// ground movement can also list the moving character in its release.
public readonly struct CastTarget
{
    public SimCharacter? Character { get; }
    public Vector3? Location { get; }

    private CastTarget(SimCharacter? character, Vector3? location)
    {
        Character = character;
        Location = location;
    }

    public static implicit operator CastTarget(SimCharacter? character) => new(character, null);
    public static implicit operator CastTarget(Vector3 location) => new(null, location);
    internal static CastTarget GroundMovement(SimCharacter actor, Vector3 destination) => new(actor, destination);
}
