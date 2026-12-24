using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;

namespace Moniqi.Desktop
{
    internal sealed class ChairFiles
    {
        internal readonly Dictionary<string, ChairProfile> Rules = new Dictionary<string, ChairProfile>();
        internal DieMoeSource DieMoe;
        internal bool CacheUnavailable;

        internal static Dictionary<string, ChairProfile> Restore(IDictionary<string, string> saved, string directory, string bundled)
        {
            var found = FindSelected(saved, directory, bundled);
            foreach (var group in new[] { "U6a", "U7a" })
            {
                string selected = null;
                saved?.TryGetValue(group, out selected);
                if (found.ContainsKey(group)) continue;
                // An older console may have saved the preferences without our digest fields.
                foreach (var digest in group == "U6a" ? new[] { ChairProfile.Six } : new[] { ChairProfile.Seven, ChairProfile.SevenDieMoe })
                {
                    if (selected != null && selected != digest) continue;
                    try
                    {
                        using var input = File.OpenRead(Path.Combine(directory, "ReadOnly", digest + ".xml"));
                        var profile = ChairProfile.Load(input);
                        if (profile?.Group != group || profile.Digest != digest) continue;
                        found[group] = profile;
                        break;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException) { }
                }
            }
            return found;
        }

        // Only fill missing duties. A saved selection may be recovered from another
        // installation, but must never be replaced with a different rule version.
        internal static ChairFiles Discover(IEnumerable<string> configs, string directory,
            IDictionary<string, string> selected, string[] missing)
        {
            var result = new ChairFiles();
            var copies = new Dictionary<string, byte[]>();
            foreach (var folder in configs)
            {
                try
                {
                    if (!Directory.Exists(folder)) continue;
                    var source = DieMoeSource.FromConfig(folder, result.Rules.Count < missing.Length);
                    if (result.DieMoe == null && source.Endpoint != null) result.DieMoe = source;
                    var candidates = new Dictionary<string, (ChairProfile Profile, byte[] Bytes)>();
                    foreach (var bytes in source.Exports)
                    {
                        using var input = new MemoryStream(bytes, false);
                        var profile = ChairProfile.Load(input);
                        if (profile == null || Array.IndexOf(missing, profile.Group) < 0 || result.Rules.ContainsKey(profile.Group) ||
                            selected != null && selected.TryGetValue(profile.Group, out var pinned) && pinned != profile.Digest) continue;
                        if (!profile.Legacy || !candidates.ContainsKey(profile.Group)) candidates[profile.Group] = (profile, bytes);
                    }
                    source.Exports.Clear();
                    foreach (var pair in candidates.Values)
                    {
                        result.Rules.Add(pair.Profile.Group, pair.Profile);
                        copies[pair.Profile.Digest] = pair.Bytes;
                    }
                    if (result.Rules.Count == missing.Length && result.DieMoe != null) break;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or XmlException or System.Security.SecurityException)
                { /* A locked installation must not mask other readable sources. */ }
            }
            try { Cache(directory, copies); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Security.SecurityException)
            { result.CacheUnavailable = true; }
            return result;
        }

        internal static Dictionary<string, ChairProfile> Find(params string[] directories) => FindSelected(null, directories);

        private static Dictionary<string, ChairProfile> FindSelected(IDictionary<string, string> saved, params string[] directories)
        {
            var profiles = new Dictionary<string, ChairProfile>();
            foreach (string group in new[] { "U6a", "U7a" })
                foreach (string directory in directories)
                {
                    try
                    {
                        string path = Path.Combine(directory, group + ".xml");
                        if (!File.Exists(path)) continue;
                        using var input = File.OpenRead(path);
                        var profile = ChairProfile.Load(input);
                        if (profile?.Group != group || saved != null && saved.TryGetValue(group, out var selected) &&
                            selected != null && selected != profile.Digest) continue;
                        profiles[group] = profile;
                        break;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
                    { /* A profile is optional and cannot block console startup. */ }
                }
            return profiles;
        }

        internal static ChairFiles Import(IEnumerable<string> paths, string directory)
        {
            var result = new ChairFiles();
            var copies = new Dictionary<string, byte[]>();
            void Accept(byte[] bytes)
            {
                using var data = new MemoryStream(bytes, false);
                var profile = ChairProfile.Load(data);
                if (profile == null) return;
                if (result.Rules.TryGetValue(profile.Group, out var previous) && previous.Digest != profile.Digest)
                    throw new InvalidDataException("请每个副本只选择一个版本。");
                result.Rules[profile.Group] = profile;
                copies[profile.Digest] = bytes;
            }
            foreach (var path in paths)
            {
                if (DieMoeSource.Accepts(path))
                {
                    if (result.DieMoe != null) throw new InvalidDataException("请一次选择一个 ACT 来源。");
                    var source = DieMoeSource.Read(path);
                    foreach (var bytes in source.Exports) Accept(bytes);
                    source.Exports.Clear();
                    result.DieMoe = source;
                }
                else if (new FileInfo(path).Length is > 0 and <= 1_000_000) Accept(File.ReadAllBytes(path));
            }
            Cache(directory, copies);
            return result;
        }

        private static void Cache(string directory, Dictionary<string, byte[]> copies)
        {
            // These are private, byte-identical copies, keyed by a verified digest. No caller's
            // input path or archive entry name is ever used as a destination.
            directory = Path.Combine(directory, "ReadOnly");
            foreach (var copy in copies)
            {
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, copy.Key + ".xml");
                if (File.Exists(path))
                {
                    using var existing = File.OpenRead(path);
                    if (ChairProfile.Load(existing)?.Digest == copy.Key) continue;
                    throw new InvalidDataException("本机规则缓存不完整，请移走损坏的缓存后重新导入。");
                }
                string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllBytes(temp, copy.Value);
                    File.Move(temp, path);
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }
        }
    }
}
