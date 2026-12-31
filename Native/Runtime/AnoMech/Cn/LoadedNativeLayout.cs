using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;

namespace AnoMech.Cn;

// The launcher may already carry another Cecil version. Keep both the reader and
// its dependency out of the host's resolution context, even for stream-loaded plugins.
internal static class LoadedNativeLayout
{
    private sealed class ReaderContext() : AssemblyLoadContext("Moniqi native layout", isCollectible: true)
    {
        protected override Assembly? Load(AssemblyName name)
        {
            if (name.Name is not ("Moniqi.NativeLayout" or "Mono.Cecil")) return null;
            using var stream = Resource($"Moniqi.Metadata.{name.Name}.dll");
            return LoadFromStream(stream);
        }
    }

    private static Stream Resource(string name) => typeof(LoadedNativeLayout).Assembly.GetManifestResourceStream(name)
        ?? throw new InvalidDataException($"Missing embedded {name}.");

    private static readonly object Gate = new();
    private static (string Hash, string Expected)? verified;

    internal static bool Matches(string library, string hash, string expected)
    {
        lock (Gate)
        {
            if (verified == (hash, expected)) return true;
            var context = new ReaderContext();
            try
            {
                using var reader = new StreamReader(Resource("Moniqi.NativeReferences.tsv"));
                var references = new List<string>();
                while (reader.ReadLine() is { } line)
                    if (line.Length > 0) references.Add(line);
                var type = context.LoadFromAssemblyName(new("Moniqi.NativeLayout"))
                    .GetType("Moniqi.Compatibility.NativeLayout", throwOnError: true)!;
                var fingerprint = type.GetMethod("Fingerprint", BindingFlags.NonPublic | BindingFlags.Static)!
                    .CreateDelegate<Func<string, IEnumerable<string>, string?>>();
                if (expected is not { Length: 64 } || fingerprint(library, references) != expected) return false;
                verified = (hash, expected);
                return true;
            }
            finally { context.Unload(); }
        }
    }
}
