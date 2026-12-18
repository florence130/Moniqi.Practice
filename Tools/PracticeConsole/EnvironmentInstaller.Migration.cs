using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Collections.Generic;

namespace Moniqi.Desktop
{
    internal sealed partial class EnvironmentInstaller
    {
        private string LegacyPluginRoot => Path.Combine(profile, "installedPlugins", ReleaseInfo.LegacyName);

        private static void RequireOrdinaryPath(string path)
        {
            if ((Directory.Exists(path) || File.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("旧插件或设置目录是链接，请检查练习配置后再更新。");
        }

        // Stage invokes this only after verifying the entire replacement. Keep the old tree
        // outside Dalamud's discovery root, with an inverse move if publication fails.
        private Action RetireLegacyPlugin()
        {
            var legacy = LegacyPluginRoot;
            if (!Directory.Exists(legacy)) return null;
            RequireOrdinaryPath(Path.GetDirectoryName(legacy));
            RequireOrdinaryPath(legacy);
            foreach (var dir in Directory.GetDirectories(legacy))
            {
                RequireOrdinaryPath(dir);
                var metadata = Path.Combine(dir, ReleaseInfo.LegacyName + ".json");
                RequireOrdinaryPath(metadata);
                if (!Version.TryParse(Path.GetFileName(dir), out var version) || version.Major != 0 || !File.Exists(metadata))
                    throw new InvalidDataException("旧插件目录包含无法识别的版本，已保留原目录。");
                var old = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(metadata));
                if (old == null || !old.TryGetValue("InternalName", out var name) || !Equals(name, ReleaseInfo.LegacyName))
                    throw new InvalidDataException("旧插件身份不符，已保留原目录。");
            }
            var work = Path.Combine(profile, "moniqi-install");
            RequireOrdinaryPath(work);
            Directory.CreateDirectory(work);
            var archived = Child(work, "legacy-" + Guid.NewGuid().ToString("N"));
            var configs = Path.Combine(profile, "pluginConfigs");
            RequireOrdinaryPath(configs);
            var oldData = Path.Combine(configs, ReleaseInfo.LegacyName);
            var newData = Path.Combine(configs, "tataruhelper");
            RequireOrdinaryPath(oldData);
            RequireOrdinaryPath(newData);
            CopySetting(oldData + ".json", newData + ".json", true);
            const string progress = "dragonsong-practice-v1.json";
            CopySetting(Path.Combine(oldData, progress), Path.Combine(newData, progress), false);
            MoveDirectory(legacy, archived);
            return () => MoveDirectory(archived, legacy);
        }

        private static void CopySetting(string source, string destination, bool configuration)
        {
            if (!File.Exists(source) || File.Exists(destination)) return;
            RequireOrdinaryPath(source);
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                if (configuration)
                {
                    // Only rewrite the configuration's assembly-qualified type. Preserve unknown
                    // settings and numeric precision and never copy logs or pending control files.
                    var json = Regex.Replace(File.ReadAllText(source),
                        "(\"\\$type\"\\s*:\\s*\"AnoMech\\.Configuration,\\s*)Moniqi\\.Practice(?=[,\"])", "$1tataruhelper");
                    File.WriteAllText(temporary, json, new UTF8Encoding(false));
                }
                else File.Copy(source, temporary);
                File.Move(temporary, destination);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }
}
