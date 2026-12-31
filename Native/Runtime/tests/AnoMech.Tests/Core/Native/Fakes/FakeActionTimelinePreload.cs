using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Tests;

internal sealed class FakeActionTimelinePreload : IActionTimelinePreload
{
    internal readonly List<(ushort Id, string Key)> Requested = [];
    public void Preload(IEnumerable<(ushort Id, string Key)> rows, string tag) => Requested.AddRange(rows);
}
