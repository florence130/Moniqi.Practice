using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Triggernometry.Core;
using Triggernometry.Expressions.Maths;

namespace Moniqi.Desktop
{
    internal sealed partial class ChairEngine
    {
        private static readonly string[] Marks = { "attack1", "attack2", "attack3", "attack4", "attack5", "bind1", "bind2", "bind3", "stop1", "stop2", "square", "circle", "cross", "triangle", "attack6", "attack7", "attack8" };
        internal static int MarkNumber(string name) => Array.IndexOf(Marks, name);
        private int hpUntil;
        private string DoubleDragon()
        {
            if (clock >= hpUntil) return "";
            var dark = actors.Values.FirstOrDefault(a => a.Base == 12612 && a.Exists && a.Max > 0);
            var light = actors.Values.FirstOrDefault(a => a.Base == 12613 && a.Exists && a.Max > 0);
            if (dark == null || light == null) return "";
            double difference = 100.0 * light.Hp / light.Max - 100.0 * dark.Hp / dark.Max;
            return Math.Abs(difference) < .05 ? "双龙血量持平" : (difference > 0 ? "圣龙高 " : "邪龙高 ") + Math.Abs(difference).ToString("F1", Inv) + "%";
        }
        private void Callback(string name, string raw, Context ctx)
        {
            // Only structured practice results leave this evaluator. Never execute an
            // exported script or forward a command to ACT or the game.
            switch (name)
            {
                case "PictoACT":
                    if (raw.Contains("${!v:U7a1_光轮_b右safe}") && Scalar("U7a1_光轮_b右safe") == "")
                    {
                        // A simulator halo can appear just after the tether calculation.
                        // Wait for the real position instead of picking a default half.
                        var pending = ctx.Copy();
                        int until = clock + 1200;
                        void AtHalo()
                        {
                            if (Scalar("U7a1_光轮_b右safe") != "") { pending.Now = clock; Draw(pending.Expand(raw)); }
                            else if (clock < until) Later("halo", 60, AtHalo);
                        }
                        Later("halo", 60, AtHalo);
                    }
                    else Draw(ctx.Expand(raw));
                    break;
                case "AdvWm": case "place": Waymarks(ctx.Expand(raw)); break;
                case "mark":
                    string spec = ctx.Expand(raw);
                    var id = Regex.Match(spec, @"(?i)""ActorID""\s*:\s*""?(?:0x)?([A-F\d]{8})").Groups[1].Value;
                    var value = Regex.Match(spec, @"(?i)""MarkType""\s*:\s*(?:""(\w+)\s*""|(\d+))");
                    if (!value.Success) break;
                    string type = value.Groups[1].Value.ToLowerInvariant();
                    if (value.Groups[2].Success)
                    {
                        if (!int.TryParse(value.Groups[2].Value, out int index) || index > Marks.Length) break;
                        type = index == 0 ? "" : Marks[index - 1];
                    }
                    Mark(id, type); break;
                case "command": case "queue":
                    if (!raw.Contains("/mk ") && !raw.Contains("/e ") && !raw.Contains("cnlPublic") &&
                        !raw.Contains("publicChannel") && !raw.Contains("privateChannel")) break;
                    var text = ctx.Expand(raw);
                    foreach (Match mk in Regex.Matches(text, @"/mk\s+(\w+)\s+<(\w+)>", RegexOptions.IgnoreCase))
                    {
                        var target = mk.Groups[2].Value.ToLowerInvariant();
                        var who = target == "me" || target == "1" ? me :
                            int.TryParse(target, out var number) && number is >= 2 and <= 8
                                ? party.Where(a => a != me).ElementAt(number - 2) : actors.Values.FirstOrDefault(a => a.Mark == target);
                        if (who == null) continue;
                        string mark = mk.Groups[1].Value.ToLowerInvariant();
                        Mark(who.Id, mark == "clear" || mark == who.Mark ? "" : mark);
                    }
                    if (text.StartsWith("/e ", StringComparison.Ordinal) && !text.Contains("Debug") && !text.Contains("0x") &&
                        !text.Contains("修正为"))
                    {
                        string body = text.Substring(3);
                        var personal = body.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                            .FirstOrDefault(line => line.Contains("[" + me.Name + "]"));
                        Detail(personal ?? body, 5000);
                    }
                    break;
                case "hint": case "warn":
                    var lines = ctx.Expand(raw).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    if (lines.Length > 1 && double.TryParse(lines[0], System.Globalization.NumberStyles.Float, Inv, out double seconds))
                        Detail(string.Join(" · ", lines.Skip(1)), (int)(seconds * 1000));
                    else Detail(string.Join(" · ", lines), 4500);
                    break;
                case "InvokeOnMultipleEntities":
                    // The reviewed multi-actor callbacks only request local LockOn cues.
                    var parts = ctx.Expand(raw).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length != 2) break;
                    var effect = parts[1].Split(',').Select(v => v.Trim()).ToArray();
                    if (effect.Length < 3 || effect[0] != "LockOn" || effect[1] != "_address") break;
                    string selector = parts[0].Trim();
                    foreach (var a in party)
                    {
                        if (!a.Exists || selector.Contains("HP > 0") && a.Hp == 0) continue;
                        bool selected = selector switch
                        {
                            "IsPlayer = 1" or "IsPlayer && HP > 0" => true,
                            "IsH && HP > 0" => a.Seat is 2 or 3,
                            "IsD" => a.Seat >= 4, "IsTH" => a.Seat < 4, _ => false
                        };
                        if (selected) LockOn(a.Id, effect[2], effect.Length > 3 ? effect[3] : "3");
                    }
                    break;
                case "SetHeading":
                    // A recorded facing is a suggestion. The simulator's heading stays authoritative.
                    var facing = ctx.Expand(raw).Split(',');
                    if (facing.Length == 2 && facing[0].Trim() == me.Id)
                    {
                        Detail("请沿箭头调整面向", 3500);
                        Draw($"Tag: facing\nOmen: Line\nPos: {me.Id}\nAngle: {F(Read(facing[1]))}\nScale: 0.4, 7\nColor: 1,0.8,0.25\nt: 3.5");
                    }
                    break;
                case "SetStatusLoopVfx": case "LockOn": case "Channeling":
                    var fields = ctx.Expand(raw).Split(',').Select(s => s.Trim()).ToArray();
                    if (fields.Length < 2 || !actors.ContainsKey(fields[0])) break;
                    if (name == "Channeling" && fields.Length >= 4) Draw($"Tag: link{fields[0]}\nOmen: Line\nPos: {fields[0]}\nTarget: {fields[1]}\nt: {fields[3]}\nScale: 0.3, _d");
                    else if (name == "LockOn") LockOn(fields[0], fields[1], fields.Length > 2 ? fields[2] : "7");
                    else Draw($"Tag: vfx{fields[0]}\nAction: {(fields[1] == "0" ? "Remove" : "Add")}\nOmen: Circle\nPos: {fields[0]}\nt: 7\nScale: 2.3\nColor: 1,0.8,0.25,0.18");
                    break;
                case "U6a6_血量差":
                    if (raw != "${mode}" && config.GetDictVariable("U6a_cfg").GetStringValue("P6_血量差悬浮窗_b启用") != "0")
                        hpUntil = clock + Math.Max(0, Math.Min(90000, Millis(ctx.Expand(raw))));
                    break;
                case "U7a2_DD_滑冰求解": case "U7a2_IceSkatingSolver":
                    if (raw == "Solve") Ice(name == "U7a2_IceSkatingSolver"); break;
                case "U6a22b_塔": Meteors(); break;
            }
        }
        private void LockOn(string id, string effect, string duration)
        {
            // Represent a model icon as a ring around its recipient. This radius is for
            // visibility at map scale and does not claim to be the damage radius.
            string color = effect == "m0389trg_a0n" || effect == "d1050trg_t0w" ? "0.25,1,0.75" : "1,0.45,0.2";
            Draw($"Tag: lock-{id}\nOmen: Circle\nPos: {id}\nt: {duration}\nScale: 2.4\nColor: {color},0.14");
        }
        private void Mark(string id, string type)
        {
            if (!actors.TryGetValue(id, out var target)) return;
            if (type == "attack") type = Marks.Take(5).FirstOrDefault(m => party.All(p => p.Mark != m)) ?? "";
            if (type == "clear") type = "";
            if (type != "" && MarkNumber(type) < 0 || target.Mark == type) return;
            if (type != "") foreach (var a in actors.Values) if (a.Mark == type) a.Mark = "";
            target.Mark = type; Set("myMarker", me.Mark);
            if (type != "") Dispatch($"[00:00:00.000] Practice 1D:Add:{MarkNumber(type)}:{me.Id}:{me.Name}:{id}:{target.Name}:");
        }
        private void Simple(string caster, string action, string x, string y, string heading)
        {
            var value = vars.GetDictVariable("简易播报")?.GetStringValue(action);
            if (string.IsNullOrEmpty(value)) return;
            string spec = $"Tag: simple-{caster}-{action}\nPos: {x}, {y}\nAngle: {heading}";
            foreach (string pair in value.Split('|'))
            {
                int pos = pair.IndexOf('=');
                if (pos <= 0) continue;
                string key = pair.Substring(0, pos).Trim(), data = pair.Substring(pos + 1).Trim();
                if (key == "tts") Speak(data);
                else if (key != "_") spec += "\n" + key + ": " + data;
            }
            Draw(spec);
        }

        // Resolve the same three practice callbacks from simulation values only. No script host.
        private void Ice(bool legacy)
        {
            string dir = Scalar(legacy ? "U7a2_滑冰_冰dir8" : "U7a2_DD_冰dir8");
            if (dir == "") return;
            double h = (Read(dir) - 4) * Math.PI / 4;
            double x = -(me.X - 100) * Math.Cos(h) + (me.Y - 100) * Math.Sin(h);
            double y = -(me.X - 100) * Math.Sin(h) - (me.Y - 100) * Math.Cos(h);
            string state = y < -Math.Abs(x) - 10 ? "Back" : x * x + y * y <= 144 ? "Center" : -y >= .03 * x * x - 12.1 ? "Side" : "Front";
            double best = 0;
            if (state == "Front")
            {
                // The ice slide is 32y long. Intersect the landing circle with the rear cone
                // and arena, then bisect the largest legal arc. This also handles the seam at ±π.
                double[] edges = { 0, 2 * Math.PI };
                var cuts = new List<double>(edges);
                void Intersect(double a, double b, double c)
                {
                    double v = (c - a * x - b * y) / (32 * Math.Sqrt(a * a + b * b));
                    if (Math.Abs(v) > 1) return;
                    foreach (var t in new[] { Math.Atan2(a, b) + Math.Acos(v), Math.Atan2(a, b) - Math.Acos(v) })
                        cuts.Add((t + 2 * Math.PI) % (2 * Math.PI));
                }
                Intersect(1, 1, -10); Intersect(-1, 1, -10); Intersect(x, y, (x * x + y * y - 624) / 2);
                cuts.Sort();
                double width = 0;
                for (int i = 0; i + 1 < cuts.Count; i++)
                {
                    double mid = (cuts[i] + cuts[i + 1]) / 2, dx = x + 32 * Math.Sin(mid), dy = y + 32 * Math.Cos(mid);
                    if (dx * dx + dy * dy > 400.001 || dy > -Math.Abs(dx) - 10 || cuts[i + 1] - cuts[i] <= width) continue;
                    best = mid; width = cuts[i + 1] - cuts[i];
                }
                if (width == 0) state = "Side";
                else if (Math.Abs(x) < .001) best = Math.PI;
                best += h - Math.PI;
            }
            Set(legacy ? "U7a2_滑冰_PositionState" : "U7a2_DD_当前位置", state);
            Set(legacy ? "U7a2_滑冰_Safestθ" : "U7a2_DD_θ最优", F(best));
        }
        private void Meteors()
        {
            var outer = vars.GetListVariable("U6a22b_外塔"); var inner = vars.GetListVariable("U6a22b_内塔");
            var holders = vars.GetListVariable("U6a22b_陨石")?.Values.Select(v => Array.FindIndex(party, a => a.Id == v.ToString())).OrderBy(i => i).ToArray();
            if (outer?.Size != 12 || inner?.Size != 4 || holders?.Length != 2 || holders[0] < 0 || holders[0] % 4 == holders[1] % 4) return;
            int[] pairs = { 0, 2, 1, 3 };
            bool vertical = holders[0] % 4 <= 1;
            var swap = "不换";
            if ((holders[0] % 4 ^ holders[1] % 4) != 1)
            {
                int a = Array.IndexOf(pairs, holders[0] % 4 ^ 1), b = Array.IndexOf(pairs, holders[1] % 4);
                (pairs[a], pairs[b]) = (pairs[b], pairs[a]);
                swap = (a == 0 ? "上" : "下") + (b == 1 ? "左" : "右");
            }
            var towers = Enumerable.Repeat(-1, 8).ToArray(); var flex = new List<int>();
            for (int q = 0; q < 4; q++)
            {
                int lead = pairs[q] + (holders.Contains(pairs[q]) ? 0 : 4);
                int[] candidates = { q * 3, (q * 3 + 1) % 12, (q * 3 + 11) % 12, 12 + (q + 3) % 4 };
                var active = candidates.Where(i => (i < 12 ? outer.Peek(i + 1) : inner.Peek(i - 11)).ToString() == "1").ToArray();
                if (active.Length == 0 || active.Length > 3) return;
                towers[lead] = active[0];
                if (active.Length > 1) towers[lead ^ 4] = active[1];
                if (active.Length > 2) flex.Add(active[2]);
            }
            if (flex.Count != towers.Count(i => i == -1)) return;
            if (flex.Count == 1) towers[Array.IndexOf(towers, -1)] = flex[0];
            int seat = me.Seat, sector = Array.IndexOf(pairs, seat % 4), tower = towers[seat];
            bool mine = holders.Contains(seat), outside = tower >= 0 && tower < 12;
            bool cardinal = seat < 4 ? mine : !holders.Contains(seat - 4);
            int secondDir = (sector * 2 - (outside && cardinal ? 0 : 1) + (mine ? 4 : 0) + 8) % 8;
            int nw = holders.First(i => Array.IndexOf(pairs, i % 4) < 2), se = holders.First(i => i != nw);
            int arc = (towers[nw] - towers[se] + 12) % 12 * 30;
            int degrees = !mine ? 0 : seat == nw ? arc : 360 - arc;
            string member = mine ? "自" : holders.Contains(seat ^ 4) ? "同" : "无";
            Dispatch($"U6a22b_塔1:b南北陨石:{Bit(vertical)}:pIdx西北陨石:{nw + 1}:pIdx东南陨石:{se + 1}:西北度数:{arc}:换位:{swap}");
            Dispatch($"U6a22b_塔1_自:同组陨石:{member}:度数:{degrees}:b换组:{Bit(sector != new[] { 0, 2, 1, 3 }[seat % 4])}:dir4初:{sector}:塔idx1:{(tower >= 0 ? tower : flex[0])}:塔idx2:{(tower >= 0 ? -1 : flex[1])}");
            Dispatch($"U6a22b_塔2:b外:{Bit(outside)}:dir8:{secondDir}");
        }
    }
}
