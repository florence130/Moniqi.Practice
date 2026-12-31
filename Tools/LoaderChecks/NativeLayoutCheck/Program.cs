using Moniqi.Compatibility;
using Mono.Cecil;
using System.Text;

if (args.Length < 3) throw new ArgumentException("Expected plugin DLL, framework directory and ABI reference file.");
using var plugin = File.OpenRead(args[0]);
var references = NativeLayout.References(plugin);
var native = Path.Combine(args[1], "FFXIVClientStructs.dll");
var digest = NativeLayout.Fingerprint(native, references) ?? throw new InvalidDataException("Missing native type.");
Console.WriteLine($"{references.Length} types, {references.Sum(s => s.Count(c => c == '\t'))} members, ABI {digest}");
if (args.Length == 4 && args[3] == "--write")
    File.WriteAllText(args[2], string.Join('\n', references) + "\n", new UTF8Encoding(false));
else
{
    using var module = ModuleDefinition.ReadModule(args[0]);
    var table = module.Resources.OfType<EmbeddedResource>().Single(r => r.Name == "Moniqi.NativeReferences.tsv");
    using var reader = new StreamReader(table.GetResourceStream());
    if (args.Length != 4 || !references.SequenceEqual(File.ReadLines(args[2])) || args[3] != digest ||
        !references.SequenceEqual(reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(s => s.TrimEnd('\r'))))
        throw new InvalidDataException("Native references or layout changed. Review both loader contracts before packaging.");
}
