using System;
using System.Collections.Generic;
using System.Globalization;
using Moniqi.Control.Protocol;

namespace Moniqi.Desktop
{
    // The exercise clock owns cue lifetimes. A rolling log may appear in dozens of snapshots.
    internal sealed class PracticeCallouts
    {
        internal sealed class Alert
        {
            internal string Group, Speech, Caption, ActionId;
            internal int Priority;
            internal float Until;
        }

        private readonly HashSet<int> seen = new HashSet<int>();
        private string run, stream, lastText;
        private int cursor;
        private float lastAt;
        private Alert pending;
        private Alert halo;
        private float haloAt;

        internal static bool IsOmega(RuntimeSnapshot s) =>
            s?.dutyId == "top" || s?.raidboss?.zone == 1122 ||
            RoomDisplay.InRoom(s) && !string.IsNullOrEmpty(s.room.selectedScenario) &&
                (s.room.selectedScenario.StartsWith("TopRun.", StringComparison.Ordinal) ||
                 s.room.selectedScenario.StartsWith("top.", StringComparison.Ordinal) ||
                 s.room.selectedScenario == "top");

        internal static string Group(RuntimeSnapshot s)
        {
            var duty = s?.dutyId;
            if (RoomDisplay.InRoom(s) && !string.IsNullOrEmpty(s.room.selectedScenario))
                duty = s.room.selectedScenario.Split('.')[0];
            switch (duty)
            {
                case "dragonsong": case "dsr": return "U6a";
                case "fru": return "U7a";
                default: return null;
            }
        }

        // Keep endpoint delimiters, Triggernometry expressions and speech markup out of user text.
        internal static string Clean(string text) => Moniqi.PracticeAct.ActWire.CleanSpeech(text);

        internal static string ShortSpeech(string value)
        {
            if (value.Length <= 26) return value;
            int stop = value.LastIndexOfAny(new[] { '。', '，', '；', '！' }, 25);
            if (stop < 8) stop = value.IndexOfAny(new[] { '。', '，', '；', '！' }, 26);
            // Don't cut off the direction or turn a partial sentence into an instruction.
            return stop >= 8 ? value.Substring(0, stop) : value;
        }

        internal void Suspend() => pending = null;
        internal void ClearDelayed() => halo = null;

        // Called on the WPF dispatcher. Keep at most one still-useful prompt while the transport is busy.
        internal Alert Take(RuntimeSnapshot s, DateTimeOffset now, bool busy)
        {
            var sheet = s?.cues;
            var feed = s?.raidboss;
            if (s?.state != "running" || s.dutyComplete || s.damageMeter?.finished == true ||
                (RoomDisplay.InRoom(s) && s.room.state != "running") ||
                (string.IsNullOrEmpty(sheet?.runId) && string.IsNullOrEmpty(feed?.run)))
            {
                Suspend();
                return null;
            }

            var clock = sheet?.seconds ?? s.elapsed;
            var key = s.runtimeId + "/" + (sheet?.runId ?? feed?.run) + "/" + RoomDisplay.Seat(s);
            if (key != run)
            {
                run = key;
                seen.Clear();
                pending = halo = null;
                lastText = stream = null;
            }
            var group = Group(s);
            bool omega = IsOmega(s);
            var self = RoomDisplay.SelfActor(s);
            bool silent = self != null && !self.alive || RoomDisplay.InRoom(s) && (s.room.mySeat < 0 || s.room.mySeat > 7);
            if (silent || pending?.Until <= clock) pending = null;
            if (silent || halo?.Until <= clock) halo = null;
            if (halo != null && clock >= haloAt)
            {
                if (pending == null || pending.Priority <= halo.Priority) pending = halo;
                halo = null;
            }

            void Consider(string raw, int priority, float until, string actionId = null)
            {
                if (silent || priority < (pending?.Priority ?? 0)) return;
                var text = Clean(raw);
                if (text.Length == 0 || (text == lastText && clock - lastAt < 2)) return;
                pending = new Alert { Group = group, Speech = ShortSpeech(text), Caption = text, Priority = priority, ActionId = actionId,
                    Until = Math.Min(until, clock + 1.6f) };
            }

            foreach (var cue in sheet?.items ?? Array.Empty<PracticeCue>())
            {
                if (cue == null || cue.id <= 0 || !(cue.from <= clock && clock < cue.until) || !seen.Add(cue.id)) continue;
                if (clock - cue.from > 1.8f) continue;
                // The same volley can have eight helper bars. TOP supplies one
                // seat-aware instruction per mechanic on the exercise clock.
                if (omega && cue.cast) continue;
                if (!string.IsNullOrWhiteSpace(cue.instruction))
                    Consider(cue.instruction, cue.cast ? 2 : cue.personal ? 6 : 5, cue.until);
                else if (cue.cast) Consider(cue.title, 1, cue.until);
            }

            if (group != null && feed?.lines != null && feed.last >= feed.lines.Length &&
                feed.zone == (group == "U6a" ? 968u : 1238u) && !string.IsNullOrEmpty(feed.run))
            {
                if (stream != feed.run) { stream = feed.run; cursor = 0; }
                var first = feed.last - feed.lines.Length;
                for (int i = Math.Max(0, cursor - first); i < feed.lines.Length; i++)
                {
                    var line = feed.lines[i];
                    if (string.IsNullOrEmpty(line) || line.Length > 2048) continue;
                    var f = line.Split('|');
                    if (f.Length < 5 || f[f.Length - 1].Length != 0 ||
                        !DateTimeOffset.TryParseExact(f[1], "yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture,
                            DateTimeStyles.None, out var at) || Math.Abs((now - at).TotalSeconds) > 2) continue;
                    var message = Mechanic(group, f, self?.id);
                    if (message == null || silent) continue;
                    string id = f[0] == "20" ? f[4] : f[0] == "263" ? f[3] : null;
                    if (id == "9CD6" || id == "9CD7")
                    {
                        // U7a delays the halo call by 4500 ms. Use simulation time so pausing
                        // or changing playback speed cannot move it into the next mechanic.
                        haloAt = clock + 4.5f - (float)Math.Max(0, (now - at).TotalSeconds) * s.speed;
                        halo = new Alert { Group = group, Speech = message, Caption = message, ActionId = id, Priority = 4, Until = haloAt + 1.6f };
                        if (pending?.Priority <= 2) pending = null;
                    }
                    else Consider(message, 4, clock + 1.6f, id);
                }
                cursor = Math.Max(cursor, feed.last);
            }
            if (busy || pending == null) return null;
            var result = pending;
            pending = null;
            lastText = result.Caption;
            lastAt = clock;
            return result;
        }

        // U6a/U7a practice equivalents of 14, 107, 1A and 1B. Use the local seat for personal
        // events. Never forward the actor table, a log line, a character ID or a room alias.
        private static string Mechanic(string group, string[] f, string self)
        {
            bool Mine(string id) => !string.IsNullOrEmpty(self) && id.Length == 8 &&
                string.Equals(self, "actor:" + id, StringComparison.OrdinalIgnoreCase);
            if (group == "U6a")
            {
                if (f[0] == "27" && f.Length == 9 && f[6] == "00EA" && Mine(f[2])) return "多维空间斩，点名分散";
                if (f[0] == "26" && f.Length == 13 && Mine(f[7]))
                    return f[2] == "AD7" ? "红色，龙爪" : f[2] == "AD8" ? "蓝色，龙牙" : null;
                if (f[0] == "263" && f.Length == 9)
                    return f[3] == "63C0" ? "背后穿右" : f[3] == "63C1" ? "背后穿左" : null;
                if (f[0] == "20" && f.Length == 14 && f[4] == "63C8") return "引导扇形，准备躲避";
                return null;
            }
            if (f[0] != "20" || f.Length != 14) return null;
            return f[4] switch
            {
                "9CD6" => "南北靠外，找蓝色雷圈",
                "9CD7" => "南北靠外，找红色火圈",
                "9CDA" => "雾龙，记住分摊",
                "9CDB" => "雾龙，记住分散",
                "9CF3" => "镜子，准备引导",
                "9CF4" => "全屏伤害，钻石星尘",
                "9D1C" => "两人分摊",
                "9D1D" => "全体分散",
                "9D4A" => "全屏伤害，时间压缩",
                "9D30" => "全屏伤害，时间结晶",
                "9D72" => "全屏伤害，地火",
                "9D7F" => "准备踩塔",
                _ => null
            };
        }
    }
}
