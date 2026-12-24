using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Moniqi.Control.Protocol;
using Triggernometry.Core;
using Triggernometry.Core.Variables;
using Triggernometry.Expressions.Maths;
using Triggernometry.Expressions.String.Models;
using Triggernometry.Expressions.String.Utils;

namespace Moniqi.Desktop
{
    internal sealed partial class ChairEngine
    {
        internal sealed class Actor
        {
            internal string Id, Name, Target = "E0000000", Mark = "";
            internal int Seat = -1, Job, Base;
            internal double X, Y, Z, H;
            internal uint Hp, Max;
            internal bool TankStance, Exists;
            internal Actor Clone() => (Actor)MemberwiseClone();
        }
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly string[] JobNames = { "骑骑士", "僧武僧", "战战士", "龙龙骑", "诗诗人", "白白魔", "黑黑魔", "秘秘术", "召召唤", "学学者", "双双剑", "忍忍者", "机机工", "暗黑骑", "占占星", "武武士", "赤赤魔", "青青魔", "绝绝枪", "舞舞者", "钐钐镰", "贤贤者", "蛇蝰蛇", "绘绘灵" };
        private readonly Dictionary<string, Actor> actors = new Dictionary<string, Actor>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Actor[] party = new Actor[8];
        private Actor me;
        private int npcCounter;
        private readonly HashSet<string> doomTargets = new HashSet<string>();
        private string doomSource;
        private static string F(double value) => value.ToString("0.####", Inv);
        private static string Bit(bool v) => v ? "1" : "0";
        private static int Hex(string s) => int.TryParse(s, NumberStyles.HexNumber, Inv, out var n) ? n : 0;
        private static double Read(string value) => double.TryParse(value, NumberStyles.Float, Inv, out double n) && Math.Abs(n) <= 100000 ? n : 0;
        private string Alias(string raw, bool npc = false)
        {
            if (raw == "" || raw == "00000000" || raw == "E0000000") return "E0000000";
            if (aliases.TryGetValue(raw, out string id)) return id;
            if ((!npc && !raw.StartsWith("4", StringComparison.Ordinal)) || raw.Length != 8 || Hex(raw) == 0 || npcCounter >= 2048) return "E0000000";
            // Keep the simulator's relative enemy slot order for the original sort keys.
            id = raw.StartsWith("4000FE", StringComparison.OrdinalIgnoreCase) ? raw.ToUpperInvariant() : (0x41000000 + ++npcCounter).ToString("X8");
            aliases[raw] = id;
            actors[id] = new Actor { Id = id, Name = "敌人", Exists = true };
            return id;
        }
        private void InitParty(int seat)
        {
            for (int i = 0; i < 8; i++)
            {
                var a = party[i] = new Actor { Id = (0x10000001 + i).ToString("X8"), Name = Context.Seats[i], Seat = i };
                actors[a.Id] = a;
                vars.GetDictVariable("partyIdToRole８", true).SetValue(a.Id, string.Concat(a.Name.Select(ch => (char)(ch + 0xfee0))));
            }
            me = party[seat];
            vars.List["party"] = new VariableList(party.Select(p => p.Id));
            vars.List["pname"] = new VariableList(Context.Seats);
            Set("myIdx", (seat + 1).ToString(Inv)); Set("myIdx_isG1", Bit(seat % 2 == 0));
            Set("myIdx_isTH", Bit(seat < 4)); Set("myIdx_isTM", Bit(seat < 2 || seat == 4 || seat == 5));
            Set("myMarker", "");
        }
        private void UpdateActors(ActorSnapshot[] input)
        {
            foreach (var a in actors.Values) if (a.Seat >= 0 || a.Base != 0 && a.Base < 0x100000) a.Exists = false;
            foreach (var source in input ?? Array.Empty<ActorSnapshot>())
            {
                if (source?.id == null || source.id.Length != 14 || !source.id.StartsWith("actor:", StringComparison.OrdinalIgnoreCase)) continue;
                var raw = source.id.Substring(6);
                if (!uint.TryParse(raw, NumberStyles.AllowHexSpecifier, Inv, out var numeric) || numeric is 0 or 0xE0000000) continue;
                Actor a;
                if (source.kind == "enemy")
                {
                    if (!actors.TryGetValue(Alias(raw, true), out a)) continue;
                }
                else
                {
                    if (source.role < 0 || source.role >= 8) continue;
                    a = party[source.role]; aliases[raw] = a.Id;
                }
                a.Exists = true; a.Job = source.classJob; a.Hp = source.hp; a.Max = source.maxHp;
                a.X = source.x + 100; a.Y = source.z + 100; a.Z = source.y; a.H = source.rotation;
            }
            Set("partyIsStandard", Bit(party.All(a => a.Exists)));
        }
        private string Entity(string id, string prop, string[] args)
        {
            id = id.Trim();
            var a = id == "" ? me : actors.TryGetValue(id, out var found) ? found : null;
            if (id.StartsWith("BNpcId", StringComparison.OrdinalIgnoreCase) && id.Contains("="))
            {
                int type = (int)Read(id.Substring(id.IndexOf('=') + 1));
                a = actors.Values.FirstOrDefault(actor => actor.Exists && actor.Base == type);
            }
            if (prop.Equals("exist", StringComparison.OrdinalIgnoreCase)) return Bit(a?.Exists == true);
            if (a == null) throw new InvalidOperationException("Entity unavailable");
            string job = a.Job >= 19 && a.Job <= 42 ? JobNames[a.Job - 19] : "·" + a.Name;
            switch (prop.ToLowerInvariant())
            {
                // A visual anchor is an opaque practice ID, never an address in the client.
                case "address": case "id": return a.Id;
                case "name": return a.Name;
                case "jobcn1": case "jobtcn1": return job.Substring(0, 1);
                case "jobcn2": return job.Substring(1);
                case "hp": return a.Hp.ToString(Inv);
                case "maxhp": return a.Max.ToString(Inv);
                case "bnpcid": return a.Base.ToString(Inv);
                case "targetid": return a.Target;
                case "marker": return a.Mark;
                case "markerid": return MarkNumber(a.Mark).ToString(Inv);
                case "ist": return Bit(a.Seat is 0 or 1);
                case "ish": return Bit(a.Seat is 2 or 3);
                case "isth": return Bit(a.Seat is >= 0 and < 4);
                case "isr": return Bit(a.Seat == 6 || a.Seat == 7);
                case "hastankstance": return Bit(a.TankStance);
                case "x": return F(a.X); case "y": return F(a.Y); case "heading": return F(a.H);
                case "xy": case "x, y": case "x,y": return F(a.X) + ", " + F(a.Y);
                case "pos": return F(a.X) + ", " + F(a.Y) + ", " + F(a.Z);
                case "distanceto": case "anglefrom": case "dirfrom":
                    double[] v = args.Select(MathParser.Parse).ToArray();
                    v[0] = a.X - v[0]; v[1] = a.Y - v[1];
                    if (prop.Equals("dirfrom", StringComparison.OrdinalIgnoreCase)) return F(MathParser.RoundvecFunction(v));
                    if (prop.Equals("anglefrom", StringComparison.OrdinalIgnoreCase)) return F(Math.Atan2(v[0], v[1]));
                    return F(Math.Sqrt(v[0] * v[0] + v[1] * v[1] + (v.Length > 2 ? Math.Pow(a.Z - v[2], 2) : 0)));
                default: throw new FormatException("Entity property unavailable: " + prop);
            }
        }
        private VariableTable PartyTable(string columns, string filter)
        {
            var table = new VariableTable();
            var fields = ArgHelper.SplitArguments(columns);
            var properties = fields.Select(f => new MemberExpression(f)).ToArray();
            table.SetRow(0, fields);
            foreach (var a in party)
            {
                if (!a.Exists || filter.Contains("!IsT") && a.Seat < 2 || filter.Contains("HP > 0") && a.Hp == 0) continue;
                table.SetRow(table.Height, properties.Select(p => Entity(a.Id, p.Name, p.Args)).ToArray());
            }
            return table;
        }
        private string Label(string id) => actors.TryGetValue(id, out var a) ? a.Name : "";
        private static string Coords(Actor a) => $"{F(a.X)}:{F(a.Y)}:{F(a.Z)}:{F(a.H)}";
        private static string Duration(string raw) => Read(raw).ToString("0.00", Inv);
        // A room can supply log records. Only numeric atoms may reach an expression
        // through a regex capture. Names, ability labels and chat never enter the host.
        private static bool NumericFields(string[] f)
        {
            for (int i = 2; i < f.Length - 1; ++i)
            {
                bool label = f[0] switch
                {
                    "20" or "21" or "22" => i is 3 or 5 or 7,
                    "26" or "30" => i is 3 or 6 or 8,
                    "27" => i == 3, "35" => i is 3 or 5,
                    _ => false
                };
                if (label) continue;
                var v = f[i];
                if (v.Length > 20) return false;
                if (v.Length == 0) continue;
                if (v.Length <= 8 && uint.TryParse(v, NumberStyles.AllowHexSpecifier, Inv, out _)) continue;
                if (!decimal.TryParse(v, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, Inv, out _)) return false;
            }
            return true;
        }
        private void Input(string[] f)
        {
            if (!NumericFields(f)) return;
            string id, tid;
            void Emit(string message) => Dispatch("[" + TimeSpan.FromMilliseconds(Math.Max(0, clock)).ToString(@"hh\:mm\:ss\.fff", Inv) + "] Practice " + message);
            void Position(Actor actor) => Emit(profile.Legacy
                ? $"AAA:10F:{actor.Id}:敌人::{actor.Base}:{Coords(actor)}"
                : $"110F:{actor.Id}:敌人::{actor.Base}:{Coords(actor)}:");
            switch (f[0])
            {
                case "M0" when f.Length == 5:
                    Emit($"101:{(profile.Group == "U6a" ? "8003759A" : "00000000")}:{f[2]}:{f[3]}:"); break;
                case "M1" or "M2" or "M3" when f.Length == 9:
                    id = Alias(f[2], true);
                    if (!actors.TryGetValue(id, out var npc) || npc.Seat >= 0) break;
                    if (f[0] is "M1" or "M2")
                    {
                        // Simulation slots are reused after despawn. A new object in the same
                        // slot must not inherit a crystal icon or another enemy's target.
                        npc.Mark = "";
                        npc.Target = "E0000000";
                    }
                    npc.Base = Hex(f[3]); npc.X = Read(f[4]); npc.Y = Read(f[5]); npc.Z = Read(f[6]); npc.H = Read(f[7]); npc.Exists = true;
                    if (f[0] == "M2")
                    {
                        Emit($"1105:{id}::{f[3]}:{Coords(npc)}:");
                        Emit($"105:Add:{id}:BNpcID:{f[3]}:Heading:{f[7]}:PosX:{f[4]}:PosY:{f[5]}:PosZ:{f[6]}:");
                    }
                    else if (f[0] == "M1")
                    {
                        // The practice world spawns Nidhogg at the P3 transition instead of
                        // sending retail's director transition. Do not fire this at pull start.
                        if (npc.Base == 12605 && profile.Group == "U6a" && !Phase.StartsWith("P3", StringComparison.Ordinal))
                            Emit("21:00000000:80000001:39A:");
                        Emit($"03:{id}:敌人:::::::{npc.Base}:::::::{Coords(npc)}:");
                    }
                    // SetPosition also fires on ordinary recentres. Fatebreaker's actual
                    // disappearance and return are model timelines, not teleports.
                    else if (npc.Base != 17819) Position(npc);
                    break;
                case "M4" when f.Length == 5:
                    if (actors.TryGetValue(Alias(f[2], true), out var owner)) owner.Target = Alias(f[3]); break;
                case "M5" when f.Length == 6:
                    if (actors.TryGetValue(Alias(f[2], true), out var anim))
                    {
                        anim.Base = Hex(f[3]);
                        if (anim.Base == 17819 && f[4] == "1E43" && profile.Group == "U7a")
                            Position(anim);
                        Emit($"10197:{anim.Id}:敌人::{Hex(f[3])}:{Coords(anim)}:{f[4]}:");
                    }
                    break;
                case "M6" when f.Length == 6: Emit($"10A:{Alias(f[2], true)}:{f[3]}:{f[4]}:"); break;
                case "M7" when f.Length == 5:
                    Emit($"10B:{actors.Values.FirstOrDefault(a => a.Exists && a.Base == 12604)?.Id ?? "40000000"}::{f[2]}:{f[3]}:"); break;
                case "20" when f.Length == 14:
                    id = Alias(f[2], true); tid = Alias(f[6]);
                    Emit($"14:{id}:{Label(id)}:{f[4]}:技能:{tid}:{Label(tid)}:{Duration(f[8])}:{f[9]}:{f[10]}:{f[11]}:{f[12]}:");
                    if (profile.Group == "U6a" && f[4] == "63D3")
                    {
                        // The knights are already standing at the first layout on a direct entry.
                        foreach (var knight in actors.Values.Where(a => a.Exists && a.Base is 12601 or 12632).ToArray())
                            Emit($"110F:{knight.Id}:敌人::{knight.Base}:{Coords(knight)}:");
                    }
                    if (f[4] == "9CF3" && !profile.Legacy)
                    {
                        // Both lists are referenced with strict (!l) access before either
                        // colour has necessarily appeared. Each mirror cast starts empty.
                        vars.List["U7a2_镜子_红dir8"] = new VariableList();
                        vars.List["U7a2_镜子_白dir8"] = new VariableList();
                    }
                    break;
                case "263" when f.Length == 9:
                    id = Alias(f[2], true);
                    if (profile.Group == "U6a" && f[3] == "737C") EnsureMeteorGrid();
                    Emit($"107:{id}:{f[3]}:{f[4]}:{f[5]}:{f[6]}:{f[7]}:");
                    Simple(id, f[3], f[4], f[5], f[7]); break;
                case "21" or "22" when f.Length == 48:
                    id = Alias(f[2]); tid = Alias(f[6]);
                    if (profile.Group == "U6a" && f[4] == "6B94")
                    {
                        // In practice the release can target a helper only. The subsequent
                        // BA0 applications are the authoritative four recipients.
                        doomSource = id;
                        if (f[0] == "22" && tid.StartsWith("1")) doomTargets.Add(tid);
                    }
                    var fields = new string[46];
                    fields[0] = id; fields[1] = Label(id); fields[2] = f[4]; fields[3] = "技能"; fields[4] = tid; fields[5] = Label(tid);
                    Array.Copy(f, 30, fields, 28, 4); Array.Copy(f, 40, fields, 38, 7);
                    Emit((f[0] == "21" ? "15:" : "16:") + string.Join(":", fields));
                    if (f[45] == "0" || f[45] == "") Emit($"108:{id}:{f[4]}:{f[44]}:0:{f[40]}:{f[41]}:{f[42]}:{f[43]}:");
                    break;
                case "26" or "30" when f.Length == 13:
                    id = Alias(f[5]); tid = Alias(f[7]);
                    if (actors.TryGetValue(tid, out var recipient) && Hex(f[2]) is 79 or 91 or 743 or 1833) recipient.TankStance = f[0] == "26";
                    var duration = Read(f[4]) == 0 && f[0] == "26" ? "9999.00" : Duration(f[4]);
                    Emit($"{(f[0] == "26" ? "1A" : "1E")}:{f[2]}:状态:{duration}:{id}:{Label(id)}:{tid}:{Label(tid)}:{f[9]}:{f[10]}:{f[11]}:");
                    if (f[0] == "26" && f[2] == "BA0" && doomSource != null && Phase == "P52" &&
                        tid.StartsWith("1") && doomTargets.Add(tid))
                        Emit($"16:{doomSource}:敌人:6B94:技能:{tid}:{Label(tid)}:");
                    break;
                case "27" when f.Length == 9:
                    if (profile.Group == "U6a" && f[6] == "011D") EnsureMeteorGrid();
                    tid = Alias(f[2]); Emit($"1B:{tid}:{Label(tid)}:0000:0000:{f[6]}:0:"); break;
                case "35" when f.Length == 10:
                    id = Alias(f[2]); tid = Alias(f[4]); Emit($"23:{id}:{Label(id)}:{tid}:{Label(tid)}:0000:0000:{f[8]}:");
                    if (actors.TryGetValue(id, out var caster) && caster.Base > 0) Emit($"1023:{f[8]}:{id}:敌人::{caster.Base}:{Coords(caster)}:{tid}:"); break;
                case "271" when f.Length == 10:
                    if (actors.TryGetValue(Alias(f[2], true), out var moved))
                    { moved.X = Read(f[6]); moved.Y = Read(f[7]); moved.Z = Read(f[8]); moved.H = Read(f[3]); }
                    break;
                case "273" when f.Length == 9:
                    if (actors.TryGetValue(Alias(f[2], true), out var model)) Emit(profile.Legacy
                        ? $"AAA:202:{f[4]}:{model.Id}:敌人::{model.Base}:{Coords(model)}"
                        : $"1003F:{model.Id}:敌人::{model.Base}:{Coords(model)}:{f[4]}:");
                    break;
            }
        }
        private void EnsureMeteorGrid()
        {
            // Standalone meteor practice skips the preceding dialogue. Initialise the
            // two empty grids only; no announcement or fictional cast is injected.
            if (vars.GetListVariable("U6a22b_外塔") != null) return;
            vars.List["U6a22b_外塔"] = new VariableList(Enumerable.Repeat("0", 12));
            vars.List["U6a22b_内塔"] = new VariableList(Enumerable.Repeat("0", 4));
        }
    }
}
