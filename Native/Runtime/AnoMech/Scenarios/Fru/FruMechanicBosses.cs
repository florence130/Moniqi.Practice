using System;
using System.Numerics;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Scenarios.Fru;

// Standalone exercises reuse their own opening geometry and appearances. They
// do not acquire the full encounter's combat roster or phase HP rules.
internal static class FruMechanicBosses
{
    internal static EnemySpawnConfig DiamondDust => new(BNpcBaseId.UsurperP2, BNpcNameId.Usurper, Level,
        Targetable: true, Placement: new(Vector3.Zero, 0), InitialModeAttributeFlags: 0xF0, LayoutId: LayoutId.UsurperP2);
    internal static EnemySpawnConfig LightRampant => new(BNpcBaseId.UsurperP2, BNpcNameId.Usurper, Level,
        Targetable: true, Placement: new(new Vector3(8.66f, 0, 10.06f), -2.43f), ModelCharaId: ModelCharaId.UsurperLight,
        InitialModeAttributeFlags: 0xFC, LayoutId: LayoutId.UsurperP2);
    internal static EnemySpawnConfig Oracle => new(BNpcBaseId.OracleP3, BNpcNameId.Oracle, Level,
        Targetable: true, Placement: new(Vector3.Zero, MathF.PI), LayoutId: LayoutId.OracleP3, Appearance: Appearance.Oracle);
    internal static EnemySpawnConfig Darklit => new(BNpcBaseId.UsurperP4, BNpcNameId.Usurper, Level,
        Targetable: true, Placement: new(Vector3.Zero, MathF.PI), InitialModeAttributeFlags: 0xFC, LayoutId: LayoutId.UsurperP4);
    internal static EnemySpawnConfig CrystallizeUsurper => Darklit with
    {
        Placement = new(new Vector3(0, 0, 5), 0), ModelState = 4,
        Statuses = [new(TransfigurationStatus, UsurperDragonTransformation)]
    };
    internal static EnemySpawnConfig CrystallizeOracle => Oracle with
    {
        BNpcBaseId = BNpcBaseId.OracleP4, LayoutId = LayoutId.OracleP4, EnemyList = EnemyListMode.OnlyWhenVisible
    };
    internal static EnemySpawnConfig Pandora => new(BNpcBaseId.Pandora, BNpcNameId.Pandora, Level,
        Targetable: true, Placement: new(Vector3.Zero, MathF.PI), LayoutId: LayoutId.PandoraP5);
}
