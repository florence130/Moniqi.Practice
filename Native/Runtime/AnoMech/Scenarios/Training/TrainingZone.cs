using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Map;
using AnoMech.Scenarios.Fru;
using AnoMech.Core.Native.Implementations;

namespace AnoMech.Scenarios.Training;

// Striking dummies for comparing the sim's job kits against retail recordings. It borrows FRU's
// round arena (a level-100 territory) but keeps the player unsynced, the way a retail dummy does.
public sealed class TrainingZone : IZone
{
    public static TrainingZone Instance { get; } = new();
    public static readonly Phase Ground = new(Instance, "", weather: null, bgm: 0);

    public string Name => "Training Ground";
    public uint TerritoryId => FruZone.Instance.TerritoryId;
    public Vector3 Origin => FruZone.Instance.Origin;
    public bool AppliesDutySync => false;
    public IReadOnlyList<WaymarkLayout> WaymarkPresets { get; } = [new("None", [])];
    public DutyInitData DutyInitData => FruReplayData.DutyInitData;
}
