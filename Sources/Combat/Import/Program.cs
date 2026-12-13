using Lumina;
using Lumina.Data;
using Lumina.Excel.Sheets;
using System.Security.Cryptography;
using System.Text.Json;
using A = Lumina.Excel.Sheets.Action;

if (args.Length == 3 && args[0] == "--fflogs") { Moniqi.Combat.FFLogs.FFLogsImport.Write(args[1], args[2]); return; }
if (args[0] == "--types") { Console.WriteLine(string.Join(",",typeof(Tribe).GetProperties().Select(p=>p.Name))); return; }
if (args[0] == "--catalog") { BuildCatalog.Write(args[1], args[2]); return; }
var game = Path.GetFullPath(args[0]);
var output = Path.GetFullPath(args[1]);
using var data = new GameData(Path.Combine(game, "sqpack"), new LuminaOptions { DefaultExcelLanguage = Language.ChineseSimplified });
if (args.Length > 2 && args[2] == "--npc") { NpcProfileExport.Write(data,output,File.ReadAllText(Path.Combine(game,"ffxivgame.ver")).Trim()); return; }
if (args.Length > 2 && args[2] == "--statuses")
{
    var statusIds = args.Skip(3).Select(uint.Parse).ToArray();
    var statuses = data.GetExcelSheet<Status>()!;
    var statusRows = statusIds.Select(id => {
        var row = statuses.GetRow(id);
        var fields = typeof(Status).GetProperties().Where(p => p.Name is not ("ExcelPage" or "RowOffset") && p.GetIndexParameters().Length == 0)
            .ToDictionary(p => p.Name, p => { var value = p.GetValue(row);
                return value is Lumina.Text.ReadOnly.ReadOnlySeString text ? (object?)text.ToMacroString()
                    : value == null || value.GetType().IsPrimitive || value.GetType().IsEnum ? value
                    : value.GetType().GetProperty("RowId")?.GetValue(value); });
        return new { Id = id, Fields = fields };
    }).ToArray();
    var statusReport = new { GameVersion = File.ReadAllText(Path.Combine(game, "ffxivgame.ver")).Trim(),
        Language = "ChineseSimplified", Source = "Local sqpack Status (typed CN Dalamud Lumina schema)", Rows = statusRows };
    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
    File.WriteAllText(output, JsonSerializer.Serialize(statusReport, new JsonSerializerOptions { WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    Console.WriteLine($"Exported {statusRows.Length} status rows to {output}"); return;
}
if (args.Length > 2 && args[2] == "--gear")
{
    object? Fields(object? row, int depth = 0)
    {
        if (row == null || row.GetType().IsPrimitive || row is string) return row;
        if (row is Lumina.Text.ReadOnly.ReadOnlySeString text) return text.ExtractText();
        if (depth > 0 && row.GetType().GetProperty("RowId") is { } id) return id.GetValue(row);
        if (depth > 3) return row.ToString();
        if (row is System.Collections.IEnumerable sequence) return sequence.Cast<object>().Select(x => Fields(x, depth + 1)).ToArray();
        return row.GetType().GetProperties().Where(p => p.Name is not ("ExcelPage" or "RowOffset") && p.GetIndexParameters().Length == 0)
            .ToDictionary(p => p.Name, p => Fields(p.GetValue(row), depth + 1));
    }
    var itemIds = args.Skip(3).Select(uint.Parse).DefaultIfEmpty(37867u).ToArray();
    var gearReport = new {
        GameVersion = File.ReadAllText(Path.Combine(game, "ffxivgame.ver")).Trim(),
        ItemLevel = new uint[] { 605, 615 }.Select(id => Fields(data.GetExcelSheet<ItemLevel>()!.GetRow(id))).ToArray(),
        Item = itemIds.Select(id => Fields(data.GetExcelSheet<Item>()!.GetRow(id))).ToArray(),
        BaseParam = data.GetExcelSheet<BaseParam>()!.Where(r => r.RowId > 0 && r.RowId <= 46).Select(r => Fields(r)).ToArray(),
        EquipSlotCategory = data.GetExcelSheet<EquipSlotCategory>()!.Select(r => Fields(r)).ToArray(),
        Materia = data.GetExcelSheet<Materia>()!.Select(r => Fields(r)).ToArray()
    };
    File.WriteAllText(output, JsonSerializer.Serialize(gearReport, new JsonSerializerOptions { WriteIndented = true }));
    Console.WriteLine("Exported actual CN equipment and sync-cap source rows"); return;
}
if (args.Length > 2 && args[2] == "--stats")
{
    object Fields(object row) => row.GetType().GetProperties().Where(p => p.Name is not ("ExcelPage" or "RowOffset") && p.GetIndexParameters().Length == 0)
        .ToDictionary(p => p.Name, p => { var value = p.GetValue(row); return value == null || value.GetType().IsPrimitive ? value : value.ToString(); });
    var stats = new {
        GameVersion = File.ReadAllText(Path.Combine(game, "ffxivgame.ver")).Trim(),
        ParamGrow = new uint[] { 70, 80, 90, 100 }.Select(id => Fields(data.GetExcelSheet<ParamGrow>()!.GetRow(id))).ToArray(),
        ClassJob = new uint[] { 19, 21, 24, 28, 33, 40 }.Select(id => Fields(data.GetExcelSheet<ClassJob>()!.GetRow(id))).ToArray(),
        BaseParam = new uint[] { 1, 2, 3, 4, 5, 6, 19, 22, 27, 44, 45, 46 }.Select(id => Fields(data.GetExcelSheet<BaseParam>()!.GetRow(id))).ToArray()
    };
    File.WriteAllText(output, JsonSerializer.Serialize(stats, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    Console.WriteLine("Exported source stat-table samples"); return;
}
var actions = data.GetExcelSheet<A>()!;
var descriptions = data.GetExcelSheet<ActionTransient>()!;
var rows = new List<object>();
var ids = args.Length > 2 ? args.Skip(2).Select(uint.Parse).ToHashSet() : null;
foreach (var a in actions)
{
    if (ids != null ? !ids.Contains(a.RowId) : !a.IsPlayerAction) continue;
    var d = descriptions.GetRowOrDefault(a.RowId);
    var fields = new Dictionary<string, object?>();
    foreach (var property in typeof(A).GetProperties().Where(p => p.Name is not ("ExcelPage" or "RowOffset") && p.GetIndexParameters().Length == 0))
    {
        var value = property.GetValue(a);
        if (value == null || value.GetType().IsPrimitive || value is string || value.GetType().IsEnum) fields[property.Name] = value;
        else if (value.GetType().GetProperty("RowId") is { } rowId) fields[property.Name] = rowId.GetValue(value);
    }
    rows.Add(new { Id = a.RowId, Name = a.Name.ExtractText(), Fields = fields, DescriptionText = d?.Description.ExtractText(),
        DescriptionMacro = d?.Description.ToMacroString(), DescriptionBytesHex = d is { } row ? Convert.ToHexString(row.Description.Data.Span) : null });
}
var report = new { GameVersion = File.ReadAllText(Path.Combine(game, "ffxivgame.ver")).Trim(),
    ExecutableSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(game, "ffxiv_dx11.exe")))) ,
    Language = "ChineseSimplified", Source = "Local sqpack Action and ActionTransient (typed CN Dalamud Lumina schema)", Rows = rows };
Directory.CreateDirectory(Path.GetDirectoryName(output)!);
File.WriteAllText(output, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
Console.WriteLine($"Exported {rows.Count} action rows to {output}");
