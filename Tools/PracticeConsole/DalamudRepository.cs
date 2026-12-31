using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Moniqi.Desktop
{
    internal static class DalamudRepository
    {
        internal const string PublisherIndex = "https://raw.githubusercontent.com/florence130/Moniqi.Practice/updates/dalamud-repo.json";
        internal const string SoilPublisherIndex = "https://raw.githubusercontent.com/florence130/Moniqi.Practice/updates/dalamud-repo-soil.json";

        internal static bool Configure(string profile, ReleaseInfo release, bool write)
        {
            var version = release.version;
            var repository = release.Repository;
            var manifest = Path.Combine(profile, "installedPlugins", "tataruhelper", version, "tataruhelper.json");
            if (!File.Exists(manifest)) return false;
            var sourceReady = Edit(manifest, write, root => {
                if ((string)root.Element("InternalName") != "tataruhelper" || (string)root.Element("AssemblyVersion") != version)
                    throw new InvalidDataException("练习插件清单与安装版本不匹配。");
                // Adopting a verified, unpacked manifest changes its file hash. Give it
                // the same stable installation identity as a normal install so the
                // next offline login still recognizes the local plugin.
                var identity = root.Element("WorkingPluginId");
                var needsIdentity = !Guid.TryParse((string)identity, out var id) || id == Guid.Empty;
                if (write && needsIdentity)
                {
                    var next = new XElement("WorkingPluginId", Guid.NewGuid().ToString("D"));
                    if (identity == null) root.Add(next);
                    else identity.ReplaceWith(next);
                }
                if ((string)root.Element("InstalledFromUrl") == repository) return needsIdentity;
                var source = new XElement("InstalledFromUrl", repository);
                if (root.Element("InstalledFromUrl") is XElement previous) previous.ReplaceWith(source);
                else root.Add(source);
                return true;
            });
            var repoReady = Edit(Path.Combine(profile, "dalamudConfig.json"), write, root => {
                var listName = release.IsSoilPackage ? "RepoList" : "ThirdRepoList";
                var list = root.Element(listName);
                if (list == null || (string)list.Attribute("type") == "null")
                {
                    list?.Remove();
                    list = new XElement(listName, new XAttribute("type", "array"));
                    root.Add(list);
                }
                list = RepositoryArray(list);
                // Soil merges ThirdRepoList on migration. Keep one enabled helper entry
                // in the active list, including when switching a same-version package.
                var opposite = repository == PublisherIndex ? SoilPublisherIndex : repository == SoilPublisherIndex ? PublisherIndex : null;
                var entries = list.Elements();
                if (release.IsSoilPackage && root.Element("ThirdRepoList") is XElement legacy && (string)legacy.Attribute("type") != "null")
                    entries = entries.Concat(RepositoryArray(legacy).Elements());
                bool changed = false, found = false;
                foreach (var entry in entries.ToArray())
                {
                    var url = entry.Element("Url");
                    var value = ((string)url)?.Trim();
                    bool ours = string.Equals(value, repository, StringComparison.OrdinalIgnoreCase);
                    if (!ours && (opposite == null || !string.Equals(value, opposite, StringComparison.OrdinalIgnoreCase))) continue;
                    if (!ours || found || entry.Parent != list)
                    {
                        entry.Remove();
                        changed = true;
                        continue;
                    }
                    found = true;
                    if (url.Value != repository) { url.Value = repository; changed = true; }
                    var enabled = entry.Element("IsEnabled");
                    if ((string)enabled == "true" && (string)enabled.Attribute("type") == "boolean") continue;
                    var flag = new XElement("IsEnabled", new XAttribute("type", "boolean"), "true");
                    if (enabled == null) entry.Add(flag);
                    else enabled.ReplaceWith(flag);
                    changed = true;
                }
                if (found) return changed;
                list.Add(new XElement("item", new XAttribute("type", "object"),
                    new XElement("Url", repository), new XElement("IsEnabled", new XAttribute("type", "boolean"), "true")));
                return true;
            });
            return sourceReady && repoReady;
        }

        private static XElement RepositoryArray(XElement list)
        {
            // Newtonsoft's TypeNameHandling stores existing lists inside a $values object.
            if ((string)list.Attribute("type") == "object")
                list = list.Elements().FirstOrDefault(element => (string)element.Attribute("item") == "$values");
            if ((string)list?.Attribute("type") != "array")
                throw new InvalidDataException("无法读取卫月的插件仓库列表。");
            return list;
        }

        internal static bool Edit(string path, bool write, Func<XElement, bool> change)
        {
            // Keep numeric values, JSON types and unknown settings intact when editing a profile.
            using (var file = File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete) : null)
            {
                var root = new XElement("root", new XAttribute("type", "object"));
                if (file != null)
                {
                    using (var text = new StreamReader(file, Encoding.UTF8, true, 4096, true))
                    using (var reader = JsonReaderWriterFactory.CreateJsonReader(Encoding.UTF8.GetBytes(text.ReadToEnd()), XmlDictionaryReaderQuotas.Max))
                        root = XElement.Load(reader, LoadOptions.PreserveWhitespace);
                }
                if ((string)root.Attribute("type") != "object") throw new InvalidDataException("无效的卫月配置文件。");
                if (!change(root)) return true;
                if (!write) return false;
                // LINQ to XML can retain an empty text node for JSON null.
                foreach (var value in root.Descendants().Where(x => (string)x.Attribute("type") == "null")) value.RemoveNodes();
                var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    using (var writer = JsonReaderWriterFactory.CreateJsonWriter(output, Encoding.UTF8, false, true))
                        root.WriteTo(writer);
                    if (file == null) File.Move(temp, path);
                    else File.Replace(temp, path, null);
                }
                finally { File.Delete(temp); }
                return true;
            }
        }
    }
}
