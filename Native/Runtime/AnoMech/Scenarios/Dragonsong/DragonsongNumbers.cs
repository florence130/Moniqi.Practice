using System.Collections.Generic;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Scenarios.Dragonsong;

// The duty's numbers from the three FFLogs kills: what each boss hit deals one target before
// mitigation and what a retail party member lost to it (DragonsongNumbers.Data.cs), and each boss's
// max HP. Off unless
// Configuration.DragonsongRealDamage. Plan: Sources/DSR-SIM-PLAN.md.
public static partial class DragonsongNumbers
{
    // P1 owns a separate unmitigated incoming table; P1.5 still has no numerical hit table.
    public static IDutyNumbers? For(string phase, DragonsongFight? continued = null)
        => Hits.TryGetValue(phase, out var hits) || phase is "P1" or "P1.5"
            ? continued?.EnterPhase(phase, hits ?? [], TankDirect.GetValueOrDefault(phase) ?? []) ??
                new DragonsongFight(phase, hits ?? [], TankDirect.GetValueOrDefault(phase) ?? [])
            : null;

    public static IncomingHit? Unmitigated(string phase, uint actionId)
        => phase == "P1" ? P1Hit(actionId) :
            Hits.TryGetValue(phase, out var hits) && hits.TryGetValue(actionId, out var a) ? new IncomingHit(a.Tank, a.Other, a.TankLost, a.OtherLost, TankDirect.GetValueOrDefault(phase)?.Contains(actionId) == true) : null;

    // The same in all three kills (Sources/DSR/FFLogs/enemy-hp.tsv) and in Codex's DsrBossHealth.
    // P1's knights come from Codex's separate P1 report.
    public static uint? MaxHealth(uint bnpcBaseId) => bnpcBaseId switch
    {
        BNpcBaseId.SerAdelphel or BNpcBaseId.SerGrinnaux => 3_337_516,
        BNpcBaseId.KingThordan => 7_439_000,
        BNpcBaseId.Nidhogg => 6_449_440,
        BNpcBaseId.LeftEye => 3_979_000,
        BNpcBaseId.RightEye => 4_860_608,
        BNpcBaseId.SerCharibert => 2_333_424,
        BNpcBaseId.SpearOfTheFury => 548_756,
        BNpcBaseId.KingThordanP5 => 5_821_796,
        BNpcBaseId.MeteorCircle => 116_948,
        BNpcBaseId.NidhoggP6 or BNpcBaseId.HraesvelgrP6 => 4_535_368,
        BNpcBaseId.DragonKingThordan => 12_178_508,
        _ => null,
    };
}
