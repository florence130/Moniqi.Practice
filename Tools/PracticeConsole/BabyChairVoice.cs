using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;

namespace Moniqi.Desktop
{
    // Public rule IDs from U6a 1.2.1 and U7a 0.15.0. Read only the wording of known
    // announcements. Neither a trigger regex nor an expression from the file is executed.
    internal static class BabyChairVoice
    {
        // This shortcut opts into practice speech. Older consoles can drop the new
        // fields on exit, so restore the local wording only for a legacy settings file.
        internal static void ApplyShortcut(Preferences settings, string[] args, string directory)
        {
            if (args.Length >= 1 && args[0] == "--diemoe")
            {
                settings.actProvider = settings.actCalloutMode = "diemoe";
                settings.cactbotVoice = false;
                settings.chairRules = true;
                return;
            }
            if (args.Length != 1 || args[0] != "--baby-chair") return;
            bool legacy = string.IsNullOrEmpty(settings.actCalloutMode);
            if (settings.actCalloutMode is not ("diemoe" or "local")) settings.actCalloutMode = "triggernometry";
            settings.cactbotVoice = false;
            if (!legacy || settings.actChairVoices != null) return;
            foreach (string file in new[] { "U6a.xml", "U7a.xml" })
            {
                try
                {
                    using var input = File.OpenRead(Path.Combine(directory, "BabyChair", file));
                    foreach (var phrase in Read(input))
                    {
                        settings.actChairVoices ??= new Dictionary<string, string>();
                        settings.actChairVoices[phrase.Key] = phrase.Value;
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is XmlException)
                {
                    // Each duty is optional. Built-in practice instructions still work.
                }
            }
        }

        internal static Dictionary<string, string> Read(Stream input)
        {
            var doc = new XmlDocument { XmlResolver = null };
            using var reader = XmlReader.Create(input, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 2_000_000
            });
            doc.Load(reader);
            var result = new Dictionary<string, string>();
            if (doc.DocumentElement?.Name != "TriggernometryExport") return result;
            foreach (XmlElement trigger in doc.GetElementsByTagName("Trigger"))
            {
                if (!Enabled(trigger) || trigger.GetAttribute("Enabled") != "true") continue;
                var speech = trigger.SelectSingleNode("Actions/ActionPlaySpeech[1]") as XmlElement;
                if (speech == null || speech.GetAttribute("Enabled").Equals("false", StringComparison.OrdinalIgnoreCase)
                    || speech["Condition"] != null) continue;
                string text = speech.GetAttribute("Message").Trim();
                if (text.Length == 0 || text.Length > 192) continue;
                void Save(string id, string words)
                {
                    words = words.Trim();
                    if (words.Length > 0 && words.Length <= 96 && PracticeCallouts.Clean(words) == words) result[id] = words;
                }
                // These three original rules choose between two literal strings. The practice
                // action ID determines the branch, so no external variable or ACT memory is needed.
                void Choose(string condition, string yes, string no)
                {
                    string token = "${if: " + condition + " ? ";
                    int start = text.IndexOf(token, StringComparison.Ordinal);
                    if (start < 0 || !text.EndsWith(" }", StringComparison.Ordinal)) return;
                    var prefix = text.Substring(0, start);
                    int begin = start + token.Length;
                    if (begin >= text.Length - 2) return;
                    var options = text.Substring(begin, text.Length - 2 - begin).Split(new[] { " : " }, StringSplitOptions.None);
                    if (options.Length != 2) return;
                    Save(yes, prefix + options[0]);
                    Save(no, prefix + options[1]);
                }
                switch (trigger.GetAttribute("Id").ToLowerInvariant())
                {
                    case "6b53196b-9fb0-48fe-9e1c-a56bc9c1de6f": Save("63C8", text); break;
                    case "c791f71b-3678-4bc7-b17d-0c1d5faf8a5e": Choose("${!v:U6a2_三向剑_b顺}", "63C1", "63C0"); break;
                    case "4bc02edc-0b09-42f1-869e-4004ff401215": Choose("${!v:U7a1_光轮_b火safe}", "9CD7", "9CD6"); break;
                    case "35dc3c26-a454-4901-9c19-8c9ba1644bf9": Choose("${!v:U7a11_雾龙_b散}", "9CDB", "9CDA"); break;
                    case "dec7ca7c-a0a2-4cee-a1f1-4a66c915ee4b": Save("9CF3", text); break;
                    case "ee1d0484-2178-4693-b5d2-680f02611f54": Save("9D4A", text); break;
                    case "ca1c6f79-1ab4-456b-8195-da8a86c4e34b": Save("9D30", text); break;
                    case "e9d8ab37-8c2f-415f-b4da-1056c5ac5bcc": Save("9D72", text); break;
                    case "625aab2a-e84e-491a-9eac-70780eea2020": Save("9D7F", text); break;
                }
            }
            return result;
        }

        private static bool Enabled(XmlElement node)
        {
            for (; node != null; node = node.ParentNode as XmlElement)
                if (node.GetAttribute("Enabled").Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }
    }
}
