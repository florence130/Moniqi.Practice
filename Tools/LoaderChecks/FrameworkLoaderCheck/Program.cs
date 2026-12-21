using System.Collections;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;

// Run in separate processes so the two frameworks cannot share loaded assemblies.
// Inputs are the isolated profiles created by verify-practice-logins.ps1.
if (args.Length is < 2 or > 3 || args[0] is not ("blue" or "soil" or "soil-config") ||
    args.Length == 3 && (args[0] == "blue" || !System.Text.RegularExpressions.Regex.IsMatch(args[2], @"\A[0-9]{2}(-[0-9]{2}){3}\z")))
    throw new ArgumentException("Expected blue, soil or soil-config, the login fixture directory and an optional Soil release.");
var work = Path.GetFullPath(args[1]);
if (!File.Exists(Path.Combine(work, "results.json"))) throw new InvalidDataException("Run the login checks first.");
var soil = args[0] != "blue";
var root = Path.Combine(work, soil ? "橙月 fixture" : "蓝月 fixture");
using var receipt = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "moniqi-release.json")));
string Field(string name) => receipt.RootElement.GetProperty(name).GetString() ?? throw new InvalidDataException(name);
var host = soil ? Path.Combine(root, "addon", "Hooks", args.Length == 3 ? args[2] : Field("soilRelease"))
                : Path.Combine(root, "moniqi-framework", Field("frameworkVersion"));
var pluginPath = Path.Combine(root, "installedPlugins", "tataruhelper", Field("version"), "tataruhelper.dll");
if (args[0] == "soil-config")
{
    var launcher = Directory.GetDirectories(Path.Combine(root, "moniqi-launcher", "soil")).Single();
    Assembly LauncherAssembly(string name) => Assembly.LoadFrom(Path.Combine(launcher, "current", $"XIVLauncher.{name}.dll"));
    var paths = LauncherAssembly("Core").GetType("XIVLauncher.Core.AppPaths", true)!;
    var store = LauncherAssembly("Settings").GetType("XIVLauncher.Settings.JsonSettingsStore", true)!;
    var updater = LauncherAssembly("Dalamud").GetType("XIVLauncher.Dalamud.DalamudUpdater", true)!;
    // The upstream settings reader can move a broken file. Give it only a disposable copy.
    var copy = Directory.CreateTempSubdirectory("moniqi-soil-config-");
    try
    {
        var file = Path.Combine(copy.FullName, "launcherConfig.json");
        File.Copy(Path.Combine(root, "launcherConfig.json"), file);
        using var config = JsonDocument.Parse(File.ReadAllBytes(file));
        var game = config.RootElement.GetProperty("Game");
        var appPaths = paths.GetMethod("Create")!.Invoke(null, [copy.FullName, null]);
        var reader = Activator.CreateInstance(store, appPaths)!;
        store.GetMethod("Load")!.Invoke(reader, null);
        dynamic settings = store.GetProperty("Settings")!.GetValue(reader)!;
        DirectoryInfo? selected = game.TryGetProperty("WeGamePath", out var path) ? settings.Game.WeGamePath : settings.Game.GamePath;
        if (!File.Exists(file) || settings.SchemaVersion != 4 || !settings.Dalamud.Enabled ||
            !string.Equals(selected?.FullName, path.ValueKind == JsonValueKind.String ? path.GetString() : game.GetProperty("GamePath").GetString(),
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The official launcher could not read the prepared game path or Dalamud setting.");
        Console.WriteLine("Soil JsonSettingsStore accepted the v4 game path and enabled Dalamud.");
        if (updater.GetMethod("CheckDalamudIntegrity")!.Invoke(null, [new DirectoryInfo(host)]) is not true)
            throw new InvalidDataException("The official launcher rejected the installed hooks.");
        Console.WriteLine("Soil DalamudUpdater accepted the complete hooks tree.");
    }
    finally { copy.Delete(recursive: true); }
    return;
}

using (var stream = File.OpenRead(pluginPath))
    if (!string.Equals(Convert.ToHexString(SHA256.HashData(stream)),
        receipt.RootElement.GetProperty("files").GetProperty("tataruhelper.dll").GetString(), StringComparison.OrdinalIgnoreCase))
        throw new InvalidDataException("The fixture does not contain the recorded plugin.");
// The game normally provides the host's dependency graph. Resolve only from the
// installed framework's own .deps.json, leaving plugin-private dependencies to its loader.
var frameworkPath = Path.Combine(host, "Dalamud.dll");
var dependencies = new AssemblyDependencyResolver(frameworkPath);
AssemblyLoadContext.Default.Resolving += (context, name) =>
    dependencies.ResolveAssemblyToPath(name) is { } file ? context.LoadFromAssemblyPath(file) : null;
var framework = AssemblyLoadContext.Default.LoadFromAssemblyPath(frameworkPath);
const BindingFlags anyStatic = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
static object? ReadMember(object value, string name)
{
    const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    var type = value.GetType();
    return type.GetProperty(name, flags)?.GetValue(value) ?? type.GetField(name, flags)?.GetValue(value);
}
var configFile = Path.Combine(root, "dalamudConfig.json");
var configReader = framework.GetType("Dalamud.Configuration.Internal.DalamudConfiguration", true)!;
var text = File.ReadAllText(configFile);
object configObject;
if (soil)
{
    configObject = configReader.GetMethod("Deserialize", anyStatic, [typeof(string)])!.Invoke(null, [text])!;
}
else
{
    // Blue's Load also initializes persistent storage. Use its own serializer and settings in memory.
    var settings = configReader.GetField("SerializerSettings", anyStatic)!.GetValue(null)!;
    var json = settings.GetType().Assembly.GetType("Newtonsoft.Json.JsonConvert", true)!;
    configObject = json.GetMethod("DeserializeObject", [typeof(string), typeof(Type), settings.GetType()])!
        .Invoke(null, [text, configReader, settings])!;
}
var listName = soil ? "RepoList" : "ThirdRepoList";
var repositories = (IEnumerable?)ReadMember(configObject, listName) ?? throw new InvalidDataException(listName);
if (repositories.Cast<object>().Count(item => Equals(ReadMember(item, "Url"), Field("pluginRepository")) &&
    ReadMember(item, "IsEnabled") is true) != 1)
    throw new InvalidDataException("Expected one enabled repository in the framework's native settings.");
var manifestClass = framework.GetType("Dalamud.Plugin.Internal.Types.Manifest.LocalPluginManifest", true)!;
var manifest = manifestClass.GetMethod("Load", anyStatic, [typeof(FileInfo)])!
    .Invoke(null, [new FileInfo(Path.ChangeExtension(pluginPath, ".json"))])!;
if (!Equals(ReadMember(manifest, "InternalName"), "tataruhelper") ||
    !Equals(ReadMember(manifest, "InstalledFromUrl"), Field("pluginRepository")) ||
    !Equals(ReadMember(manifest, "DalamudApiLevel"), 15) ||
    !Equals(ReadMember(manifest, "AssemblyVersion")?.ToString(), Field("version")))
    throw new InvalidDataException("The native plugin manifest reader returned an unexpected version or repository.");
Console.WriteLine($"{listName} and the installed plugin manifest agree under the host's own readers.");
var loaderType = framework.GetType("Dalamud.Plugin.Internal.Loader.PluginLoader", true)!;
var configType = framework.GetType("Dalamud.Plugin.Internal.Loader.LoaderConfig", true)!;
var localType = framework.GetType("Dalamud.Plugin.Internal.Types.LocalPlugin", true)!;
const BindingFlags internalStatic = BindingFlags.NonPublic | BindingFlags.Static;
var configure = localType.GetMethod("SetupLoaderConfig", internalStatic)!.CreateDelegate(typeof(Action<>).MakeGenericType(configType));
using var loader = (IDisposable)loaderType.GetMethod("CreateFromAssemblyFile")!.Invoke(null, [pluginPath, configure])!;
var context = (AssemblyLoadContext)loaderType.GetProperty("LoadContext")!.GetValue(loader)!;
var plugin = (Assembly)loaderType.GetMethod("LoadDefaultAssembly")!.Invoke(loader, null)!;
if (plugin.ManifestModule.ModuleVersionId != Guid.Parse(Field("pluginBuildId")))
    throw new InvalidDataException("Loaded the wrong plugin build.");
var binding = plugin.GetType("AnoMech.Cn.CnBuildBinding", true)!;
static string FileHash(string path)
{
    using var stream = File.OpenRead(path);
    return Convert.ToHexString(SHA256.HashData(stream));
}
var structsPath = Path.Combine(host, "FFXIVClientStructs.dll");
var version = framework.GetName().Version;
var channel = binding.GetMethod("Validate", anyStatic)!.Invoke(null, ["ffxiv_dx11.exe", Field("gameHash"),
    FileHash(structsPath), FileHash(frameworkPath), version, AssemblyName.GetAssemblyName(structsPath).Version]);
if (!Equals(channel, args[0])) throw new InvalidDataException("The plugin rejected its host channel.");
binding.GetMethod("ValidatePluginTarget", anyStatic)!.Invoke(null, [channel, version]);
Console.WriteLine($"Verified plugin binding for {args[0]} {Path.GetFileName(host)}.");
if (localType.GetMethod("FindPluginImpl", internalStatic)!.Invoke(null, [plugin]) is not Type entry)
    throw new InvalidDataException("The framework did not recognize a plugin entry point.");
Console.WriteLine($"Discovered {entry.FullName} using the host's LocalPlugin configuration.");
var required = new[] { "Dalamud", "FFXIVClientStructs", "Lumina", "Lumina.Excel", "Dalamud.Bindings.ImGui",
    "AnoMech.Relay", "InteropGenerator.Runtime", "NAudio.Core", "NVorbis" };
var references = plugin.GetReferencedAssemblies();
foreach (var name in required)
{
    var reference = references.Single(x => x.Name == name);
    var resolved = context.LoadFromAssemblyName(reference);
    if (resolved.GetName().Version != reference.Version)
        throw new InvalidDataException($"{name} expected {reference.Version}, loaded {resolved.GetName().Version}.");
    Console.WriteLine($"{name} {reference.Version} resolved.");
}
Console.WriteLine($"{args[0]} {plugin.ManifestModule.ModuleVersionId} resolved {plugin.GetTypes().Length} plugin types.");
