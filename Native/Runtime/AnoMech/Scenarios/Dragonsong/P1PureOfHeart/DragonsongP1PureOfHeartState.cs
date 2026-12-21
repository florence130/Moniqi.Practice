using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Game.Party;

namespace AnoMech.Scenarios.Dragonsong.P1PureOfHeart;

// Pure of Heart rolls nothing: Brightwing goes to whoever stands nearest. The geometry both the
// timeline and the strategy read lives here.
public sealed class DragonsongP1PureOfHeartState
{
    // Planar Prison holds the party within 9y of (89,100) (BossMod: a donut wall around it).
    // UNVERIFIED radius and Ser Charibert's spot, both from the existing DSR's prison plan.
    public static readonly Vector3 PrisonCenter = new(-11, 0, 0);
    public const float PrisonRadius = 9f;
    public static readonly Vector3 Charibert = new(-11, 0, 5);

    // cactbot P1.5 (0 = Planar Prison at 500.0), shifted so the scenario starts 3.6s before it, where
    // BossMod's state machine starts the phase.
    public const float PrisonAt = 3.6f;
    public static float BrightwingAt(int wave) => 19.5f + wave * 5f;
    internal float WingAt(int wave) => Rescue ? BrightwingAt(wave) : 19.458f + wave * 5.032f;
    internal bool Rescue { get; }
    public const int BrightwingWaves = 4;
    public const float PureOfHeartCastAt = 4.1f;
    public const float ReleaseAt = 36.6f;

    // Who takes each wave's two cones, in order.
    public IReadOnlyList<(PartyRole, PartyRole)> BaitPairs { get; }

    public DragonsongP1PureOfHeartState(IReadOnlyList<(PartyRole, PartyRole)>? baitPairs = null, bool rescue = false)
    {
        Rescue = rescue;
        BaitPairs = baitPairs ??
        [
            // Mogu P1 09m52s-10m37s: healers, then ranged, then melee, then tanks.
            (PartyRole.RegenHealer, PartyRole.ShieldHealer),
            (PartyRole.PhysRangedDps, PartyRole.CasterDps),
            (PartyRole.MeleeDpsA, PartyRole.MeleeDpsB),
            (PartyRole.MainTank, PartyRole.OffTank),
        ];
    }
}
