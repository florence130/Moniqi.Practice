using System.Security.Cryptography;
using System.Text.Json;
using Lumina;
using Lumina.Data;
using Lumina.Excel.Sheets;
using GameAction = Lumina.Excel.Sheets.Action;

const string game=@"D:\WeGameApps\rail_apps\ffxiv(2000340)\game";
const string version="2026.10.06.0000.0000";
const string executableHash="958B78E278AD896493C484EB313FF605AB41EDEFEF74F92B0EE078E69B281BF9";
const string sourcePin="a880ff8721bc1f159bbadb1b8276b428f72a6fd7";
string Hash(string file)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
if(File.ReadAllText(Path.Combine(game,"ffxivgame.ver")).Trim()!=version || Hash(Path.Combine(game,"ffxiv_dx11.exe"))!=executableHash)
    throw new InvalidDataException("Installed CN build identity changed.");
using var data=new GameData(Path.Combine(game,"sqpack"),new LuminaOptions {DefaultExcelLanguage=Language.ChineseSimplified});
var actions=data.GetExcelSheet<GameAction>()!;
if(args.Length==3 && args[0]=="--actions")
{
    var destination=args[2];if(File.Exists(destination))throw new IOException("Preserve existing action observation.");
    var selectedActionIds=args[1].Split(',').Select(uint.Parse).Distinct().Order().ToArray();
    if(selectedActionIds.Length is 0 or >100)throw new ArgumentException("Select between 1 and 100 distinct action IDs.");
    var english=data.GetExcelSheet<GameAction>(Language.English);
    var nativeDescriptions=data.GetExcelSheet<ActionTransient>()!;
    var result=new {GameVersion=version,ExecutableSha256=executableHash,SourceCommit=sourcePin,
        ExtractorSha256=Hash("Tools/JobEngineCnAudit/Program.cs"),Actions=selectedActionIds.Select(id=>
        {
            if(!actions.TryGetRow(id,out var row))throw new InvalidDataException("Missing native Action row: "+id);
            return new {Id=id,Name=row.Name.ExtractText(),EnglishName=english?.GetRow(id).Name.ExtractText(),row.Range,row.CastType,row.EffectRange,
                AttackType=row.AttackType.RowId,row.CanTargetSelf,row.CanTargetParty,row.CanTargetAlly,row.CanTargetHostile,row.IsPlayerAction,row.IsPvP,
                CastSeconds=row.Cast100ms/10m,RecastSeconds=row.Recast100ms/10m,row.TargetArea,row.NeedToFaceTarget,
                Level=row.ClassJobLevel,Category=row.ClassJobCategory.RowId,Job=row.ClassJob.RowId,
                Description=nativeDescriptions.GetRow(id).Description.ExtractText(),DescriptionMarkup=nativeDescriptions.GetRow(id).Description.ToMacroString()};
        }).ToArray()};
    File.WriteAllText(destination,JsonSerializer.Serialize(result,new JsonSerializerOptions {WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping})+"\n");
    Console.WriteLine(JsonSerializer.Serialize(new {destination,sha256=Hash(destination),actions=result.Actions.Length}));return;
}
if(args.Length==2 && args[0]=="--inspect-job")
{
    var job=data.GetExcelSheet<ClassJob>()!.GetRow(uint.Parse(args[1]));
    Console.WriteLine(JsonSerializer.Serialize(new {Id=job.RowId,LimitBreak1=job.LimitBreak1.RowId,LimitBreak2=job.LimitBreak2.RowId,LimitBreak3=job.LimitBreak3.RowId}));return;
}
if(args.Length==2 && args[0]=="--inspect-name")
{
    var matches=actions.Where(a=>a.Name.ExtractText()==args[1]).Select(a=>new {Id=a.RowId,Name=a.Name.ExtractText(),Level=a.ClassJobLevel,Category=a.ClassJobCategory.RowId,a.IsPlayerAction,a.IsPvP});
    Console.WriteLine(JsonSerializer.Serialize(matches));return;
}
if(args.Length==2&&args[0]=="--bridge-data")
{
    var destination=args[1];if(File.Exists(destination))throw new IOException("Preserve existing bridge observation.");
    using var input=JsonDocument.Parse(File.ReadAllText("Sources/Combat/all-jobs-source-index.json"));
    var englishActions=data.GetExcelSheet<GameAction>(Language.English)!;
    var englishStatuses=data.GetExcelSheet<Status>(Language.English)!;
    var linked=input.RootElement.GetProperty("jobs").EnumerateArray().SelectMany(j=>j.GetProperty("actions").EnumerateArray())
        .Where(a=>a.GetProperty("id").ValueKind==JsonValueKind.Number).Select(a=>a.GetProperty("id").GetUInt32())
        .Concat(input.RootElement.GetProperty("jobs").EnumerateArray().Select(j=>j.GetProperty("job").GetString()!).SelectMany(job=>
            System.Text.RegularExpressions.Regex.Matches(File.ReadAllText("Sources/Combat/External/xivintheshell/src/Game/Data/Jobs/"+job+".ts"),@"\bid\s*:\s*(\d+)").Select(m=>uint.Parse(m.Groups[1].Value))))
        .Append(7u).Append(17915u).Distinct().Order();
    var result=new {GameVersion=version,ExecutableSha256=executableHash,SourceCommit=sourcePin,
        Actions=linked.Select(id=>{var row=actions.GetRow(id);return new {Id=id,Name=row.Name.ExtractText(),EnglishName=englishActions?.GetRow(id).Name.ExtractText(),row.Range,row.CastType,row.EffectRange,
            AttackType=row.AttackType.RowId,row.CanTargetSelf,row.CanTargetParty,row.CanTargetAlly,row.CanTargetHostile,row.IsPlayerAction,row.IsPvP,
            CastSeconds=row.Cast100ms/10m,RecastSeconds=row.Recast100ms/10m};}).ToArray(),
        Statuses=data.GetExcelSheet<Status>()!.Where(s=>s.Name.ExtractText().Length>0).Select(s=>new {Id=s.RowId,Name=s.Name.ExtractText(),EnglishName=englishStatuses?.GetRow(s.RowId).Name.ExtractText(),Description=s.Description.ExtractText()}).ToArray()};
    File.WriteAllText(destination,JsonSerializer.Serialize(result,new JsonSerializerOptions {WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}));
    Console.WriteLine(JsonSerializer.Serialize(new{destination,sha256=Hash(destination),actions=result.Actions.Length,statuses=result.Statuses.Length}));return;
}
var output="Sources/Combat/cn-all-jobs-linked-actions-v2.json";
if(File.Exists(output))throw new IOException("Preserve the existing CN observation; choose a new evidence version before re-extracting.");
using var source=JsonDocument.Parse(File.ReadAllText("Sources/Combat/all-jobs-source-index.json"));
if(source.RootElement.GetProperty("sourceCommit").GetString()!=sourcePin)throw new InvalidDataException("Source pin changed.");
var ids=source.RootElement.GetProperty("jobs").EnumerateArray().SelectMany(j=>j.GetProperty("actions").EnumerateArray())
    .Where(a=>a.GetProperty("id").ValueKind==JsonValueKind.Number && a.GetProperty("id").GetUInt32()>0)
    .Select(a=>a.GetProperty("id").GetUInt32()).Append(36974u).Append(4246u).Distinct().Order().ToArray();
var descriptions=data.GetExcelSheet<ActionTransient>()!;
var rows=ids.Select(id=>{
    var action=actions.GetRow(id);
    var description=descriptions.GetRow(id).Description;
    return new {Id=id,Name=action.Name.ExtractText(),action.IsPlayerAction,action.IsPvP,Level=action.ClassJobLevel,
        Job=action.ClassJob.RowId,Category=action.ClassJobCategory.RowId,action.PrimaryCostType,action.PrimaryCostValue,
        CastSeconds=action.Cast100ms/10m,RecastSeconds=action.Recast100ms/10m,action.MaxCharges,
        DescriptionPlain=description.ExtractText(),DescriptionMacro=description.ToMacroString()};
}).ToArray();
var document=new {Utc=DateTimeOffset.UtcNow,GameVersion=version,ExecutableSha256=executableHash,SourceCommit=sourcePin,
    Scope="Actual installed CN rows for every positive source Action ID, including transformed actions with IsPlayerAction=false. A row match is not effect implementation, unlock permission, or calibration.",
    ExtractorSha256=Hash("Tools/JobEngineCnAudit/Program.cs"),Rows=rows};
File.WriteAllText(output,JsonSerializer.Serialize(document,new JsonSerializerOptions {WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping})+"\n");
Console.WriteLine(JsonSerializer.Serialize(new {rows=rows.Length,named=rows.Count(r=>r.Name.Length>0),transformedOrNonPlayer=rows.Count(r=>!r.IsPlayerAction),sha256=Hash(output)}));
