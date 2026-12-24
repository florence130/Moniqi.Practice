using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Moniqi.Control.Protocol;
using Triggernometry.Core;
using Triggernometry.Expressions.Maths;
using static Moniqi.Desktop.ChairProfile;

namespace Moniqi.Desktop
{
    // One engine per practice run, one ordered worker. Neither ACT nor the game hosts these rules.
    internal sealed partial class ChairEngine
    {
        private readonly ChairProfile profile;
        private readonly Dictionary<Rule, int> lastFired = new Dictionary<Rule, int>();
        private readonly SortedDictionary<(int Due, int Serial), (string Id, Action Work)> queue = new SortedDictionary<(int, int), (string, Action)>();
        private readonly List<PracticeCallouts.Alert> speech = new List<PracticeCallouts.Alert>();
        private int clock, serial, cursor, budget, depth, processedEvents;
        private bool started, muted;
        private int lastBeep = -100000, lastSpeech = -100000;
        private string lastText;
        internal int Errors { get; private set; }
        internal int Matches { get; private set; }
        internal int Cursor => cursor;
        internal string Phase => Scalar(profile.Group + "_phase");
        internal Action<string> Diagnostic { get; set; }
        internal ChairEngine(ChairProfile settings, int seat, IDictionary<string, string> options)
        {
            profile = settings; config = settings.Configure(options); InitParty(seat);
        }
        internal void ResumeAfter(int last) => cursor = Math.Max(0, last);
        private void Error(string source, Exception ex)
        {
            Errors++;
            Diagnostic?.Invoke(source + " · " + ex.GetBaseException().Message);
        }
        private void Later(string id, int delay, Action work)
        {
            if (delay <= 0) { if (--budget > 0) work(); return; }
            if (queue.Count < 3072 && delay <= 300000) queue[(clock + delay, ++serial)] = (id, work);
        }
        private void Advance(int time)
        {
            while (queue.Count != 0 && budget > 0)
            {
                var item = queue.First();
                if (item.Key.Due > time) break;
                queue.Remove(item.Key); clock = item.Key.Due; --budget;
                try { item.Value.Work(); } catch (Exception e) { Error(item.Value.Id, e); }
            }
            if (budget <= 0) { queue.Clear(); Errors++; }
            clock = Math.Max(clock, time);
        }
        internal void Observe(RuntimeSnapshot snapshot, DateTimeOffset now)
        {
            var feed = snapshot.raidboss;
            int ms = (int)Math.Round((snapshot.cues?.seconds ?? snapshot.elapsed) * 1000);
            muted = RoomDisplay.SelfActor(snapshot)?.alive != true;
            if (muted) speech.Clear();
            budget = 24000;
            UpdateActors(snapshot.actors);
            if (!started)
            {
                started = true;
                // The 2.1 export defines initial markers in its duty-entry rule. Newer
                // versions store the specification in a registered variable instead.
                if (profile.Legacy)
                {
                    Dispatch("[00:00:00.000] Practice 21:00000000:40000001:");
                    if (marks.Count > 0) Waymarks("save");
                }
                else
                {
                    // The opening boss may already be on the field when the first log page arrives.
                    // Index its base before evaluating the layout, without dispatching events twice.
                    foreach (var line in feed?.lines ?? Array.Empty<string>())
                    {
                        if (line == null || line.Length > 2048 || !line.StartsWith("M1|", StringComparison.Ordinal)) continue;
                        var fields = line.Split('|');
                        if (fields.Length == 9 && NumericFields(fields) &&
                            actors.TryGetValue(Alias(fields[2], true), out var actor) && actor.Seat < 0)
                            actor.Base = Hex(fields[3]);
                    }
                    InitialWaymarks();
                }
                Dispatch("[00:00:00.000] Practice 104:1:1:1:1");
            }
            if (feed?.lines != null && feed.last >= feed.lines.Length)
            {
                int start = feed.last - feed.lines.Length;
                for (int i = Math.Max(0, cursor - start); i < feed.lines.Length; i++)
                {
                    var line = feed.lines[i];
                    if (string.IsNullOrEmpty(line) || line.Length > 2048 || line[line.Length - 1] != '|') continue;
                    var f = line.Split('|');
                    if (f.Length < 4 || !DateTimeOffset.TryParseExact(f[1], "yyyy-MM-dd'T'HH:mm:ss.fffzzz", Inv,
                        DateTimeStyles.None, out var received)) continue;
                    double age = (now - received).TotalMilliseconds;
                    // Late attachment must not play the previous minutes of the rolling log.
                    if (age < -2000 || cursor == 0 && age > 2500) continue;
                    Advance(Math.Max(clock, ms - (int)(Math.Max(0, Math.Min(2500, age)) * Math.Max(.1, snapshot.speed))));
                    try { Input(f); processedEvents++; } catch (Exception e) { Error("input", e); }
                }
                cursor = Math.Max(cursor, feed.last);
            }
            Advance(ms);
            speech.RemoveAll(a => a.Until <= ms / 1000f);
            Expire();
        }
        internal PracticeCallouts.Alert[] Drain()
        {
            var alerts = speech.ToArray(); speech.Clear(); return alerts;
        }
        private void Speak(string raw)
        {
            if (muted || raw.Contains("${")) return;
            string text = PracticeCallouts.Clean(raw);
            if (text.Length == 0 || text == lastText && clock - lastSpeech < 1200) return;
            lastText = text; lastSpeech = clock;
            speech.Add(new PracticeCallouts.Alert { Group = profile.Group, Speech = text, Caption = text, Priority = 8, Until = (clock + 2400) / 1000f });
            Caption(text, 3500);
        }
        private void Dispatch(string line)
        {
            if (line.Length > 4096 || depth >= 16 || --budget <= 0) return;
            ++depth;
            try
            {
                foreach (var rule in profile.Rules)
                {
                    try
                    {
                        if (rule.Refire > 0 && lastFired.TryGetValue(rule, out var last) && clock - last < rule.Refire) continue;
                        var match = rule.Pattern.Match(line);
                        if (!match.Success || rule.DenyPending && queue.Values.Any(v => v.Id == rule.Id)) continue;
                        var ctx = new Context { Vars = vars, Config = config, Entity = Entity, Environment = rule.Environment,
                            Started = clock, Now = clock, Match = match, Event = line, Zone = profile.Group == "U6a" ? "968" : "1238" };
                        if (!Test(rule.Condition, ctx)) continue;
                        if (rule.Interrupt) Cancel(rule.Id);
                        Matches++; lastFired[rule] = clock;
                        Schedule(rule, ctx, rule.Actions, 0, rule.Sequential);
                    }
                    catch (Exception ex) { Error(rule.Name, ex); }
                }
            }
            finally { --depth; }
        }
        private void Schedule(Rule rule, Context ctx, XElement[] actions, int first, bool sequential)
        {
            int delay = 0;
            for (int i = first; i < actions.Length && budget > 0; i++)
            {
                var a = actions[i];
                delay += (int)Math.Round(ctx.Number(Attr(a, "ExecDelay")));
                int next = i + 1;
                void Execute()
                {
                    ctx.Now = clock;
                    try
                    {
                        if (Test(a.Element("Condition"), ctx))
                        {
                            if (a.Name == "ActionLoop")
                            {
                                Loop(rule, ctx.Copy(), a, sequential ? () => Schedule(rule, ctx, actions, next, true) : null);
                                return;
                            }
                            Perform(rule, ctx, a);
                        }
                    }
                    catch (Exception ex) { Error(rule.Name + "/" + a.Name.LocalName + "/" + Attr(a, "Name"), ex); }
                    if (sequential && (delay > 0 || a.Name == "ActionLoop")) Schedule(rule, ctx, actions, next, true);
                }
                Later(rule.Id, delay, Execute);
                if (sequential && (delay > 0 || a.Name == "ActionLoop")) return;
            }
        }
        private void Loop(Rule rule, Context loop, XElement a, Action finished)
        {
            loop.Iterator = (int)loop.Number(Attr(a, "Start"));
            var body = a.Element("LoopActions").Elements().Where(Enabled).ToArray();
            int step = Attr(a, "Step") == "" ? 1 : (int)loop.Number(Attr(a, "Step"));
            int iterations = 0;
            void Tick()
            {
                loop.Now = clock;
                if (++iterations > 1500 || !Test(a.Element("LoopCondition"), loop))
                { finished?.Invoke(); return; }
                Schedule(rule, loop.Copy(), body, 0, false);
                loop.Iterator += step;
                Later(rule.Id, Math.Max(50, (int)loop.Number(Attr(a, "LoopDelay"))), Tick);
            }
            Tick();
        }
        private void Perform(Rule rule, Context ctx, XElement a)
        {
            switch (a.Name.LocalName)
            {
                case "ActionVariableScalar": case "ActionVariableList": case "ActionVariableTable": case "ActionVariableDict":
                    VariableAction(a, ctx); break;
                case "ActionPlaySpeech": Speak(ctx.Expand(Attr(a, "Message"))); break;
                case "ActionLogMessage":
                    if (Attr(a, "ProcessAsLogline") == "True") Log(rule.Id, ctx.Expand(Attr(a, "Message")));
                    break;
                case "ActionNamedCallback":
                    Callback(ctx.Expand(Attr(a, "Name")), Attr(a, "Parameter"), ctx); break;
                case "ActionBeep":
                    Beep(a.Attribute("Frequency") == null ? 1046.5 : ctx.Number(Attr(a, "Frequency")),
                        a.Attribute("Duration") == null ? 100 : ctx.Number(Attr(a, "Duration"))); break;
                case "ActionOverlayText":
                    if (Attr(a, "Operation") == "Deactivate") detail = "";
                    else Detail(ctx.Expand(Attr(a, "Text")), 650);
                    break;
                case "ActionTriggerOperation":
                    if (Attr(a, "Operation") == "CancelTrigger") Cancel(Attr(a, "TriggerId"));
                    break;
                // Placeholders only advance the scheduler. Scripts are never loaded or evaluated.
            }
        }
        private void Cancel(string id)
        {
            foreach (var entry in queue.Where(p => p.Value.Id == id).ToArray()) queue.Remove(entry.Key);
        }
        private void Log(string rule, string message)
        {
            var parts = message.Split(new[] { ':' }, 4);
            if (parts.Length < 2) { Dispatch(message); return; }
            switch (parts[0].ToLowerInvariant())
            {
                case "tts" when parts.Length >= 3:
                    var words = message.Substring(5 + parts[1].Length);
                    Later(rule, Millis(parts[1]), () => Speak(words)); break;
                case "cd4": case "cd5":
                    var tones = parts[0][2] == '4' ? new[] { 1046, 1319, 1568, 2093 } : new[] { 1046, 1175, 1319, 1568, 2093 };
                    int duration = parts.Length >= 3 && parts[2] != "" ? Millis(parts[2]) : 200;
                    for (int i = 0; i < tones.Length; ++i)
                    {
                        int note = i;
                        Later(rule, Millis(parts[1]) - (tones.Length - 1 - i) * 1000,
                            () => Beep(tones[note], note == tones.Length - 1 ? duration * 1.5 : duration));
                    }
                    break;
                case "beep":
                    Later(rule, Millis(parts[1]), () => Beep(parts.Length >= 3 && parts[2] != "" ? MathParser.Parse(parts[2]) : 1046,
                        parts.Length >= 4 && parts[3] != "" ? MathParser.Parse(parts[3]) : 200)); break;
                case "cmd": break;
                default: Dispatch(message); break;
            }
        }
        private static int Millis(string s) => (int)Math.Round(1000 * MathParser.Parse(s));
        private int tone, toneLength;
        private void Beep(double frequency, double duration)
        {
            if (muted || clock - lastBeep < 80 || frequency < 40 || frequency > 6000) return;
            lastBeep = clock; tone = (int)frequency; toneLength = Math.Max(40, Math.Min(400, (int)duration));
        }
    }
}
