using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Map;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Scenarios.Fru;

public sealed class FruZone : IZone
{
    public static readonly FruZone Instance = new();
    public static readonly Phase P2 = new(Instance, "P2", WeatherId.Usurper, BgmId.Usurper,
        arenaMapEffectOverrides: new Dictionary<byte, ushort> { [MapEffect.P2Platform] = 0x1 });
    public static readonly Phase P3 = new(Instance, "P3", WeatherId.Oracle, BgmId.Oracle,
        arenaMapEffectOverrides: new Dictionary<byte, ushort>
        {
            [MapEffect.OracleStage] = 0x1,
            [MapEffect.OracleFloor] = 0x1,
        });
    public static readonly Phase P4 = new(Instance, "P4", WeatherId.Oracle, BgmId.OracleAndUsurper,
        arenaMapEffectOverrides: new Dictionary<byte, ushort>
        {
            [MapEffect.OracleStage] = 0x1,
            [MapEffect.OracleFloor] = 0x1,
            [MapEffect.FragmentOfFate] = 0x1,
        });
    public static readonly Phase P5 = new(Instance, "P5", WeatherId.Pandora, BgmId.Pandora,
        arenaMapEffectOverrides: new Dictionary<byte, ushort> { [MapEffect.PandoraArena] = 0x1 });

    internal static readonly IPhase Opening = new Phase(Instance, "", WeatherId.Fatebreaker, 0);
    IPhase? IZone.EntrancePhase => Opening;
    EnemySpawnConfig? IZone.EntranceEnemy => FatebreakerEntrance;

    internal static EnemySpawnConfig FatebreakerEntrance => new((uint)Encounter.EdenActor.Fatebreaker, NameId: 9707,
        Level: 100, Targetable: true, Engaged: false, MaxHealth: Encounter.FruEncounterRules.Maximum(Encounter.EdenActor.Fatebreaker),
        Placement: new(Vector3.Zero, 0));

    public string Name => "Futures Rewritten";
    public uint TerritoryId => 1238;
    public Vector3 Origin => new(100f, 0f, 100f);

    public IReadOnlyList<WaymarkLayout> WaymarkPresets { get; } =
        [new WaymarkLayout("Inner Circle", InnerCircleWaymarks)];

    public DutyInitData DutyInitData => FruReplayData.DutyInitData;

    internal static void BattleTalk(SimWorld world, uint line, uint name, SimEnemy? speaker = null)
    {
        if (speaker == null) world.Map.DirectorUpdate(0x80000027, line, 2, name, 0xE0000000);
        else speaker.WhenSpawned(() => world.Map.DirectorUpdate(0x80000027, line, 2, name, speaker.EntityId));
    }

    internal static void PlayMusic(SimWorld world, ushort track)
    {
        if (!Plugin.Config.SuppressBgm) world.PlayPhaseBgm(track);
    }

    public void Run(SimWorld world) => world.EnforceArenaBoundary(Geometry.ArenaRadius, checkClientContact: true);
}
