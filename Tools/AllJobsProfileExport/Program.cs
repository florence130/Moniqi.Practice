using Lumina;
using Lumina.Data;
using System.Text.Json;

if (args is ["--level90-item635" or "--level80-item475", var destination])
{
    Equipment635Export.Write(destination, tea: args[0] == "--level80-item475");
    return;
}

if (AllJobsAttributeExport.TryRun(args)) return;

if(args.Length==1&&args[0]=="--recast-schema")
{
    var manager=typeof(FFXIVClientStructs.FFXIV.Client.Game.ActionManager);
    var recast=typeof(FFXIVClientStructs.FFXIV.Client.Game.RecastDetail);
    Console.WriteLine(JsonSerializer.Serialize(new{
        Methods=manager.GetMethods().Where(m=>m.Name.Contains("Recast")||m.Name.Contains("Charge")).Select(m=>new{m.Name,Returns=m.ReturnType.ToString(),Arguments=m.GetParameters().Select(p=>new{p.Name,Type=p.ParameterType.ToString()})}),
        Fields=recast.GetFields().Select(f=>new{f.Name,Type=f.FieldType.ToString(),Offset=System.Runtime.InteropServices.Marshal.OffsetOf(recast,f.Name).ToInt64()}),
        ActionProperties=typeof(Lumina.Excel.Sheets.Action).GetProperties().Where(p=>p.Name.Contains("Cooldown")||p.Name.Contains("Recast")||p.Name.Contains("Charge")).Select(p=>new{p.Name,Type=p.PropertyType.ToString()})
    },new JsonSerializerOptions{WriteIndented=true}));return;
}
if(args.Length==1&&args[0]=="--weapon-schema")
{
    Console.WriteLine(JsonSerializer.Serialize(typeof(Lumina.Excel.Sheets.Item).Assembly.GetTypes()
        .Where(t=>t.Namespace=="Lumina.Excel.Sheets"&&(t.Name=="Item"||t.Name=="ClassJob"||t.Name.Contains("Weapon")||t.Name=="AttackType"))
        .Select(t=>new{t.Name,Properties=t.GetProperties().Where(p=>p.Name!="Page").Select(p=>new{p.Name,Type=p.PropertyType.ToString()})}),
        new JsonSerializerOptions{WriteIndented=true}));return;
}
if(args.Length==1&&args[0]=="--gauge-enums")
{
    var types=typeof(FFXIVClientStructs.FFXIV.Client.Game.JobGaugeManager).Assembly.GetTypes().Where(t=>t.IsEnum&&t.Namespace=="FFXIVClientStructs.FFXIV.Client.Game.Gauge");
    Console.WriteLine(JsonSerializer.Serialize(types.ToDictionary(t=>t.Name,t=>Enum.GetNames(t).ToDictionary(n=>n,n=>Convert.ToInt64(Enum.Parse(t,n)))),new JsonSerializerOptions{WriteIndented=true}));return;
}
if(args.Length==1&&args[0]=="--gauge-schema")
{
    var manager=typeof(FFXIVClientStructs.FFXIV.Client.Game.JobGaugeManager);
    var gauges=manager.GetFields(System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.Instance)
        .Where(f=>f.FieldType.Namespace?.EndsWith(".Gauge")==true).Select(f=>new {
            f.Name,Type=f.FieldType.FullName,
            Fields=f.FieldType.GetFields(System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.Instance).Select(field=>new{
                field.Name,Type=field.FieldType.ToString(),Offset=System.Runtime.InteropServices.Marshal.OffsetOf(f.FieldType,field.Name).ToInt64()}),
            Properties=f.FieldType.GetProperties(System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.Instance).Select(p=>new{p.Name,Type=p.PropertyType.ToString(),p.CanWrite})});
    Console.WriteLine(JsonSerializer.Serialize(gauges,new JsonSerializerOptions{WriteIndented=true}));return;
}
var actionDescriptions=args.Length==2&&args[0]=="--action-descriptions";
var statusDescriptions=args.Length==2&&args[0]=="--status-descriptions";
var jobTraits=args.Length==2&&args[0]=="--job-traits";
if (args.Length != 1&&!actionDescriptions&&!statusDescriptions&&!jobTraits) throw new ArgumentException("Usage: AllJobsProfileExport NEW_OUTPUT_JSON | --action-descriptions IDS | --status-descriptions IDS | --job-traits JOB");
var tankPassives=args[0]=="--tank-passives";
var recastMetadata=args[0]=="--recast-metadata";
var output = tankPassives||actionDescriptions||statusDescriptions||jobTraits||recastMetadata||args[0]=="--dispel-metadata"?null:Path.GetFullPath(args[0]);
if (output!=null&&File.Exists(output)) throw new IOException("Keep historical profile evidence: choose a new output path.");
const string game = @"D:\WeGameApps\rail_apps\ffxiv(2000340)\game";
using var data = new GameData(Path.Combine(game, "sqpack"), new LuminaOptions { DefaultExcelLanguage = Language.ChineseSimplified });
if(args[0]=="--dispel-metadata")
{
    var rows=data.GetExcelSheet<Lumina.Excel.Sheets.Status>()!.Select(s=>new{Id=s.RowId,Name=s.Name.ExtractText(),s.CanDispel,s.StatusCategory,s.CanStatusOff,s.IsPermanent});
    Console.WriteLine(JsonSerializer.Serialize(new{GameVersion=File.ReadAllText(Path.Combine(game,"ffxivgame.ver")).Trim(),Source="Installed CN Status.CanDispel and StatusCategory; CanStatusOff is not Esuna eligibility",Statuses=rows},new JsonSerializerOptions{WriteIndented=true}));return;
}
if(recastMetadata)
{
    using var catalog=JsonDocument.Parse(File.ReadAllText("Sources/Combat/Rules/cn-2026.10.06/job-native-bridge.json"));
    var ids=catalog.RootElement.GetProperty("actions").EnumerateArray().Select(a=>a.GetProperty("Id").GetUInt32()).Distinct().Order();
    var sheet=data.GetExcelSheet<Lumina.Excel.Sheets.Action>()!;
    var properties=typeof(Lumina.Excel.Sheets.Action).GetProperties().Where(p=>p.Name.Contains("Cooldown")||p.Name.Contains("Recast")||p.Name.Contains("Charge")).ToArray();
    var rows=ids.Select(id=>{
        var action=sheet.GetRow(id);
        return new{Id=id,Name=action.Name.ExtractText(),action.IsPvP,action.IsPlayerAction,Fields=properties.ToDictionary(p=>p.Name,p=>p.GetValue(action))};
    });
    Console.WriteLine(JsonSerializer.Serialize(new{GameVersion=File.ReadAllText(Path.Combine(game,"ffxivgame.ver")).Trim(),Actions=rows},new JsonSerializerOptions{WriteIndented=true}));return;
}
if(jobTraits)
{
    var job=args[1].ToUpperInvariant();
    var categoryProperty=typeof(Lumina.Excel.Sheets.ClassJobCategory).GetProperty(job)??throw new ArgumentException("Unknown job: "+job);
    var descriptions=data.GetExcelSheet<Lumina.Excel.Sheets.TraitTransient>()!;
    var traits=data.GetExcelSheet<Lumina.Excel.Sheets.Trait>()!.Where(t=>categoryProperty.GetValue(t.ClassJobCategory.Value) is true)
        .Select(t=>new{TraitId=t.RowId,Name=t.Name.ExtractText(),t.Level,t.Value,ClassJobCategory=t.ClassJobCategory.RowId,
            DescriptionMacro=descriptions.TryGetRow(t.RowId,out var text)?text.Description.ToMacroString():null});
    Console.WriteLine(JsonSerializer.Serialize(new{GameVersion=File.ReadAllText(Path.Combine(game,"ffxivgame.ver")).Trim(),Job=job,Traits=traits},new JsonSerializerOptions{WriteIndented=true}));return;
}
if(statusDescriptions)
{
    var statuses=data.GetExcelSheet<Lumina.Excel.Sheets.Status>()!;
    var rows=args[1].Split(',').Select(uint.Parse).Distinct().Select(id=>{
        var status=statuses.GetRow(id);
        var category=status.GetType().GetProperty("ClassJobCategory")?.GetValue(status);
        return new{Id=id,Name=status.Name.ExtractText(),DescriptionMacro=status.Description.ToMacroString(),
            ClassJobCategory=category?.GetType().GetProperty("RowId")?.GetValue(category),
            NumericFields=status.GetType().GetProperties().Where(p=>p.PropertyType.IsPrimitive).ToDictionary(p=>p.Name,p=>p.GetValue(status))};
    });
    Console.WriteLine(JsonSerializer.Serialize(new{GameVersion=File.ReadAllText(Path.Combine(game,"ffxivgame.ver")).Trim(),Statuses=rows},new JsonSerializerOptions{WriteIndented=true}));return;
}
if(actionDescriptions)
{
    var actions=data.GetExcelSheet<Lumina.Excel.Sheets.Action>()!;
    var transient=data.GetExcelSheet<Lumina.Excel.Sheets.ActionTransient>()!;
    var rows=args[1].Split(',').Select(uint.Parse).Distinct().Select(id=>{
        var action=actions.GetRow(id);
        return new{Id=id,Name=action.Name.ExtractText(),action.Range,action.EffectRange,action.CastType,
            action.CanTargetSelf,action.CanTargetParty,action.CanTargetAlly,action.CanTargetHostile,
            DescriptionMacro=transient.TryGetRow(id,out var text)?text.Description.ToMacroString():null};
    });
    Console.WriteLine(JsonSerializer.Serialize(new{GameVersion=File.ReadAllText(Path.Combine(game,"ffxivgame.ver")).Trim(),Actions=rows},new JsonSerializerOptions{WriteIndented=true}));return;
}
if(tankPassives)
{
    var traitSheet=data.GetExcelSheet<Lumina.Excel.Sheets.Trait>()!;
    var name=traitSheet.GetRow(317).Name.ExtractText();
    var traits=traitSheet.Where(t=>t.Name.ExtractText()==name).Select(t=>new{
        TraitId=t.RowId,Name=t.Name.ExtractText(),t.Level,t.Value,ClassJobCategory=t.ClassJobCategory.RowId,
        Jobs=new[]{"PLD","WAR","DRK","GNB"}.Where(j=>t.ClassJobCategory.Value.GetType().GetProperty(j)?.GetValue(t.ClassJobCategory.Value) is true).ToArray(),
        DescriptionMacro=data.GetExcelSheet<Lumina.Excel.Sheets.TraitTransient>()!.GetRow(t.RowId).Description.ToMacroString()});
    Console.WriteLine(JsonSerializer.Serialize(traits,new JsonSerializerOptions{WriteIndented=true}));return;
}
Directory.CreateDirectory(Path.GetDirectoryName(output)!);
NpcProfileExport.Write(data, output!, File.ReadAllText(Path.Combine(game, "ffxivgame.ver")).Trim(), allJobs: true);
using var result = JsonDocument.Parse(File.ReadAllText(output!));
if (result.RootElement.GetArrayLength() != 21) throw new InvalidDataException("The standard job inventory must contain21jobs.");
Console.WriteLine($"Exported21 actual client equipment profiles with level605 caps: {output}");
