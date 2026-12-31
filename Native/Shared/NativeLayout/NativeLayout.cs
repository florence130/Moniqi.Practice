using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Mono.Cecil;

namespace Moniqi.Compatibility;

// Inspect metadata only. The desktop and the loaded plugin compare the same
// ABI surface, including the plugin's embedded adapter.
internal static class NativeLayout
{
    internal static string[] References(Stream plugin)
    {
        var references = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        void Scan(Stream input, bool includeAdapter)
        {
            using var module = ModuleDefinition.ReadModule(input);
            foreach (var type in module.GetTypeReferences().Where(IsNative))
                if (!references.ContainsKey(type.FullName)) references.Add(type.FullName, new SortedSet<string>(StringComparer.Ordinal));
            foreach (var member in module.GetMemberReferences())
            {
                var owner = member.DeclaringType?.GetElementType();
                if (owner == null || !IsNative(owner)) continue;
                references[owner.FullName].Add((member is FieldReference ? "F:" : "M:") + member.Name);
            }
            if (!includeAdapter) return;
            var adapter = module.Resources.OfType<EmbeddedResource>().Single(r =>
                r.Name == "Moniqi.BossMod.Payload.Moniqi.BossModAdapter.dll");
            using var payload = new MemoryStream(adapter.GetResourceData(), false);
            Scan(payload, false);
        }
        Scan(plugin, true);
        return references.Select(p => string.Join("\t", new[] { p.Key }.Concat(p.Value))).ToArray();
    }

    private static bool IsNative(TypeReference type) => type.Scope?.Name == "FFXIVClientStructs";

    internal static string Fingerprint(string library, IEnumerable<string> references)
    {
        using var module = ModuleDefinition.ReadModule(library);
        var types = module.GetTypes().ToDictionary(t => t.FullName, StringComparer.Ordinal);
        var rows = new StringBuilder();
        foreach (var line in references)
        {
            var parts = line.Split('\t');
            if (!types.TryGetValue(parts[0], out var type)) return null;
            var used = new HashSet<string>(parts.Skip(1), StringComparer.Ordinal);
            // Enum flag names differ between .NET Framework and .NET 10. Hash their wire values.
            rows.Append(FormattableString.Invariant($"{type.FullName}|{type.BaseType}|{(int)(type.Attributes & TypeAttributes.LayoutMask)}|{type.PackingSize}|{type.ClassSize}\n"));
            // Sequential offsets depend on preceding fields. Enum constants can be
            // inlined by the compiler without leaving a member reference.
            var fields = type.Fields.Where(f => type.IsEnum || type.IsSequentialLayout && !f.IsStatic || used.Contains("F:" + f.Name));
            if (!type.IsSequentialLayout) fields = fields.OrderBy(f => f.Name, StringComparer.Ordinal);
            foreach (var field in fields)
            {
                var value = field.HasConstant ? Convert.ToString(field.Constant, CultureInfo.InvariantCulture) : "";
                rows.Append(FormattableString.Invariant($"F|{field.Name}|{field.FieldType}|{field.Offset}|{(int)field.Attributes}|{value}\n"));
            }
            foreach (var method in type.Methods.Where(m => used.Contains("M:" + m.Name)).OrderBy(m => m.FullName, StringComparer.Ordinal))
                rows.Append(FormattableString.Invariant($"M|{method.FullName}|{(int)method.Attributes}|{(int)method.CallingConvention}|{method.GenericParameters.Count}\n"));
        }
        using var hash = SHA256.Create();
        return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(rows.ToString()))).Replace("-", "");
    }
}
