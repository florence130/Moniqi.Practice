using System.Collections;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Moniqi.Distribution;
using static FrameworkPlugin;

internal static class CandidateCheck
{
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    internal static void Run(string channel, string host, string folder, string game)
    {
        CheckFiles(folder);
        var dll = Path.Combine(host, "Dalamud.dll");
        var framework = LoadFramework(dll);
        var path = Path.Combine(folder, "tataruhelper.dll");
        CheckManifest(framework, path);
        using var loader = OpenPlugin(framework, path, out var plugin, out var context);
        CheckBinding(channel, framework, game, plugin, context);
        CheckEntry(framework, plugin);
        CheckDependencies(folder, context);
        CheckScenarios(plugin);
        CheckJobs(plugin);
        Console.WriteLine($"PASS {channel} {framework.GetName().Version} · {plugin.GetName().Version} · {FileHash(path)}");
    }

    private static void CheckFiles(string folder)
    {
        var names = Directory.EnumerateFileSystemEntries(folder).Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);
        if (!names.SetEquals(PluginPackage.Files))
            throw new InvalidDataException($"Package mismatch. Missing [{string.Join(", ", PluginPackage.Files.Except(names))}] " +
                $"unexpected [{string.Join(", ", names.Except(PluginPackage.Files))}].");
        foreach (var name in names)
            if (new FileInfo(Path.Combine(folder, name!)).Length == 0) throw new InvalidDataException($"Empty {name}.");
        using var deps = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "tataruhelper.deps.json")));
        var target = deps.RootElement.GetProperty("runtimeTarget").GetProperty("name").GetString()!;
        var files = deps.RootElement.GetProperty("targets").GetProperty(target).EnumerateObject()
            .Where(lib => lib.Value.TryGetProperty("runtime", out _))
            .SelectMany(lib => lib.Value.GetProperty("runtime").EnumerateObject())
            .Select(file => Path.GetFileName(file.Name)).ToHashSet(StringComparer.Ordinal);
        if (!files.SetEquals(PluginPackage.Files.Where(name => name.EndsWith(".dll", StringComparison.Ordinal))))
            throw new InvalidDataException("Runtime assembly list disagrees with the package layout.");
    }

    private static void CheckManifest(Assembly framework, string path)
    {
        var type = framework.GetType("Dalamud.Plugin.Internal.Types.Manifest.LocalPluginManifest", true)!;
        var manifest = type.GetMethod("Load", Static, [typeof(FileInfo)])!
            .Invoke(null, [new FileInfo(Path.ChangeExtension(path, ".json"))])!;
        object? Read(string name) => type.GetProperty(name)?.GetValue(manifest) ?? type.GetField(name)?.GetValue(manifest);
        var identity = AssemblyName.GetAssemblyName(path);
        if (identity.Name != "tataruhelper" || !Equals(Read("InternalName"), identity.Name) ||
            !Equals(Read("DalamudApiLevel"), 15) || !Equals(Read("AssemblyVersion")?.ToString(), identity.Version?.ToString()))
            throw new InvalidDataException("Plugin identity, version or API level mismatch.");
    }

    private static void CheckBinding(string channel, Assembly framework, string game, Assembly plugin, AssemblyLoadContext context)
    {
        var binding = plugin.GetType("AnoMech.Cn.CnBuildBinding", true)!;
        var structsPath = Path.Combine(Path.GetDirectoryName(framework.Location)!, "FFXIVClientStructs.dll");
        var structs = context.LoadFromAssemblyName(AssemblyName.GetAssemblyName(structsPath));
        var accepted = binding.GetMethod("ValidateLoaded", Static)!.Invoke(null,
            [Path.GetFileName(game), FileHash(game), FileHash(structs.Location), FileHash(framework.Location), framework, structs]);
        if (!Equals(accepted, channel)) throw new InvalidDataException("Host channel mismatch.");
        binding.GetMethod("CheckReferences", Static)!.Invoke(null, [plugin]);
    }

    private static void CheckEntry(Assembly framework, Assembly plugin)
    {
        var local = framework.GetType("Dalamud.Plugin.Internal.Types.LocalPlugin", true)!;
        var entry = local.GetMethod("FindPluginImpl", Static)!.Invoke(null, [plugin]) as Type;
        var contract = framework.GetType("Dalamud.Plugin.IDalamudPlugin", true)!;
        var implementation = plugin.GetTypes().Single(type => type.IsClass && !type.IsAbstract && contract.IsAssignableFrom(type));
        if (entry != implementation || entry.FullName != "AnoMech.Plugin") throw new InvalidDataException("Missing plugin entry point.");
        var service = framework.GetType("Dalamud.IoC.PluginServiceAttribute", true)!;
        var properties = entry.GetProperties(Static).Where(property => property.IsDefined(service)).ToArray();
        if (properties.Length == 0 || properties.Any(property => property.SetMethod == null || property.PropertyType.Assembly != framework))
            throw new InvalidDataException("Unresolved plugin services.");
        Console.WriteLine($"{entry.FullName} · {properties.Length} service properties · {plugin.GetTypes().Length} types");
    }

    private static void CheckDependencies(string folder, AssemblyLoadContext context)
    {
        foreach (var file in PluginPackage.Files.Where(file => file.EndsWith(".dll", StringComparison.Ordinal)))
        {
            var path = Path.Combine(folder, file);
            var loaded = context.LoadFromAssemblyName(AssemblyName.GetAssemblyName(path));
            if (loaded.ManifestModule.ModuleVersionId != ReadModuleId(path))
                throw new InvalidDataException($"Unexpected assembly resolved for {file}.");
        }
    }

    private static Guid ReadModuleId(string path)
    {
        using var file = File.OpenRead(path);
        using var reader = new System.Reflection.PortableExecutable.PEReader(file);
        var metadata = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(reader);
        return metadata.GetGuid(metadata.GetModuleDefinition().Mvid);
    }

    private static void CheckScenarios(Assembly plugin)
    {
        var catalog = plugin.GetType("AnoMech.Scenarios.ScenarioCatalog", true)!;
        var menu = catalog.GetMethod("Create", Static)!.Invoke(null, null);
        int Count(object? collection) => ((IEnumerable)collection!).Cast<object>().Count();
        var menus = Count(catalog.GetProperty("Scenarios")!.GetValue(menu));
        var rooms = Count(plugin.GetType("AnoMech.Multiplayer.ProjectRoomDuty", true)!.GetField("All", Static)!.GetValue(null));
        var local = Count(plugin.GetType("AnoMech.Control.DutyRegistry", true)!.GetField("LocalDuties", Static)!.GetValue(null));
        if ((menus, local, rooms) != (58, 7, 73)) throw new InvalidDataException($"Catalog mismatch ({menus}, {local}, {rooms}).");
        using var adapter = plugin.GetManifestResourceStream("Moniqi.BossMod.Payload.Moniqi.BossModAdapter.dll");
        if (adapter == null || adapter.Length == 0) throw new InvalidDataException("Missing BossMod adapter.");
        Console.WriteLine($"{menus} menu entries · {local} local families · {rooms} room factories");
    }

    private static void CheckJobs(Assembly plugin)
    {
        var type = plugin.GetType("AnoMech.Control.EmbeddedJobEngine", true)!;
        using var engine = (IDisposable)Activator.CreateInstance(type)!;
        var dispatch = type.GetMethod("Dispatch")!.CreateDelegate<Func<object, JsonElement>>(engine);
        var jobs = dispatch(new { op = "catalog" }).GetProperty("jobs").EnumerateArray()
            .Select(row => row.GetProperty("job").GetString()!).ToHashSet(StringComparer.Ordinal);
        if (jobs.Count != 21 || jobs.Contains("BLU")) throw new InvalidDataException("Unexpected job catalog.");
        foreach (var job in jobs)
        {
            dispatch(new { op = "create", id = job, job });
            if (dispatch(new { op = "actions", id = job }).GetProperty("actions").GetArrayLength() == 0)
                throw new InvalidDataException($"No actions for {job}.");
            dispatch(new { op = "dispose", id = job });
        }
        Console.WriteLine($"{jobs.Count} embedded job models loaded with actions");
    }
}
