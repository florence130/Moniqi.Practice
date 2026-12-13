// Reduces one FFLogs DSR fight (Sources/DSR/FFLogs/<code>-<fight>: fight.json, masterdata.json,
// events.jsonl) to tables the scenarios are authored from. Coordinates are scenario-local yalms
// (game x/y minus the arena centre (100,100)); FFLogs' y is the game's z. Times are seconds from the
// start of the FFLogs phase the event falls in.
//   enemy-casts.tsv   every enemy begincast/cast: phase, t, ability, source, position, facing, target
//   markers.tsv       headmarkers, tethers and debuffs gained/lost on players
//   damage.tsv        per enemy ability: hits, mean and max unmitigated damage
//   incoming.tsv      every enemy hit on a player: unmitigated, dealt and absorbed amounts, damage type
//   enemy-hp.tsv      each enemy model's maximum HP and the phases it takes damage in
//   party-hp.tsv      each player's job and maximum HP
// `combine <dir> <dir> ...` merges the incoming.tsv and enemy-hp.tsv of several kills into numbers.tsv
// and enemy-hp.tsv in the parent directory of the first.
using System.Globalization;
using System.Text;
using System.Text.Json;

if (args[0] == "combine") { Combine.Run(args[1..]); return; }
if (args[0] == "mitigation") { Mitigation.Run(args[1..]); return; }
if (args[0] == "actions") { PlayerActions.Run(args[1..]); return; }
if (args[0] == "hitbuffs") { HitBuffs.Run(args[1], args[2..]); return; }
if (args[0] == "partyplan") { PartyPlan.Run(args[1..]); return; }
if (args[0] == "positionals") { Positionals.Run(args[1..]); return; }
var dir = args[0];
var inv = CultureInfo.InvariantCulture;
using var fightDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "fight.json")));
var fight = fightDoc.RootElement.GetProperty("data").GetProperty("reportData").GetProperty("report").GetProperty("fights")[0];
var pull = fight.GetProperty("startTime").GetInt64();
var phaseStarts = fight.GetProperty("phaseTransitions").EnumerateArray()
    .Select(p => (Id: p.GetProperty("id").GetInt32(), Start: p.GetProperty("startTime").GetInt64())).OrderBy(p => p.Start).ThenBy(p => p.Id).ToList();
string[] phaseNames = ["", "P1", "P1.5", "P2", "P3", "P4", "P4.5", "P5", "P6", "P7"];

using var masterDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "masterdata.json")));
var master = masterDoc.RootElement.GetProperty("data").GetProperty("reportData").GetProperty("report").GetProperty("masterData");
var abilities = new Dictionary<long, string>();
var abilityTypes = new Dictionary<long, string>();
foreach (var a in master.GetProperty("abilities").EnumerateArray())
{
    abilities[a.GetProperty("gameID").GetInt64()] = a.GetProperty("name").GetString() ?? "";
    abilityTypes[a.GetProperty("gameID").GetInt64()] = a.GetProperty("type").GetString() ?? "";
}
var actors = new Dictionary<int, (string Name, string Type, string Sub, long GameId)>();
foreach (var a in master.GetProperty("actors").EnumerateArray())
    actors[a.GetProperty("id").GetInt32()] = (a.GetProperty("name").GetString() ?? "", a.GetProperty("type").GetString() ?? "",
        a.TryGetProperty("subType", out var s) ? s.GetString() ?? "" : "", a.TryGetProperty("gameID", out var g) && g.ValueKind == JsonValueKind.Number ? g.GetInt64() : 0);

(string Phase, double T) When(long ts)
{
    var current = phaseStarts.LastOrDefault(p => p.Start <= ts);
    var id = current.Id == 0 ? 1 : current.Id;
    // FFLogs numbers DSR phases 1..8: P1 (door boss), P2, P3, P4, P4.5 (rescue), P5, P6, P7. A pull from
    // the checkpoint starts at 2, with 1 zero-length at the same timestamp.
    var name = id switch { 1 => "P1", 2 => "P2", 3 => "P3", 4 => "P4", 5 => "P4.5", 6 => "P5", 7 => "P6", 8 => "P7", _ => "P" + id };
    return (name, (ts - (current.Start == 0 ? pull : current.Start)) / 1000.0);
}
string Pos(JsonElement e, string key)
{
    if (!e.TryGetProperty(key, out var r) || !r.TryGetProperty("x", out var x)) return "\t\t";
    var fx = x.GetDouble() / 100 - 100; var fz = r.GetProperty("y").GetDouble() / 100 - 100;
    var facing = r.TryGetProperty("facing", out var f) ? f.GetDouble() / 100 : double.NaN;
    return $"{fx.ToString("0.00", inv)}\t{fz.ToString("0.00", inv)}\t{(double.IsNaN(facing) ? "" : facing.ToString("0.00", inv))}";
}
string Who(int id, int instance) => actors.TryGetValue(id, out var a) ? (a.Type == "Player" ? $"{a.Name}({a.Sub})" : $"{a.Name}#{instance}[{a.GameId}]") : id.ToString();
bool IsPlayer(int id) => actors.TryGetValue(id, out var a) && a.Type == "Player";

var casts = new StringBuilder("phase\tt\tpull_t\ttype\tability\tname\tsource\tx\tz\tfacing\tduration\ttarget\ttx\ttz\ttfacing\n");
var markers = new StringBuilder("phase\tt\tpull_t\ttype\tid\tname\tsource\ttarget\tx\tz\n");
var damage = new Dictionary<(long, string), (int Hits, double Sum, double Max)>();
var hits = new StringBuilder("phase\tt\tability\tname\tsource\tplayer\tx\tz\tfacing\tamount\tunmitigated\n");
// The friendly and enemy passes both return events between the two sides; keep each once.
var seen = new HashSet<string>();
var incoming = new StringBuilder("phase\tt\tability\tname\ttype\tsource_game_id\tjob\tunmitigated\tamount\tabsorbed\tmultiplier\ttick\tmax_hp\n");
var enemyHp = new Dictionary<long, (string Name, long MaxHp, SortedSet<string> Phases)>();
var partyHp = new Dictionary<int, long>();
foreach (var line in File.ReadLines(Path.Combine(dir, "events.jsonl")))
{
    if (!seen.Add(line)) continue;
    using var doc = JsonDocument.Parse(line);
    var e = doc.RootElement;
    var type = e.GetProperty("type").GetString()!;
    var ts = e.GetProperty("timestamp").GetInt64();
    var (phase, t) = When(ts);
    var src = e.TryGetProperty("sourceID", out var si) ? si.GetInt32() : -1;
    var srcInst = e.TryGetProperty("sourceInstance", out var sn) ? sn.GetInt32() : 0;
    var tgt = e.TryGetProperty("targetID", out var ti) ? ti.GetInt32() : -1;
    var tgtInst = e.TryGetProperty("targetInstance", out var tn) ? tn.GetInt32() : 0;
    var ability = e.TryGetProperty("abilityGameID", out var ab) ? ab.GetInt64() : 0;
    var head = $"{phase}\t{t.ToString("0.000", inv)}\t{((ts - pull) / 1000.0).ToString("0.000", inv)}\t{type}";
    if (type is "begincast" or "cast" && !IsPlayer(src))
    {
        var duration = e.TryGetProperty("duration", out var d) ? (d.GetDouble() / 1000).ToString("0.0", inv) : "";
        casts.Append($"{head}\t{ability}\t{abilities.GetValueOrDefault(ability)}\t{Who(src, srcInst)}\t{Pos(e, "sourceResources")}\t{duration}\t{(tgt >= 0 ? Who(tgt, tgtInst) : "")}\t{Pos(e, "targetResources")}\n");
    }
    else if (type is "headmarker" or "tether" || (type is "applydebuff" or "removedebuff" && IsPlayer(tgt) && !IsPlayer(src)))
    {
        var id = type == "headmarker" && e.TryGetProperty("markerID", out var m) ? m.GetInt64() : ability;
        markers.Append($"{head}\t{id}\t{abilities.GetValueOrDefault(ability)}\t{(src >= 0 ? Who(src, srcInst) : "")}\t{(tgt >= 0 ? Who(tgt, tgtInst) : "")}\t{Pos(e, "targetResources")}\n");
    }
    if (type == "damage" && !IsPlayer(src) && IsPlayer(tgt))
    {
        var amount = e.TryGetProperty("unmitigatedAmount", out var u) ? u.GetDouble() : e.TryGetProperty("amount", out var am) ? am.GetDouble() : 0;
        var key = (ability, phase);
        var cur = damage.GetValueOrDefault(key);
        damage[key] = (cur.Hits + 1, cur.Sum + amount, Math.Max(cur.Max, amount));
        var dealt = e.TryGetProperty("amount", out var am2) ? am2.GetDouble() : 0;
        hits.Append($"{phase}\t{t.ToString("0.000", inv)}\t{ability}\t{abilities.GetValueOrDefault(ability)}\t{Who(src, srcInst)}\t{Who(tgt, tgtInst)}\t{Pos(e, "targetResources")}\t{dealt}\t{amount}\n");
        // A hit a shield takes whole has no unmitigated amount in the log.
        var unmitigated = e.TryGetProperty("unmitigatedAmount", out var um) ? um.GetInt64().ToString(inv) : "";
        var absorbed = e.TryGetProperty("absorbed", out var abs) ? abs.GetInt64() : 0;
        var multiplier = e.TryGetProperty("multiplier", out var mu) ? mu.GetDouble().ToString("0.###", inv) : "";
        var tick = e.TryGetProperty("tick", out var tk) && tk.GetBoolean();
        var maxHp = e.TryGetProperty("targetResources", out var tr) && tr.TryGetProperty("maxHitPoints", out var mh) ? mh.GetInt64() : 0;
        var sourceGame = actors.TryGetValue(src, out var sa) ? sa.GameId : 0;
        incoming.Append($"{phase}\t{t.ToString("0.000", inv)}\t{ability}\t{abilities.GetValueOrDefault(ability)}\t{abilityTypes.GetValueOrDefault(ability)}\t{sourceGame}\t{actors[tgt].Sub}\t{unmitigated}\t{(long)dealt}\t{absorbed}\t{multiplier}\t{(tick ? 1 : 0)}\t{maxHp}\n");
    }
    if (type == "damage" && IsPlayer(src) && !IsPlayer(tgt) && actors.TryGetValue(tgt, out var enemy) &&
        e.TryGetProperty("targetResources", out var er) && er.TryGetProperty("maxHitPoints", out var emh) && emh.GetInt64() > 0)
    {
        var current = enemyHp.TryGetValue(enemy.GameId, out var known) ? known : (Name: enemy.Name, MaxHp: 0L, Phases: new SortedSet<string>());
        current.Phases.Add(phase);
        enemyHp[enemy.GameId] = (enemy.Name, Math.Max(current.MaxHp, emh.GetInt64()), current.Phases);
    }
    if (IsPlayer(tgt) && e.TryGetProperty("targetResources", out var pr) && pr.TryGetProperty("maxHitPoints", out var pmh))
        partyHp[tgt] = Math.Max(partyHp.GetValueOrDefault(tgt), pmh.GetInt64());
}
File.WriteAllText(Path.Combine(dir, "enemy-casts.tsv"), casts.ToString());
File.WriteAllText(Path.Combine(dir, "markers.tsv"), markers.ToString());
var dmg = new StringBuilder("phase\tability\tname\thits\tmean_unmitigated\tmax_unmitigated\n");
foreach (var ((ab, ph), v) in damage.OrderBy(k => k.Key.Item2).ThenBy(k => k.Key.Item1))
    dmg.Append($"{ph}\t{ab}\t{abilities.GetValueOrDefault(ab)}\t{v.Hits}\t{(v.Sum / v.Hits).ToString("0", inv)}\t{v.Max.ToString("0", inv)}\n");
File.WriteAllText(Path.Combine(dir, "damage.tsv"), dmg.ToString());
File.WriteAllText(Path.Combine(dir, "player-hits.tsv"), hits.ToString());
File.WriteAllText(Path.Combine(dir, "incoming.tsv"), incoming.ToString());
File.WriteAllText(Path.Combine(dir, "enemy-hp.tsv"), "game_id\tname\tmax_hp\tphases\n" + string.Concat(enemyHp.OrderBy(p => p.Key)
    .Select(p => $"{p.Key}\t{p.Value.Name}\t{p.Value.MaxHp}\t{string.Join(",", p.Value.Phases)}\n")));
File.WriteAllText(Path.Combine(dir, "party-hp.tsv"), "player\tmax_hp\n" + string.Concat(partyHp.OrderBy(p => p.Key)
    .Select(p => $"{Who(p.Key, 0)}\t{p.Value}\n")));
Console.WriteLine($"{dir}: casts/markers/damage written");
