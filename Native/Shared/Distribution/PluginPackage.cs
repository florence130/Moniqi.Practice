using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace Moniqi.Distribution
{
    [DataContract]
    internal sealed class PluginPackage
    {
        [DataMember(Name = "entry", IsRequired = true)] private string entry = "";
        [DataMember(Name = "build", IsRequired = true)] private string[] build = Array.Empty<string>();
        [DataMember(Name = "manifest", IsRequired = true)] private string manifest = "";
        [DataMember(Name = "license", IsRequired = true)] private string license = "";
        [DataMember(Name = "notice", IsRequired = true)] private string notice = "";

        internal static IReadOnlyList<string> Files { get; } = Read();

        private static IReadOnlyList<string> Read()
        {
            using var stream = typeof(PluginPackage).Assembly.GetManifestResourceStream("Moniqi.PluginPackage.json")
                ?? throw new InvalidDataException("Missing embedded plugin package layout.");
            var value = new DataContractJsonSerializer(typeof(PluginPackage)).ReadObject(stream) as PluginPackage
                ?? throw new InvalidDataException("Invalid plugin package layout.");
            var files = new[] { value.entry, value.manifest }.Concat(value.build).Concat(new[] { value.license, value.notice }).ToArray();
            if (files.Any(file => string.IsNullOrWhiteSpace(file) || Path.GetFileName(file) != file) ||
                files.Distinct(StringComparer.OrdinalIgnoreCase).Count() != files.Length)
                throw new InvalidDataException("Invalid plugin package file name.");
            return Array.AsReadOnly(files);
        }
    }
}
