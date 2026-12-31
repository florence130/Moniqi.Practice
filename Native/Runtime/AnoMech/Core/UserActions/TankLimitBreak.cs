using System.Collections.Frozen;
using System.Collections.Generic;

namespace AnoMech.Core.UserActions;

// Client-side actions, delayed encounter impacts and remote releases grant the same status.
// Their targeting and release clocks are deliberately owned by their respective callers.
internal readonly record struct TankLimitBreak(ushort Status, float Duration)
{
    internal static readonly FrozenDictionary<uint, TankLimitBreak> Actions = new Dictionary<uint, TankLimitBreak>
    {
        [197] = new(194, 10f),   // Shield Wall
        [198] = new(195, 15f),   // Stronghold
        [199] = new(196, 8f),    // Last Bastion
        [4240] = new(863, 8f),   // Land Waker
        [4241] = new(864, 8f),   // Dark Force
        [17105] = new(1931, 8f), // Gunmetal Soul
    }.ToFrozenDictionary();
}
