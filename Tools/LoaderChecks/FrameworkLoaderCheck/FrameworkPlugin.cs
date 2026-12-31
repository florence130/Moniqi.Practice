using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;

internal static class FrameworkPlugin
{
    internal static Assembly LoadFramework(string dll)
    {
        var resolver = new AssemblyDependencyResolver(dll);
        AssemblyLoadContext.Default.Resolving += (context, name) =>
            resolver.ResolveAssemblyToPath(name) is { } file ? context.LoadFromAssemblyPath(file) : null;
        return AssemblyLoadContext.Default.LoadFromAssemblyPath(dll);
    }

    internal static string FileHash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    internal static IDisposable OpenPlugin(Assembly framework, string path, out Assembly plugin, out AssemblyLoadContext context)
    {
        var loaderType = framework.GetType("Dalamud.Plugin.Internal.Loader.PluginLoader", true)!;
        var configType = framework.GetType("Dalamud.Plugin.Internal.Loader.LoaderConfig", true)!;
        var localType = framework.GetType("Dalamud.Plugin.Internal.Types.LocalPlugin", true)!;
        var configure = localType.GetMethod("SetupLoaderConfig", BindingFlags.NonPublic | BindingFlags.Static)!
            .CreateDelegate(typeof(Action<>).MakeGenericType(configType));
        var loader = (IDisposable)loaderType.GetMethod("CreateFromAssemblyFile")!.Invoke(null, [path, configure])!;
        context = (AssemblyLoadContext)loaderType.GetProperty("LoadContext")!.GetValue(loader)!;
        plugin = (Assembly)loaderType.GetMethod("LoadDefaultAssembly")!.Invoke(loader, null)!;
        return loader;
    }
}
