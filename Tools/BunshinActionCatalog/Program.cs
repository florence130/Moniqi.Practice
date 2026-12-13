using System.Security.Cryptography;
using System.Text.Json;
using Lumina;
using Lumina.Data;
using Lumina.Excel.Sheets;
using A = Lumina.Excel.Sheets.Action;

if(args.Length!=2||args[0]!="--output")throw new ArgumentException("Usage: BunshinActionCatalog --output NEW_DIRECTORY");
var output=Path.GetFullPath(args[1]);
if(Directory.Exists(output))throw new IOException("Output must be a new directory.");
const string game=@"D:\WeGameApps\rail_apps\ffxiv(2000340)\game";
const string version="2026.10.06.0000.0000";
const string executableHash="958B78E278AD896493C484EB313FF605AB41EDEFEF74F92B0EE078E69B281BF9";
string Hash(string file)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
if(File.ReadAllText(Path.Combine(game,"ffxivgame.ver")).Trim()!=version||Hash(Path.Combine(game,"ffxiv_dx11.exe"))!=executableHash)
    throw new InvalidDataException("Installed client pin differs; review before extracting.");
using var data=new GameData(Path.Combine(game,"sqpack"),new LuminaOptions{DefaultExcelLanguage=Language.ChineseSimplified});
object Fields(object row)
{
    var result=new Dictionary<string,object?>();
    foreach(var prop in row.GetType().GetProperties().Where(p=>p.GetIndexParameters().Length==0))
    {
        var value=prop.GetValue(row);
        result[prop.Name]=value==null?null:value.GetType().IsPrimitive||value is decimal||value is string?value:
            value.GetType().GetProperty("RowId") is{} reference?new{RowId=reference.GetValue(value),Type=value.GetType().Name}:
            new{Type=value.GetType().Name};
    }
    return result;
}
var selected=new HashSet<uint>{16493,17413,17414,17415,17416,17417,17418,17419,25774,25775,25878,25879,26187};
var actions=data.GetExcelSheet<A>()!.Where(a=>selected.Contains(a.RowId)).Select(a=>new{
    Id=a.RowId,Name=a.Name.ExtractText(),a.IsPlayerAction,a.IsPvP,a.ClassJobLevel,a.Range,a.CastType,a.EffectRange,
    ClassJob=a.ClassJob.RowId,Category=a.ClassJobCategory.RowId,ActionCategory=a.ActionCategory.RowId,
    a.CanTargetSelf,a.CanTargetHostile,a.CanTargetOwnPet,a.CanTargetPartyPet,a.TargetArea,
    CastTimeline=a.AnimationStart.RowId,EndTimeline=a.AnimationEnd.RowId,EndKey=a.AnimationEnd.IsValid?a.AnimationEnd.Value.Key.ExtractText():"",
    HitTimeline=a.ActionTimelineHit.RowId,HitKey=a.ActionTimelineHit.IsValid?a.ActionTimelineHit.Value.Key.ExtractText():"",
    Vfx=a.VFX.RowId,Description=data.GetExcelSheet<ActionTransient>()!.GetRow(a.RowId).Description.ToMacroString(),Raw=Fields(a)}).ToArray();
var pets=data.GetExcelSheet<Pet>()!.Select(p=>new{Id=p.RowId,Name=p.Name.ExtractText(),AutoAction=p.AutoAction.RowId,Abilities=p.Abilities.Select(a=>a.RowId).ToArray(),Raw=Fields(p)}).ToArray();
var names=data.GetExcelSheet<BNpcName>()!.Where(n=>n.Singular.ExtractText().Contains("分身")).Select(n=>new{Id=n.RowId,Name=n.Singular.ExtractText()}).ToArray();
var candidates=data.GetExcelSheet<BNpcBase>()!.Where(n=>n.RowId>=10470&&n.RowId<=10510).Select(n=>new{Id=n.RowId,Model=n.ModelChara.RowId,Raw=Fields(n)}).ToArray();
var statuses=data.GetExcelSheet<Status>()!.Where(s=>s.RowId is 1954 or 2723||s.Name.ExtractText().Contains("分身")).Select(s=>new{Id=s.RowId,Name=s.Name.ExtractText(),Vfx=s.VFX.RowId,Description=s.Description.ToMacroString(),Raw=Fields(s)}).ToArray();
var result=new{GameVersion=version,ExecutableSha256=executableHash,Scope="Read-only installed CN rows. Nearby BNpcBase rows are candidates, not established Bunshin mappings. Pet and BNpcName presence does not prove spawn appearance, ownership, lifecycle or animation timing.",
    Actions=actions,Pets=pets,Names=names,NearbyBNpcBases=candidates,Statuses=statuses};
Directory.CreateDirectory(output);
var path=Path.Combine(output,"catalog.json");File.WriteAllText(path,JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}));
File.WriteAllText(Path.Combine(output,"identity.json"),JsonSerializer.Serialize(new{CatalogSha256=Hash(path),GameVersion=version,ExecutableSha256=executableHash,ToolSha256=Hash(typeof(Program).Assembly.Location)},new JsonSerializerOptions{WriteIndented=true}));
Console.WriteLine(JsonSerializer.Serialize(new{output,actions=actions.Length,pets=pets.Length,names=names.Length,candidates=candidates.Length,statuses=statuses.Length}));
