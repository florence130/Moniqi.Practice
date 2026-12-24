using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using System.Linq;

namespace Moniqi.Desktop
{
    internal sealed partial class EnvironmentInstaller
    {
        private string LegacyPluginRoot => Path.Combine(profile, "installedPlugins", ReleaseInfo.LegacyName);

        private static void RequireOrdinaryPath(string path)
        {
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("练习目录或文件是链接，已停止操作。请检查存储位置和目录权限。");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }

        private IEnumerable<string> OlderSoilPlugins()
        {
            if (!IsSoil) yield break;
            var root = Path.Combine(profile, "installedPlugins", "tataruhelper");
            if (!Directory.Exists(root)) yield break;
            RequireOrdinaryPath(Path.GetDirectoryName(root));
            RequireOrdinaryPath(root);
            var current = Version.Parse(release.version);
            foreach (var dir in Directory.GetDirectories(root))
            {
                if (!Version.TryParse(Path.GetFileName(dir), out var version) || version >= current) continue;
                RequireOrdinaryPath(dir);
                var manifest = Path.Combine(dir, "tataruhelper.json");
                if (!File.Exists(manifest) || !File.Exists(Path.Combine(dir, "tataruhelper.dll"))) continue;
                RequireOrdinaryPath(manifest);
                bool ours = false;
                DalamudRepository.Edit(manifest, false, document => {
                    ours = (string)document.Element("InternalName") == "tataruhelper" &&
                        (string)document.Element("AssemblyVersion") == version.ToString();
                    return false;
                });
                if (ours) yield return dir;
            }
        }

        // An existing Soil profile can contain a manual installation. Keep old builds
        // intact outside discovery instead of writing a new DLL under an old manifest.
        private Action RetirePreviousPlugins()
        {
            var older = OlderSoilPlugins().ToArray();
            var undo = new Stack<Action>();
            void Restore() { while (undo.Count > 0) undo.Pop()(); }
            try
            {
                var legacy = RetireLegacyPlugin();
                if (legacy != null) undo.Push(legacy);
                foreach (var dir in older)
                {
                    var work = Path.Combine(profile, "moniqi-install");
                    RequireOrdinaryPath(work);
                    Directory.CreateDirectory(work);
                    var archived = Child(work, "tataruhelper-" + Path.GetFileName(dir) + "-" + Guid.NewGuid().ToString("N"));
                    MoveDirectory(dir, archived);
                    undo.Push(() => MoveDirectory(archived, dir));
                }
                return Restore;
            }
            catch
            {
                Restore();
                throw;
            }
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
