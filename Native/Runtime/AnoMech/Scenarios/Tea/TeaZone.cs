using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Map;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea;

public sealed class TeaZone : IZone
{
    public static readonly TeaZone Instance = new();
    internal const int CnWaymark = 1;

    public static readonly Phase P1 = new(Instance, "P1", Weather.FairSkies, Bgm.P1);
    public static readonly Phase P2 = new(Instance, "P2", Weather.FairSkies, Bgm.P1);
    public static readonly Phase I2 = new(Instance, "I2", Weather.FairSkiesP2, Bgm.P2);

    // Arena slot 2 rests on Alexander Prime's floor from Temporal Stasis on.
    public static readonly Phase P3 = new(Instance, "P3", Weather.BeyondTime, Bgm.P3, init: world => world.Map.AddEffect(0x00010001, 2));

    // Restore the complete final floor both on direct entry and after Divine Judgment.
    public static readonly Phase P4 = new(Instance, "P4", Weather.FairSkiesP4, Bgm.P4, init: world =>
    {
        world.Map.AddEffect(0x00080004, 2);
        world.Map.AddEffect(0x00020001, 5);
        world.Map.AddEffect(0x00020001, 3);
        world.Map.AddEffect(0x00020001, 4);
    });

    public string Name => "The Epic of Alexander";
    public uint TerritoryId => 887;
    public Vector3 Origin => new(100f, 0f, 100f);
    public byte Level => TeaConstants.Level;
    public ushort ItemLevel => TeaConstants.ItemLevel;

    public IReadOnlyList<WaymarkLayout> WaymarkPresets { get; } =
        [new WaymarkLayout("PF Trines", TeaConstants.PfTrinesWaymarks), new WaymarkLayout("CN 鱼子酱", TeaConstants.CnWaymarks)];

    // The duty's helper pool stays unspawned while TEA's scenarios spawn and cast from their own helpers.
    public DutyInitData DutyInitData { get; } = TeaReplayData.DutyInitData;

    // Every restart sets each arena slot on its own rather than in one snapshot.
    public void Run(SimWorld world)
    {
        world.EnforceArenaBoundary(Geometry.ArenaRadius);
        for (var i = 0; i < ArenaStates.Length; i++)
        {
            var state = ArenaStates[i];
            world.Map.AddEffect(((uint)state << 16) | state, (byte)(i + 1));
        }
    }

}
