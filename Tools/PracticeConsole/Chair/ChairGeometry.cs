using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using Triggernometry.Core;
using Triggernometry.Expressions.Maths;

namespace Moniqi.Desktop
{
    internal sealed partial class ChairEngine
    {
        internal sealed class Frame
        {
            internal string Phase, Caption, Detail, Health;
            internal int Events, Matches, Errors, Beep, BeepLength, Self;
            internal Actor[] Party;
            internal Actor[] MarkedEnemies;
            internal Dictionary<string, Point> Waymarks;
            internal Shape[] Shapes;
            internal PracticeCallouts.Alert[] Speech;
        }
        internal sealed class Shape
        {
            internal string Kind;
            internal Point From, To;
            internal double Angle, Radius, Inner, Width, Arc;
            internal double[] Color;
        }
        private sealed class Diagram
        {
            internal Spec Data;
            internal int From, Until, Step;
        }
        private sealed class Spec : Dictionary<string, string>
        {
            internal Spec() : base(StringComparer.OrdinalIgnoreCase) { }
            internal string Get(string k, string fallback = "") => TryGetValue(k, out var s) ? s : fallback;
            internal double Num(string k, double fallback = 0) => TryGetValue(k, out var s) ? MathParser.Parse(s) : fallback;
        }
        private readonly List<Diagram> diagrams = new List<Diagram>();
        private readonly Dictionary<string, Point> marks = new();
        private Dictionary<string, Point> saved;
        private string caption, detail;
        private int captionUntil, detailUntil;
        private void Caption(string text, int duration) { caption = text; captionUntil = clock + duration; }
        private void Detail(string text, int duration)
        {
            detail = PracticeCallouts.Clean(text.Replace("\r\n", " · ").Replace("⏎", " · "));
            detailUntil = clock + Math.Min(60000, Math.Max(500, duration));
        }
        private void Expire()
        {
            diagrams.RemoveAll(d => d.Until <= clock);
            if (clock >= captionUntil) caption = "";
            if (clock >= detailUntil) detail = "";
        }
        internal Frame Capture()
        {
            var result = new List<Shape>();
            foreach (var d in diagrams)
            {
                if (clock < d.From || clock >= d.Until) continue;
                try
                {
                    var shape = Resolve(d);
                    if (shape != null) result.Add(shape);
                }
                catch (Exception ex) { d.Until = 0; Error("geometry/" + d.Data.Get("Tag"), ex); }
            }
            var frame = new Frame { Phase = Phase, Events = processedEvents, Matches = Matches, Errors = Errors, Caption = caption, Detail = detail,
                Health = DoubleDragon(), Beep = clock - lastBeep < 400 ? tone : 0, BeepLength = toneLength,
                Self = me.Seat, Party = party.Select(a => a.Clone()).ToArray(),
                MarkedEnemies = actors.Values.Where(a => a.Seat < 0 && a.Exists && a.Mark.Length > 0).Select(a => a.Clone()).ToArray(),
                Waymarks = new Dictionary<string, Point>(marks),
                Shapes = result.ToArray(), Speech = Drain() };
            tone = 0;
            return frame;
        }
        private static IEnumerable<Spec> Specs(string input)
        {
            foreach (var block in Regex.Split(input, @"(?m)^\s*---\s*$"))
            {
                var data = new Spec();
                foreach (var raw in block.Split('\n'))
                {
                    string line = raw.Split(new[] { "//" }, StringSplitOptions.None)[0].Trim();
                    int i = line.IndexOf(':');
                    if (i > 0) data[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                    else if (line.Length > 0) data["Action"] = line;
                }
                if (data.Count > 0) yield return data;
            }
        }
        private static double[] Numbers(string value)
        {
            // PictoACT coordinates may have expressions such as projectdistance(x,y,θ,...)
            // inside either component. Only the outer commas delimit coordinates.
            var result = new List<double>();
            int start = 0, level = 0;
            for (int i = 0; i <= value.Length; i++)
            {
                if (i == value.Length || value[i] == ',' && level == 0)
                {
                    result.Add(MathParser.Parse(value.Substring(start, i - start)));
                    start = i + 1;
                }
                else if (value[i] == '(') level++;
                else if (value[i] == ')') level--;
            }
            return result.ToArray();
        }
        private static Point Polar(double r, double angle) => new Point(r * Math.Sin(angle), r * Math.Cos(angle));
        private static Point Transform(Point p, Point center, double angle, double sx, double sy)
        {
            double cos = Math.Cos(angle), sin = Math.Sin(angle);
            return new Point(center.X - sx * p.X * cos - sy * p.Y * sin, center.Y + sx * p.X * sin - sy * p.Y * cos);
        }
        private Point PointOf(string raw)
        {
            raw = raw.Trim();
            if (raw.Length == 0) return new Point();
            var match = Regex.Match(raw, @"(?i)^(?<origin>.*?)\bpolar(?:dir(?<n>-?\d+))?\s+(?<p>.+)$");
            if (match.Success)
            {
                var p = Numbers(match.Groups["p"].Value);
                double h = match.Groups["n"].Success ? MathParser.DirectionToRadFunction(new[] { p[1], Read(match.Groups["n"].Value) }) : p[1];
                return PointOf(match.Groups["origin"].Value) + (Vector)Polar(p[0], h);
            }
            var field = raw.Split(',')[0].Trim();
            if (actors.TryGetValue(field.Split('.')[0], out var actor))
            {
                if (field.IndexOf(".NearPlayer", StringComparison.OrdinalIgnoreCase) >= 0)
                    actor = party.Where(a => a.Exists && a.Hp > 0).OrderBy(a => (a.X - actor.X) * (a.X - actor.X) + (a.Y - actor.Y) * (a.Y - actor.Y)).First();
                return new Point(actor.X, actor.Y);
            }
            var values = Numbers(raw);
            if (values.Length < 2) throw new FormatException("Point without second coordinate");
            return new Point(values[0], values[1]);
        }
        private double Heading(Spec data, Point center)
        {
            foreach (var pair in data)
            {
                var match = Regex.Match(pair.Key, "(?i)^dir(n?)([468])$");
                if (match.Success) return MathParser.DirectionToRadFunction(new[] { MathParser.Parse(pair.Value), Read(match.Groups[2].Value) * (match.Groups[1].Length == 0 ? 1 : -1) });
            }
            var raw = data.Get("θ");
            if (actors.TryGetValue(raw, out var target)) return Math.Atan2(target.X - center.X, target.Y - center.Y);
            return raw.Length > 0 ? MathParser.Parse(raw) : Math.PI;
        }
        private void InitialWaymarks()
        {
            if (config.GetDictVariable(profile.Group + "_cfg").GetStringValue("初始场地标点mode") == "0" ||
                string.IsNullOrWhiteSpace(profile.InitialMarks)) return;
            // Dragonsong's registered layout contains an entity-dependent choice.
            var context = new Context { Vars = vars, Config = config, Entity = Entity, Now = clock };
            Waymarks(context.Expand(profile.InitialMarks));
        }

        private void Waymarks(string spec)
        {
            foreach (var d in Specs(spec))
            {
                string op = d.Get("action").ToLowerInvariant();
                if (op == "save") { saved = new(marks); continue; }
                if (op is not ("clear" or "load" or "linear" or "circle") &&
                    !d.Keys.Any(k => k.Length == 1 && "ABCD1234".Contains(k.ToUpperInvariant()))) continue;
                if (op == "clear") { marks.Clear(); continue; }
                if (op == "load")
                {
                    marks.Clear();
                    if (saved != null) foreach (var p in saved) marks[p.Key] = p.Value;
                    else InitialWaymarks();
                    continue;
                }
                bool relative = d.ContainsKey("center") || d.ContainsKey("O") || op is "relative" or "linear" or "circle";
                var origin = d.Get("O", d.Get("center", relative ? "100,100" : "0,0"));
                var center = PointOf(origin);
                double angle = Heading(d, center), sx = d.Num("scaleX", 1), sy = d.Num("scaleY", 1);
                var names = d.Get("waymarks").ToUpperInvariant();
                for (int i = 0; i < names.Length; ++i)
                {
                    var name = names[i].ToString();
                    if (!"ABCD1234".Contains(name)) continue;
                    if (op == "circle")
                    {
                        double r = d.Num("R", 10);
                        if (i % 2 == 1) r = d.Num("R2", r);
                        // The export parks unused marks beyond the arena (e.g. R2 = 100).
                        if (r > 40) { marks.Remove(name); continue; }
                        marks[name] = center + (Vector)Polar(r, angle + i * 2 * Math.PI / names.Length);
                    }
                    else if (op == "linear")
                    {
                        var start = PointOf(d.Get("Start")); var end = PointOf(d.Get("End"));
                        double t = i / (double)Math.Max(1, names.Length - 1);
                        marks[name] = Transform(start + (end - start) * t, center, angle, sx, sy);
                    }
                }
                foreach (char symbol in "ABCD1234")
                {
                    string key = symbol.ToString();
                    if (!d.TryGetValue(key, out string raw)) continue;
                    if (raw.IndexOf("clear", StringComparison.OrdinalIgnoreCase) >= 0) marks.Remove(key);
                    else marks[key] = Transform(PointOf(raw), center, angle, sx, sy);
                }
            }
        }
        private void Draw(string raw)
        {
            foreach (var d in Specs(raw))
            {
                string op = d.Get("Action").ToLowerInvariant(), tag = d.Get("Tag");
                int delay = Millis(d.Get("delay", d.Get("delay0", "0")));
                if (op == "remove" || op == "change")
                {
                    var pattern = d.ContainsKey("regex") ? ChairProfile.Pattern(d.Get("regex")) : null;
                    var affected = diagrams.Where(v => pattern?.IsMatch(v.Data.Get("Tag")) ?? (v.Data.Get("Tag") == tag)).ToArray();
                    Later("draw", delay, () =>
                    {
                        foreach (var item in affected)
                        {
                            if (op == "remove") { diagrams.Remove(item); continue; }
                            foreach (var pair in d) item.Data[pair.Key] = pair.Value;
                            if (d.ContainsKey("t")) item.Until = clock + Millis(d.Get("t"));
                        }
                    });
                    continue;
                }
                if (!d.ContainsKey("Omen")) continue;
                int count = op == "exaflare" ? Math.Min(20, (int)d.Num("n", 1)) : 1;
                int duration = Math.Min(90000, Millis(d.Get("t", "3")));
                // A tag names a group. E.g. the four white mirror baits share one tag.
                for (int i = 0; i < count && diagrams.Count < 384; i++)
                {
                    int from = clock + delay + i * Millis(d.Get("dt", "0"));
                    diagrams.Add(new Diagram { Data = d, Step = i + (int)d.Num("n0"), From = from, Until = from + duration });
                }
            }
        }
        private Shape Resolve(Diagram item)
        {
            var d = item.Data;
            var origin = PointOf(d.Get("O", "0,0"));
            double heading = Heading(d, origin);
            double sx = d.Num("KeepX", 1) == 0 ? -1 : 1, sy = d.Num("KeepY", 1) == 0 ? -1 : 1;
            Point Position(string raw, int step)
            {
                Point p = PointOf(raw);
                if (step != 0) p += (Vector)PointOf(d.Get("dPos")) * step;
                return actors.ContainsKey(raw.Split(',')[0].Trim()) ? p : Transform(p, origin, heading, sx, sy);
            }
            var from = Position(d.Get("Pos"), item.Step);
            if (!Valid(from)) return null;
            var line = d.ContainsKey("Target");
            var to = line ? Position(d.Get("Target"), 0) : from;
            if (!Valid(to)) return null;
            double length = (to - from).Length;
            var scale = Numbers(d.Get("Scale", d.Get("ScaleCyl", "1")).Replace("_d", F(length)));
            double x = Math.Abs(scale[0]), y = scale.Length > 1 ? Math.Abs(scale[1]) : x;
            string omen = d.Get("Omen").Trim();
            double angle = line ? Math.Atan2(to.X - from.X, to.Y - from.Y) : heading - Math.PI + d.Num("angle", omen == "m131om_setu0f" ? Math.PI : 0);
            var shape = new Shape { Kind = "spot", From = from, Angle = angle, Width = x, Radius = x,
                To = line ? to : from + (Vector)Polar(y, angle), Color = d.ContainsKey("Color") ? Numbers(d.Get("Color")) : null };
            if (omen.StartsWith("Fan", StringComparison.OrdinalIgnoreCase)) { shape.Kind = "fan"; shape.Arc = Read(omen.Substring(3)); }
            else if (omen.StartsWith("gl_sircle_") && omen.Length >= 14)
            {
                shape.Kind = "circle"; double outer = Read(omen.Substring(10, 2));
                shape.Inner = outer > 0 ? x * Read(omen.Substring(12, 2)) / outer : 0;
            }
            else if (omen == "Circle" || omen == "n4b5_tr_g05o0g") shape.Kind = "circle";
            else if (omen.StartsWith("Rect") || omen.Contains("laser") || omen.Contains("knockaside")) shape.Kind = "rect";
            else if (omen == "Line" || omen == "m131om_setu0f" || line) shape.Kind = "line";
            return shape;
        }
        private static bool Valid(Point p) => Math.Abs(p.X - 100) < 200 && Math.Abs(p.Y - 100) < 200;
    }
}
