namespace AnoMech.Core.Combat;

internal readonly record struct TankDefenses90(uint Party, uint Short, uint Long, uint Secondary, uint Invulnerability);

internal static class CombatDefensiveActions
{
    internal static uint Ranged(uint job) => job switch
    {
        23 => 7405,
        31 => 16889,
        38 => 16012,
        _ => 0
    };

    internal static TankDefenses90 Tank90(uint job) => job switch
    {
        19 => new(3540, 25746, 17, 22, 30),
        21 => new(7388, 25751, 44, 40, 43),
        32 => new(16471, 25754, 3636, 3634, 3638),
        37 => new(16160, 25758, 16148, 16140, 16152),
        _ => default
    };
}
