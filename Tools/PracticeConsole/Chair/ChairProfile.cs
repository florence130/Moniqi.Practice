using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Triggernometry.Core.Variables;

namespace Moniqi.Desktop
{
    // Only reviewed, byte-identical exports can supply expressions. Never execute their scripts.
    internal sealed class ChairProfile
    {
        internal const string Six = "4FF28C925B8B7666752B16BB2F72B1D04D6C22C87515A6C7B35A5EE9B503CD8B";
        internal const string Seven = "1963FA2911FBA3C48B07640D978E2CD3DCD34E8B0CA13DC6915C1FC2FE9B70EA";
        internal const string SevenDieMoe = "4425C47EDB4726FBAA7EF41B50288451DBCEB64F1BBB3F00CEB389E082A68470";
        internal readonly string Group, Version, InitialMarks, Digest;
        internal readonly bool Legacy;
        internal readonly List<Rule> Rules = new List<Rule>();
        internal readonly List<Option> Options = new List<Option>();
        internal sealed class Rule
        {
            internal string Id, Name;
            internal Regex Pattern;
            internal XElement Condition;
            internal XElement[] Actions;
            internal int Refire;
            internal bool DenyPending, Sequential, Interrupt;
            internal Dictionary<string, string> Environment;
        }
        internal sealed class Option
        {
            internal string Key, Title, Default;
            internal Dictionary<string, string> Values = new Dictionary<string, string>();
            internal bool Available => Values.Count > 1 && !Key.Contains("[未适配]") && Key is not
                ("b修复小队" or "P1修复小队on" or "P2_场地" or "P1光轮缩放on" or "P2镜子变白on" or "P2碎冰on" or
                 "P2不可选暗on" or "P3一运b换地板" or "P3一运背对on" or "P4二运b换地板" or "P3一运标点mode");
            // Keep the author's internal assignment variables for conditional speech. The
            // strategy editor cannot operate markers, commander mode or a second overlay.
            internal bool ShowForSpeech => Available && !Key.Contains("指挥") && !Key.Contains("标点") &&
                !Key.Contains("悬浮窗") && !Key.EndsWith("isCmd", StringComparison.Ordinal);
            internal string DisplayName => Key switch
            {
                "P3一运自动摇号on" => "P3 一运自动摇号",
                "P4二运自动摇号" => "P4 二运摇号方式",
                _ => (Key.StartsWith("P") && !Title.Contains("P") ? Key.Substring(0, 2) + " " : "") + Title.TrimStart('·', ' ')
            };
            internal Dictionary<string, string> Choices() => Values;
        }
        internal static string Attr(XElement e, string name) => (string)e?.Attribute(name) ?? "";
        internal static bool Enabled(XElement e) => !Attr(e, "Enabled").Equals("false", StringComparison.OrdinalIgnoreCase);
        internal static Regex Pattern(string value) => new Regex(value, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(40));
        internal static ChairProfile Load(Stream input)
        {
            if (!input.CanSeek || input.Length > 1_000_000 || input.Length == 0) return null;
            input.Position = 0;
            byte[] bytes = new byte[(int)input.Length];
            using (var reader = new BinaryReader(input, System.Text.Encoding.UTF8, true))
                if (reader.Read(bytes, 0, bytes.Length) != bytes.Length) return null;
            using var sha = SHA256.Create();
            var hash = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
            if (hash != Six && hash != Seven && hash != SevenDieMoe) return null;
            using var document = XmlReader.Create(new MemoryStream(bytes), new XmlReaderSettings
            { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1_000_000 });
            return new ChairProfile(XDocument.Load(document), hash);
        }
        private ChairProfile(XDocument doc, string hash)
        {
            Digest = hash;
            Group = hash == Six ? "U6a" : "U7a"; Legacy = hash == SevenDieMoe;
            string Registered(string key) => Attr(doc.Descendants("Variable").FirstOrDefault(x => Attr(x, "Name") == "bby." + key), "Value");
            Version = Legacy ? "0.10.2" : Registered(Group + ".Version");
            InitialMarks = Registered("_InitWaymarks");
            ReadOptions(Legacy ? ChairLegacy.Options(doc) : Registered(Group + ".CfgScript"));
            foreach (var trigger in doc.Descendants("Trigger"))
            {
                if (Attr(trigger, "Enabled") != "true" || !trigger.Ancestors().All(Enabled) ||
                    Attr(trigger, "Source") is not ("" or "Log")) continue;
                var env = new Dictionary<string, string>();
                foreach (var parent in trigger.Ancestors().Reverse())
                    foreach (var line in Attr(parent, "RawEnvironmentVariables").Split('\n'))
                    {
                        int sep = line.IndexOf('=');
                        if (sep > 0) env[line.Substring(0, sep).Trim()] = line.Substring(sep + 1).Trim();
                    }
                int.TryParse(Attr(trigger, "RefirePeriodExpression"), out int period);
                Rules.Add(new Rule
                {
                    Name = Attr(trigger, "Name"), Id = Attr(trigger, "Id"), Environment = env,
                    Pattern = Pattern(Attr(trigger, "RegularExpression")),
                    Condition = Legacy ? ChairLegacy.Condition(trigger.Element("Condition")) : trigger.Element("Condition"),
                    Actions = trigger.Element("Actions").Elements().Where(Enabled)
                        .Select(a => Legacy ? ChairLegacy.Action(a) : a).ToArray(),
                    Interrupt = Attr(trigger, "PrevActions") == "Interrupt",
                    Refire = Attr(trigger, "PeriodRefire") == "Deny" ? period : 0,
                    DenyPending = Attr(trigger, "PrevActionsRefire") == "Deny", Sequential = Attr(trigger, "Sequential") == "True"
                });
            }
        }

        // The upstream form is C# stored as text. Read literal option declarations only.
        // There is no compiler, scripting host, plugin loader, or registered callback here.
        private void ReadOptions(string body)
        {
            body = Regex.Replace(body, @"(?m)^\s*//.*", "");
            var tokens = Pattern(@"cbxItems\s*=\s*new BijectDictionary<string, string>\((?<items>[\s\S]*?)\);|new Option(?<kind>Chk|Cbx|Nud)\(\s*""(?<label>[^""]+)"",\s*""(?<key>[^""]+)"",\s*(?:cbxItems,\s*)?(?:""(?<text>[^""]*)""|(?<number>[\d.]+)|(?<check>true|false))");
            var items = new Dictionary<string, string>();
            foreach (Match m in tokens.Matches(body))
            {
                if (m.Groups["items"].Success)
                {
                    items = new Dictionary<string, string>();
                    foreach (Match item in Regex.Matches(m.Groups["items"].Value, @"\(\s*""([^""]*)"",\s*""([^""]*)""\s*\)"))
                        items[item.Groups[1].Value] = item.Groups[2].Value.Trim();
                    continue;
                }
                var option = new Option { Key = m.Groups["key"].Value, Title = m.Groups["label"].Value.Trim() };
                switch (m.Groups["kind"].Value)
                {
                    case "Cbx":
                        option.Values = new Dictionary<string, string>(items);
                        option.Default = m.Groups["text"].Success ? m.Groups["text"].Value : items.Keys.ElementAt(int.Parse(m.Groups["number"].Value));
                        // OptionCbx selects the first item when a declared key is not in the list.
                        if (items.Count > 0 && !items.ContainsKey(option.Default)) option.Default = items.Keys.First();
                        break;
                    case "Chk":
                        option.Default = m.Groups["check"].Value == "true" ? "1" : "0";
                        option.Values.Add("1", "开启"); option.Values.Add("0", "关闭"); break;
                    default: option.Default = m.Groups["number"].Value; break;
                }
                Options.Add(option);
            }
        }
        // Existing keys belong to the 2.4 exports. Do not migrate one export's choices into another.
        internal string OptionKey(string name) => (Legacy ? Group + "@" + Version : Group) + "." + name;
        internal VariableStore Configure(IDictionary<string, string> overrides)
        {
            var cfg = new VariableStore();
            var map = cfg.GetDictVariable(Group + "_cfg", true);
            foreach (var option in Options)
            {
                string value = option.Default;
                if (overrides != null && overrides.TryGetValue(OptionKey(option.Key), out var saved) &&
                    saved != null && option.Available && option.Choices().ContainsKey(saved)) value = saved;
                map.SetValue(option.Key, value);
            }
            map.SetValue("version", Version);
            if (Legacy)
            {
                map.SetValue("publicChannel", "e"); map.SetValue("privateChannel", "e"); map.SetValue("debugChannel", "");
            }
            else { map.SetValue("cnlPublic", "e"); map.SetValue("cnlDebug", ""); }
            return cfg;
        }
    }
}
