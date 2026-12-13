using System.Reflection;
using System.Text.Json;
using Lumina;
using Lumina.Excel.Sheets;
using AnoMech.Core.Native.Implementations;
using System.Security.Cryptography;
using System.Runtime.InteropServices;

if(args.FirstOrDefault()=="metadata")
{
    var paths=Directory.GetFiles("Tools/NativeHostCN/Dalamud","*.dll").Concat(Directory.GetFiles(RuntimeEnvironment.GetRuntimeDirectory(),"*.dll"))
        .GroupBy(Path.GetFileName,StringComparer.OrdinalIgnoreCase).Select(group=>Path.GetFullPath(group.First()));
    using var context=new MetadataLoadContext(new PathAssemblyResolver(paths));
    var assembly=context.LoadFromAssemblyPath(Path.GetFullPath("Tools/NativeHostCN/Dalamud/FFXIVClientStructs.dll"));
    var names=new HashSet<string>{"EnvManager","EnvScene","EnvSpace","EnvLocation","EnvState","EnvSimulator","InstanceContentDirector","ContentDirector","Director","InstanceContentDragonsongsReprise","EventHandlerInfo","TimeManager","EnvSetResourceHandle","AmbientSetResourceHandle","ResourceHandle","FileAccessPath"};
    foreach(var type in assembly.GetTypes().Where(type=>names.Contains(type.Name)))
    {
        Console.WriteLine(type.FullName);
        foreach(var field in type.GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly))
            Console.WriteLine($"FIELD {field.FieldType} {field.Name} {string.Join(',',field.CustomAttributes.Select(attribute=>attribute.ToString()))}");
    }
    return;
}

using var data = new GameData(@"D:\WeGameApps\rail_apps\ffxiv(2000340)\game\sqpack", new LuminaOptions { PanicOnSheetChecksumMismatch = false });
if (args.FirstOrDefault() == "texture")
{
    if (args.Length != 2) throw new ArgumentException("Usage: texture GAME_TEXTURE_PATH");
    var texture = data.GetFile<Lumina.Data.Files.TexFile>(args[1]) ?? throw new FileNotFoundException(args[1]);
    Console.WriteLine(JsonSerializer.Serialize(new { path = args[1], texture.Header.Width, texture.Header.Height,
        sourceSha256 = Convert.ToHexString(SHA256.HashData(texture.Data)), bgra = Convert.ToBase64String(texture.ImageData) }));
    return;
}
if (args.FirstOrDefault() == "music-index")
{
    foreach(var row in data.Excel.GetSheet<BGM>())
    {
        var path=row.File.ExtractText();
        if(row.RowId is >= 900 and <= 1020 || path.Contains("Mor_02",StringComparison.OrdinalIgnoreCase) || path.Contains("ORCH_252",StringComparison.OrdinalIgnoreCase))
            Console.WriteLine(JsonSerializer.Serialize(new { row.RowId, path }));
    }
    foreach(var id in new uint[]{217,243})
    {
        var row=data.Excel.GetSheet<Orchestrion>(Lumina.Data.Language.ChineseSimplified).GetRow(id);
        Console.WriteLine(JsonSerializer.Serialize(new { id, name=row.Name.ExtractText(), path=data.Excel.GetSheet<OrchestrionPath>().GetRow(id).File.ExtractText() }));
    }
    return;
}
if (args.FirstOrDefault() == "music")
{
    var envelopes = new List<double[]>();
    foreach (var path in args.Length == 3 ? args.Skip(1).ToArray() : new[] { "music/ex4/BGM_EX4_Dungeon_Mor_02.scd", "music/ffxiv/Orchestrion/BGM_ORCH_252.scd" })
    {
        var bytes = data.GetFile(path)!.Data;
        var audio = AnoMech.Core.Game.ScdOgg.Extract(bytes, out var error);
        Console.WriteLine(JsonSerializer.Serialize(new { path, scdBytes = bytes.Length, scdSha256 = Convert.ToHexString(SHA256.HashData(bytes)),
            oggBytes = audio?.Length, oggSha256 = audio == null ? error : Convert.ToHexString(SHA256.HashData(audio)) }));
        using var reader = new NVorbis.VorbisReader(new MemoryStream(audio!), true);
        var buffer = new float[reader.SampleRate * reader.Channels / 10];
        var envelope = new List<double>();
        for (var block = 0; block < 1800; block++)
        {
            var count = reader.ReadSamples(buffer, 0, buffer.Length);
            if (count != buffer.Length) break;
            double energy = 0; for (var index = 0; index < count; index++) energy += buffer[index] * buffer[index];
            envelope.Add(Math.Sqrt(energy / count));
        }
        envelopes.Add(envelope.ToArray());
        Console.WriteLine(JsonSerializer.Serialize(new { path, reader.SampleRate, reader.Channels, duration = reader.TotalTime.TotalSeconds }));
    }
    double best = -1; var bestLag = 0;
    for (var lag = -900; lag <= 900; lag++)
    {
        var left = envelopes[0].Skip(Math.Max(0, lag)).Take(1600).ToArray();
        var right = envelopes[1].Skip(Math.Max(0, -lag)).Take(1600).ToArray();
        var length = Math.Min(left.Length, right.Length);
        var meanL = left.Take(length).Average(); var meanR = right.Take(length).Average();
        double cross = 0, powerL = 0, powerR = 0;
        for (var i = 0; i < length; i++) { var a = left[i] - meanL; var b = right[i] - meanR; cross += a * b; powerL += a * a; powerR += b * b; }
        var correlation = cross / Math.Sqrt(powerL * powerR);
        if (correlation > best) { best = correlation; bestLag = lag; }
    }
    Console.WriteLine(JsonSerializer.Serialize(new { rmsEnvelopeCorrelation = best, bestOffsetSeconds = bestLag / 10d, comparedSeconds = 160 }));
    foreach (var row in data.Excel.GetSheet<Orchestrion>(Lumina.Data.Language.ChineseSimplified))
    {
        var name = row.Name.ExtractText();
        var path = data.Excel.GetSheet<OrchestrionPath>().GetRowOrDefault(row.RowId)?.File.ExtractText();
        if (name.Contains("逆袭") || name.Contains("复仇") || path?.Contains("Mor_02") == true)
            Console.WriteLine(JsonSerializer.Serialize(new { row.RowId, name, description = row.Description.ExtractText(), path }));
    }
    return;
}
if (args.FirstOrDefault() == "--verify")
{
    if (args.Length != 2 || File.Exists(args[1])) throw new ArgumentException("Usage: --verify NEW_OUTPUT_JSON");
    var source = JsonDocument.Parse(File.ReadAllText("Sources/DSR/actors.json"));
    var checks = 0;
    var observations = new List<object>();
    foreach (var actor in source.RootElement.EnumerateArray())
    {
        var id = actor.GetProperty("id").GetUInt32();
        if (!data.Excel.GetSheet<BNpcBase>().TryGetRow(id, out var npc)) continue;
        var e = npc.NpcEquip.Value;
        var appearance = NpcSpawnAppearance.FromSheets(npc);
        var expected = new[] { e.ModelHead, e.ModelBody, e.ModelHands, e.ModelLegs, e.ModelFeet, e.ModelEars, e.ModelNeck, e.ModelWrists, e.ModelRightRing, e.ModelLeftRing };
        for (var slot = 0; slot < 10; slot++)
        {
            if ((appearance.Equipment![slot] & 0xFFFFFF) != (expected[slot] & 0xFFFFFF)) throw new InvalidDataException($"Equipment mismatch {id}/{slot}");
            checks++;
        }
        if ((appearance.MainHand & 0xFFFFFFFFFFFF) != e.ModelMainHand || (appearance.OffHand & 0xFFFFFFFFFFFF) != e.ModelOffHand || appearance.Customize!.Length != 26)
            throw new InvalidDataException($"Appearance mismatch {id}");
        checks += 3;
        if (npc.ModelChara.Value.Type is 1 or 2 && npc.NpcEquip.RowId != 0 && appearance.Equipment!.All(value => value == 0))
            throw new InvalidDataException($"Empty visible body {id}");
        observations.Add(new { id, names = actor.GetProperty("names"), model = npc.ModelChara.RowId, type = npc.ModelChara.Value.Type,
            equip = npc.NpcEquip.RowId, customize = npc.BNpcCustomize.RowId, appearance });
    }
    var music = Enumerable.Range(920, 8).Select(id =>
    {
        var row = data.Excel.GetSheet<BGM>().GetRow((uint)id);
        var path = row.File.ExtractText();
        if (!data.FileExists(path)) throw new FileNotFoundException(path);
        checks++;
        return new { id, path, readable = true };
    }).ToArray();
    var report = new { capturedUtc = DateTimeOffset.UtcNow, diskOnly = true,
        gameVersion = File.ReadAllText(@"D:\WeGameApps\rail_apps\ffxiv(2000340)\game\ffxivgame.ver").Trim(),
        executableSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(@"D:\WeGameApps\rail_apps\ffxiv(2000340)\game\ffxiv_dx11.exe"))),
        checks, actors = observations, music,
        scope = "Shared production sheet-to-appearance mapping compiled into this audit. No client execution or visible-pixel acceptance." };
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1]))!);
    File.WriteAllText(args[1], JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
    Console.WriteLine($"PASS {checks} checks, {observations.Count} actors, {music.Length} readable tracks: {args[1]}");
    return;
}
if (args.FirstOrDefault() == "types")
{
    foreach (var type in new[] { typeof(InstanceContent), typeof(Orchestrion), typeof(OrchestrionPath) }
        .Concat(typeof(BGM).Assembly.GetTypes().Where(type => type.Namespace == "Lumina.Excel.Sheets" && type.Name.Contains("BGM"))))
    {
        Console.WriteLine(type.FullName);
        foreach (var prop in type.GetProperties()) Console.WriteLine($"{prop.PropertyType} {prop.Name}");
    }
    return;
}
foreach (var id in args.Select(uint.Parse))
{
    var npc = data.Excel.GetSheet<BNpcBase>().GetRow(id);
    var equip = npc.NpcEquip.Value;
    var model = npc.ModelChara.Value;
    Console.WriteLine(JsonSerializer.Serialize(new { id, npc.Scale, modelType = model.Type, modelId = npc.ModelChara.RowId,
        equipId = equip.RowId, fields = typeof(NpcEquip).GetProperties().Where(p => p.Name != "RowId").ToDictionary(p => p.Name, p => p.GetValue(equip)?.ToString()) }));
}
