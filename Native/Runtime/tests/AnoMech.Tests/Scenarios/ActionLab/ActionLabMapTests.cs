using Lumina.Data.Files;
using Lumina.Excel.Sheets;

namespace AnoMech.Tests;

// Asset inventory only. A zone marker is neither a walkable spawn nor proof of
// an open corridor. This test never opens a territory or changes a map effect.
[NonParallelizable]
public sealed class ActionLabMapTests
{
    [Test, Category("InstalledClientIntegration")]
    public void FirstDeepDungeonSetsResolveToLocalLayoutMarkers()
    {
        var path = Environment.GetEnvironmentVariable("MONIQI_INSTALLED_CN_SQPACK");
        if (!Directory.Exists(path)) Assert.Ignore("Set MONIQI_INSTALLED_CN_SQPACK to inspect the installed layouts.");
        using var data = new Lumina.GameData(path!, new Lumina.LuminaOptions
        {
            DefaultExcelLanguage = Lumina.Data.Language.ChineseSimplified,
            PanicOnSheetChecksumMismatch = false
        });
        var layers = data.GetExcelSheet<DeepDungeonLayer>()!;
        var territories = data.GetExcelSheet<TerritoryType>()!;
        var rooms = data.GetExcelSheet<DeepDungeonRoom>()!;
        foreach (var (territoryId, layerId, count) in new[] { (561u, 1u, 42), (770u, 21u, 54), (1099u, 31u, 42), (1281u, 41u, 42) })
        {
            var layer = layers.GetRow(layerId);
            var territory = territories.GetRow(territoryId);
            string scene = "bg/" + territory.Bg.ToString();
            string root = scene[..scene.LastIndexOf('/')];
            Assert.That(data.FileExists(scene + ".lvb") && data.FileExists(root + "/bg.lgb"), Is.True, scene);
            var plan = data.GetFile<LgbFile>(root + "/planmap.lgb")!;
            var markers = plan.Layers.Where(l => l.Name.StartsWith("LVD_zone_", StringComparison.OrdinalIgnoreCase))
                .SelectMany(l => l.InstanceObjects).ToDictionary(o => o.InstanceId, o => o.Transform.Translation);
            var matched = new HashSet<uint>();
            foreach (var map in new[] { layer.RoomA, layer.RoomB, layer.RoomC })
            {
                if (map.RowId == 0) continue;
                var heights = new List<float>();
                foreach (var row in map.Value)
                foreach (var cell in row.DeepDungeonRoom)
                {
                    if (cell.RowId == 0) continue;
                    // The first "Level" field references an LGB instance in these layouts.
                    uint marker = rooms.GetRow(cell.RowId).Level[0].RowId;
                    Assert.That(matched.Add(marker) && markers.ContainsKey(marker), Is.True, $"{scene} room {cell.RowId}");
                    var p = markers[marker];
                    Assert.That(float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z), Is.True);
                    heights.Add(p.Y);
                }
                TestContext.Out.WriteLine($"Territory {territoryId}, grid {map.RowId}: {heights.Count} markers, Y {heights.Min():F2} to {heights.Max():F2}.");
            }
            Assert.That(matched, Has.Count.EqualTo(count), scene);
        }
    }
}
