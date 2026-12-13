using Lumina;
using Lumina.Data;
using Lumina.Excel.Sheets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

internal static class AllJobsAttributeExport
{
    private const string Game = @"D:\WeGameApps\rail_apps\ffxiv(2000340)\game";
    private const string Version = "2026.10.06.0000.0000";
    private const string ExecutableHash = "958B78E278AD896493C484EB313FF605AB41EDEFEF74F92B0EE078E69B281BF9";
    private static readonly uint[] Jobs = [19,21,32,37,24,28,33,40,20,22,30,34,39,41,23,31,38,25,27,35,42];
    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    private static object Schema(Type type) => new { type.Name, Properties = type.GetProperties().Where(p => p.Name != "Page").Select(p => new { p.Name, Type = p.PropertyType.ToString() }) };
    private static Dictionary<string,object?> Numbers<T>(T row) => typeof(T).GetProperties()
        .Where(p => p.PropertyType.IsPrimitive || p.PropertyType == typeof(decimal)).ToDictionary(p => p.Name, p => p.GetValue(row));
    public static bool TryRun(string[] args)
    {
        if (args.Length != 2 || args[0] != "--attribute-sources") return false;
        if (File.Exists(args[1])) throw new IOException("Preserve existing attribute evidence.");
        if (File.ReadAllText(Path.Combine(Game,"ffxivgame.ver")).Trim()!=Version || Hash(Path.Combine(Game,"ffxiv_dx11.exe"))!=ExecutableHash)
            throw new InvalidDataException("Installed CN source identity changed.");
        using var data = new GameData(Path.Combine(Game,"sqpack"), new LuminaOptions { DefaultExcelLanguage = Language.ChineseSimplified });
        var jobSheet = data.GetExcelSheet<ClassJob>()!;
        var tribes = data.GetExcelSheet<Tribe>()!;
        var grows = data.GetExcelSheet<ParamGrow>()!;
        var foods = data.GetExcelSheet<ItemFood>()!;
        var cfc = data.GetExcelSheet<ContentFinderCondition>()!;
        var result = new
        {
            GameVersion = Version, ExecutableSha256 = ExecutableHash, ExtractorSha256 = Hash("Tools/AllJobsProfileExport/AllJobsAttributeExport.cs"),
            Scope = "Read-only installed CN sheet observation for independent attribute/sync/consumable contracts; no gameplay ownership or account state changes.",
            Schemas = new[] {Schema(typeof(ItemFood)), Schema(typeof(ItemFood.ParamsStruct)), Schema(typeof(ItemAction)), Schema(typeof(ContentFinderCondition)), Schema(typeof(ParamGrow)), Schema(typeof(Tribe))},
            Jobs = Jobs.Select(id => new { Id = id, Name = jobSheet.GetRow(id).Name.ExtractText(), Fields = Numbers(jobSheet.GetRow(id)) }),
            Tribes = tribes.Where(t=>t.RowId>0).Select(t=>new { Id=t.RowId, Name=t.Masculine.ExtractText(), Fields=Numbers(t) }),
            Levels = new uint[] {90,100}.Select(id=>new { Id=id, Fields=Numbers(grows.GetRow(id)) }),
            ItemLevel605 = Numbers(data.GetExcelSheet<ItemLevel>()!.GetRow(605)),
            Duties = cfc.Where(d=>d.Name.ExtractText().Contains("龙诗")).Select(d=>new { Id=d.RowId, Name=d.Name.ExtractText(), Fields=Numbers(d) }),
            FoodRows = foods.Select(f=>new { Id=f.RowId, Fields=Numbers(f), Params=f.Params.Select(p=>new { Fields=Numbers(p), References=p.GetType().GetProperties()
                .Where(prop=>prop.PropertyType.GetProperty("RowId")!=null).ToDictionary(prop=>prop.Name,prop=>prop.PropertyType.GetProperty("RowId")!.GetValue(prop.GetValue(p))) }) }),
            ConsumableCandidates = data.GetExcelSheet<Item>()!.Where(i=>i.ItemAction.RowId>0 && (i.ItemUICategory.Value.Name.ExtractText().Contains("食品")||i.ItemUICategory.Value.Name.ExtractText().Contains("药品")||i.Name.ExtractText().Contains("幻药")))
                .Select(i=>new { Id=i.RowId, Name=i.Name.ExtractText(), i.CanBeHq, Category=i.ItemUICategory.Value.Name.ExtractText(), ItemAction=i.ItemAction.RowId,
                    Action=i.ItemAction.Value.Action.RowId, Data=i.ItemAction.Value.Data.ToArray(), DataHQ=i.ItemAction.Value.DataHQ.ToArray() })
        };
        File.WriteAllText(args[1],JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}));
        Console.WriteLine(JsonSerializer.Serialize(new { path=args[1],sha256=Hash(args[1]),jobs=21 }));
        return true;
    }
}
