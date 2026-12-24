using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Xml;

namespace Moniqi.Desktop
{
    // Only the explicit ACT integration action may schedule this operation. Importing a
    // chair profile, inspecting speech settings or finding a process never installs anything.
    internal static class PracticeActSetup
    {
        internal const string FileName = "Moniqi.Practice.ACT.dll";
        internal const string Relative = @"Plugins\Moniqi.Practice\" + FileName;
        internal const string Config = @"Config\Advanced Combat Tracker.config.xml";
        private const string CafeConfig = @"AppData\Advanced Combat Tracker\Config\CafeACT.config.xml";
        private const string CafeParser = @"Plugins\FFXIV_ACT_Plugin\FFXIV_ACT_Plugin.dll";
        private const int Limit = 1024 * 1024;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
        private static readonly byte[] Payload = ReadResource(FileName);
        private static readonly byte[] CafePayload = ReadResource("Moniqi.Practice.Cafe.ACT.dll");
        internal static readonly string Digest = Payload == null ? null : Hash(Payload);
        private static readonly string CafeDigest = CafePayload == null ? null : Hash(CafePayload);
        internal static string For(bool cafe) => cafe ? CafeDigest : Digest;
        internal static bool Available => Payload != null;

        private static byte[] ReadResource(string name)
        {
            using var resource = typeof(PracticeActSetup).Assembly.GetManifestResourceStream(name);
            if (resource == null || resource.Length is <= 0 or > Limit) return null;
            using var data = new MemoryStream();
            resource.CopyTo(data);
            return data.ToArray();
        }

        private static string Hash(byte[] data)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "");
        }

        internal static bool IsDieMoe(string root) => Matches(root, false);
        internal static bool Matches(string root, bool cafe)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(root) || root.Length < 3 || root[1] != ':' || root[2] != '\\' ||
                    !Paths.Equals(root, Path.GetFullPath(root)) ||
                    new DriveInfo(root.Substring(0, 3)).DriveType is not (DriveType.Fixed or DriveType.Removable)) return false;
                if (cafe)
                    return File.Exists(Path.Combine(root, "CafeACT.exe")) && File.Exists(Path.Combine(root, CafeConfig)) &&
                        File.Exists(Path.Combine(root, CafeParser)) &&
                        AssemblyName.GetAssemblyName(Path.Combine(root, "Advanced Combat Tracker.dll")).Name == "Advanced Combat Tracker";
                var api = Path.Combine(root, @"DLibs\Advanced Combat Tracker.dll");
                return File.Exists(Path.Combine(root, "Advanced Combat Tracker.exe")) &&
                    File.Exists(Path.Combine(root, "ACT.DieMoe.version")) && File.Exists(Path.Combine(root, Config)) &&
                    File.Exists(api) && AssemblyName.GetAssemblyName(api).Name == "Advanced Combat Tracker";
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { return false; }
        }

        // Do not follow a redirected plugin/config directory, or replace files supplied by
        // someone else. This check also covers a moved portable installation.
        private static void CheckPath(string path)
        {
            for (; !string.IsNullOrEmpty(path); path = Path.GetDirectoryName(path))
                if ((File.Exists(path) || Directory.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("不支持链接到其他位置的 ACT 目录。");
        }

        private static string ExistingDigest(string path)
        {
            var file = new FileInfo(path);
            if (!file.Exists) return null;
            if (file.Length is <= 0 or > Limit) throw new InvalidDataException("同名组件不属于此版本，已保留。");
            return Hash(File.ReadAllBytes(path));
        }

        // An enabled desktop preference is not proof that ACT still has the registration.
        // This read-only check may run while ACT is open and must respect manual changes.
        internal static bool Registered(string root, string digest)
        {
            bool cafe = Matches(root, true);
            string config = Path.Combine(root, cafe ? CafeConfig : Config), dll = Path.Combine(root, Relative);
            var expected = For(cafe);
            CheckPath(config);
            CheckPath(dll);
            if (new FileInfo(config).Length is <= 0 or > Limit) throw new InvalidDataException(" ACT 配置大小异常。");
            EditFor(Utf8.GetString(File.ReadAllBytes(config)), false, out var registered, cafe ? root : null);
            if (!registered) throw new InvalidDataException("练习插件已从 ACT 移除，帮手不会自动加回。");
            var actual = ExistingDigest(dll);
            if (actual != null && actual != expected && actual != digest)
                throw new InvalidDataException(" ACT 内的同名组件已变化。为保留你的设置，帮手已停止自动更新。");
            return actual == expected;
        }

        // Edit one element in the original UTF-8 text. Re-serializing an XmlDocument changes
        // whitespace, attribute quoting, comments and settings belonging to other plugins.
        internal static string Edit(string text, bool remove, out bool registered) => EditFor(text, remove, out registered, null);
        private static string EditFor(string text, bool remove, out bool registered, string cafeRoot)
        {
            var reader = cafeRoot == null ? Relative : Path.Combine(cafeRoot, Relative);
            var parserPath = cafeRoot == null ? @"Plugins\FFXIV_ACT_Plugin.dll" : Path.Combine(cafeRoot, CafeParser);
            var entry = "<Plugin Enabled=\"True\" Path=\"" + System.Security.SecurityElement.Escape(reader) + "\" />";
            int offset = text.StartsWith("\uFEFF", StringComparison.Ordinal) ? 1 : 0;
            var lines = new List<int> { offset };
            for (int i = offset; i < text.Length; i++)
                if (text[i] == '\n' || text[i] == '\r' && (i + 1 == text.Length || text[i + 1] != '\n')) lines.Add(i + 1);
            using var xml = XmlReader.Create(new StringReader(text.Substring(offset)), new XmlReaderSettings
            { XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = Limit });
            var location = (IXmlLineInfo)xml;
            int groups = 0, first = -1, ownStart = -1, ownEnd = -1;
            bool inside = false, parser = false;
            registered = false;
            while (xml.Read())
            {
                if (xml.NodeType == XmlNodeType.XmlDeclaration && xml.GetAttribute("encoding") is string encoding &&
                    !Paths.Equals(encoding, "utf-8")) throw new InvalidDataException(" ACT 配置编码不受支持。");
                if (xml.Depth == 1) inside = xml.NodeType == XmlNodeType.Element && xml.Name == "ActPlugins";
                if (xml.NodeType != XmlNodeType.Element) continue;
                if (xml.Depth == 0 && xml.Name != "Config") throw new InvalidDataException("未识别 ACT 配置。");
                if (xml.Depth == 1 && inside) groups++;
                if (!inside || xml.Depth != 2 || xml.Name != "Plugin") continue;
                var path = xml.GetAttribute("Path")?.Replace('/', '\\');
                int start = lines[location.LineNumber - 1] + location.LinePosition - 2;
                if (first < 0) first = start;
                if (Paths.Equals(path, parserPath)) parser = true;
                if (!Paths.Equals(Path.GetFileName(path), FileName)) continue;
                if (!Paths.Equals(path, reader) || registered || !xml.IsEmptyElement || xml.AttributeCount != 2 ||
                    !bool.TryParse(xml.GetAttribute("Enabled"), out bool enabled))
                    throw new InvalidDataException("发现单独配置的同名插件，已保留。");
                if (!remove && !enabled) throw new InvalidDataException(" ACT 中已手动禁用练习插件，保留禁用状态。");
                registered = true;
                ownStart = start;
                ownEnd = text.IndexOf("/>", start, StringComparison.Ordinal) + 2;
                if (ownEnd <= ownStart || text[ownStart] != '<') throw new InvalidDataException("插件条目无法安全更新。");
            }
            if (groups != 1 || first < 0 || !parser) throw new InvalidDataException("未识别 ACT 的插件列表。");
            if (remove)
            {
                if (!registered) return text;
                int line = text.LastIndexOf('\n', ownStart) + 1;
                int newline = text.IndexOf('\n', ownEnd);
                if (newline >= 0 && string.IsNullOrWhiteSpace(text.Substring(line, ownStart - line)) &&
                    string.IsNullOrWhiteSpace(text.Substring(ownEnd, newline - ownEnd)))
                    return text.Remove(line, newline + 1 - line);
                return text.Remove(ownStart, ownEnd - ownStart);
            }
            if (registered) return text;
            // Load after the parser and the user's existing plugins. Verify the insertion
            // point by parsing the result, so an XML comment cannot redirect the edit.
            int close = text.LastIndexOf("</ActPlugins>", StringComparison.Ordinal);
            if (close <= first) throw new InvalidDataException(" ACT 插件列表不完整。");
            int startLine = text.LastIndexOf('\n', first) + 1;
            string indent = text.Substring(startLine, first - startLine);
            int closingLine = text.LastIndexOf('\n', close) + 1;
            var updated = !string.IsNullOrWhiteSpace(indent) || !string.IsNullOrWhiteSpace(text.Substring(closingLine, close - closingLine))
                ? text.Insert(close, entry)
                : text.Insert(closingLine, indent + entry + (text.Contains("\r\n") ? "\r\n" : "\n"));
            if (updated.Length > Limit || EditFor(updated, true, out bool added, cafeRoot) != text || !added)
                throw new InvalidDataException("无法完整保留原 ACT 配置。");
            return updated;
        }

        private static void Write(string file, byte[] bytes, bool replace, string backup, Func<bool> busy)
        {
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (busy()) throw new IOException("ACT is running.");
                if (replace) File.Replace(temp, file, backup);
                else File.Move(temp, file);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        internal static string Apply(string root, bool remove, string managedDigest, Func<bool> busy)
        {
            if (busy()) throw new IOException("ACT is running.");
            if (IsDieMoe(root) == Matches(root, true) || !Directory.Exists(Path.Combine(root, "Plugins")))
                throw new InvalidDataException("未识别本机 ACT 安装，未修改。");
            using var writer = new Mutex(false, @"Local\" + PracticeAct.ActWire.NameFor(root) + ".Setup");
            try
            {
                try { if (!writer.WaitOne(0)) throw new IOException("Another console is configuring ACT."); }
                catch (AbandonedMutexException) { /* Re-read disk state after an interrupted setup. */ }
                try { return ApplyExclusive(root, remove, managedDigest, busy); }
                finally { writer.ReleaseMutex(); }
            }
            catch (UnauthorizedAccessException) { throw new IOException("ACT setup lock unavailable."); }
        }

        private static string ApplyExclusive(string root, bool remove, string managedDigest, Func<bool> busy)
        {
            bool cafe = Matches(root, true);
            string config = Path.Combine(root, cafe ? CafeConfig : Config), dll = Path.Combine(root, Relative);
            var expected = For(cafe);
            CheckPath(config);
            CheckPath(dll);
            using var guard = new FileStream(config, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (guard.Length is <= 0 or > Limit) throw new InvalidDataException(" ACT 配置大小异常。");
            using var copy = new MemoryStream();
            guard.CopyTo(copy);
            byte[] original = copy.ToArray();
            string text = Utf8.GetString(original);
            string updated = EditFor(text, remove, out var registered, cafe ? root : null);
            string actual = ExistingDigest(dll);
            if (actual != null && actual != expected && actual != managedDigest)
                throw new InvalidDataException("同名组件与已登记版本不符，已保留。");
            if (remove && string.IsNullOrEmpty(managedDigest))
                throw new InvalidDataException("没有由帮手登记的组件，未修改。");
            if (!remove && managedDigest != null && !registered)
                throw new InvalidDataException(" ACT 中的练习插件已被移除，保留你的选择。");
            if (!remove && (expected == null || registered && actual == null && managedDigest == null))
                throw new InvalidDataException("练习组件缺失，未修改已有配置。");
            bool created = false;
            try
            {
                if (!remove && actual != expected)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(dll));
                    CheckPath(dll);
                    Write(dll, cafe ? CafePayload : Payload, actual != null, null, busy);
                    created = actual == null && !registered;
                    if (ExistingDigest(dll) != expected) throw new IOException("ACT reader verification failed.");
                }
                if (updated != text)
                {
                    if (!File.ReadAllBytes(config).SequenceEqual(original)) throw new IOException("ACT settings changed.");
                    string backup = config + ".Moniqi." + Guid.NewGuid().ToString("N") + ".bak";
                    Write(config, Utf8.GetBytes(updated), true, backup, busy);
                }
            }
            catch
            {
                // Roll back only our newly created file if the original configuration
                // still excludes it. A simultaneous ACT launch leaves it for a later retry.
                if (created && !busy() && File.ReadAllBytes(config).SequenceEqual(original) && ExistingDigest(dll) == expected)
                {
                    CheckPath(dll);
                    File.Delete(dll);
                }
                throw;
            }
            if (remove && actual != null)
            {
                if (busy() || ExistingDigest(dll) != actual) throw new IOException("ACT reader changed.");
                File.Delete(dll);
            }
            return remove ? null : expected;
        }
    }
}
