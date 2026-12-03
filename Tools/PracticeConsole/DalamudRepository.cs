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

        internal static bool Configure(string profile, string version, string repository, bool write)
        {
            var manifest = Path.Combine(profile, "installedPlugins", "Moniqi.Practice", version, "Moniqi.Practice.json");
            if (!File.Exists(manifest)) return false;
            var sourceReady = Edit(manifest, write, root => {
                if ((string)root.Element("InternalName") != "Moniqi.Practice" || (string)root.Element("AssemblyVersion") != version)
                    throw new InvalidDataException("练习插件清单与安装版本不匹配。");
                if ((string)root.Element("InstalledFromUrl") == repository) return false;
                var source = new XElement("InstalledFromUrl", repository);
                if (root.Element("InstalledFromUrl") is XElement previous) previous.ReplaceWith(source);
                else root.Add(source);
                return true;
            });
            var repoReady = Edit(Path.Combine(profile, "dalamudConfig.json"), write, root => {
                var list = root.Element("ThirdRepoList");
                if (list == null || (string)list.Attribute("type") == "null")
                {
                    list?.Remove();
                    list = new XElement("ThirdRepoList", new XAttribute("type", "array"));
                    root.Add(list);
                }
                // Newtonsoft's TypeNameHandling stores existing lists inside a $values object.
                if ((string)list.Attribute("type") == "object")
                    list = list.Elements().FirstOrDefault(element => (string)element.Attribute("item") == "$values");
                if ((string)list?.Attribute("type") != "array")
                    throw new InvalidDataException("无法读取卫月的插件仓库列表。");
                if (list.Elements().Any(entry => (string)entry.Element("Url") == repository)) return false;
                list.Add(new XElement("item", new XAttribute("type", "object"),
                    new XElement("Url", repository), new XElement("IsEnabled", new XAttribute("type", "boolean"), "true")));
                return true;
            });
            return sourceReady && repoReady;
        }

        private static bool Edit(string path, bool write, Func<XElement, bool> change)
        {
            // Keep numeric values, JSON types and unknown settings intact when editing the dedicated profile.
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
