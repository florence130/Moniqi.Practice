using System.Globalization;
using System.Text;
using System.Text.Json;

// `positionals <dir> <dir> ...`: where each player stood on each hit it landed on an enemy, in
// positionals.tsv (parent directory of the first kill). Per hit: phase, time, job, ability, the
// enemy, the distance between the two centres, and the bearing of the player from the enemy
// relative to the enemy's facing (degrees, -180..180, 0 straight ahead, 180 behind; the sign
// follows the game's rotation, from +z towards +x). The player's position is its cast's, the
// enemy's position and facing the damage event's that cast lands. FFLogs facing runs from +x
// towards +y; the game's is pi/2 minus it, which the console check confirms: the tanks under the
// bosses' auto-attacks sit at 0.
static class Positionals
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static void Run(string[] dirs)
    {
        var rows = new StringBuilder("kill\tphase\tt\tjob\tability\tname\tenemy\tdistance\tbearing\ttrue_north\n");
        var autoBearings = new List<double>();
        foreach (var dir in dirs)
        {
            var kill = Path.GetFileName(dir.TrimEnd('/', '\\'));
            using var fightDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "fight.json")));
            var fight = fightDoc.RootElement.GetProperty("data").GetProperty("reportData").GetProperty("report").GetProperty("fights")[0];
            var pull = fight.GetProperty("startTime").GetInt64();
            var phaseStarts = fight.GetProperty("phaseTransitions").EnumerateArray()
                .Select(p => (Id: p.GetProperty("id").GetInt32(), Start: p.GetProperty("startTime").GetInt64())).OrderBy(p => p.Start).ThenBy(p => p.Id).ToList();
            using var masterDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "masterdata.json")));
            var master = masterDoc.RootElement.GetProperty("data").GetProperty("reportData").GetProperty("report").GetProperty("masterData");
            var names = new Dictionary<long, string>();
            foreach (var a in master.GetProperty("abilities").EnumerateArray())
                names[a.GetProperty("gameID").GetInt64()] = a.GetProperty("name").GetString() ?? "";
            var players = new Dictionary<int, string>();
            var enemies = new Dictionary<int, string>();
            foreach (var a in master.GetProperty("actors").EnumerateArray())
            {
                var type = a.GetProperty("type").GetString();
                var id = a.GetProperty("id").GetInt32();
                if (type == "Player") players[id] = a.TryGetProperty("subType", out var s) ? s.GetString() ?? "" : "";
                else if (type == "NPC") enemies[id] = a.GetProperty("name").GetString() ?? "";
            }
            (string Phase, double T) When(long ts)
            {
                var current = phaseStarts.LastOrDefault(p => p.Start <= ts);
                var id = current.Id == 0 ? 1 : current.Id;
                var name = id switch { 1 => "P1", 2 => "P2", 3 => "P3", 4 => "P4", 5 => "P4.5", 6 => "P5", 7 => "P6", 8 => "P7", _ => "P" + id };
                return (name, (ts - (current.Start == 0 ? pull : current.Start)) / 1000.0);
            }
            // The player's position comes from its cast (a damage event carries only the target's),
            // the enemy's from the damage event that cast lands.
            var castAt = new Dictionary<(int Source, long Ability, int Target), (double X, double Z, bool TrueNorth)>();
            // Players under True North (status 1250), which lands any positional.
            var trueNorth = new HashSet<int>();
            var enemyAt = new Dictionary<int, (double X, double Z, double Facing)>();
            var seen = new HashSet<string>();
            foreach (var line in File.ReadLines(Path.Combine(dir, "events.jsonl")))
            {
                if (!seen.Add(line)) continue;
                using var doc = JsonDocument.Parse(line);
                var e = doc.RootElement;
                var type = e.GetProperty("type").GetString();
                var src = e.TryGetProperty("sourceID", out var si) ? si.GetInt32() : -1;
                var tgt = e.TryGetProperty("targetID", out var ti) ? ti.GetInt32() : -1;
                // Calibration: a boss's auto-attack lands on the tank it faces.
                if (type == "damage" && enemies.ContainsKey(src) && players.ContainsKey(tgt) && enemyAt.TryGetValue(src, out var boss) &&
                    names.GetValueOrDefault(e.GetProperty("abilityGameID").GetInt64()) is "attack" or "Attack" &&
                    e.TryGetProperty("targetResources", out var tank) && tank.TryGetProperty("x", out var tx))
                {
                    var b = Math.IEEERemainder(Math.Atan2(tx.GetDouble() / 100 - boss.X, tank.GetProperty("y").GetDouble() / 100 - boss.Z) - boss.Facing, 2 * Math.PI) * 180 / Math.PI;
                    autoBearings.Add(b);
                }
                if (e.TryGetProperty("abilityGameID", out var aura) && aura.GetInt64() == 1_001_250)
                {
                    if (type is "applybuff" or "refreshbuff") trueNorth.Add(tgt);
                    else if (type == "removebuff") trueNorth.Remove(tgt);
                }
                if (!players.TryGetValue(src, out var job) || !enemies.TryGetValue(tgt, out var enemy)) continue;
                if (type == "cast" && e.TryGetProperty("sourceResources", out var me) && me.TryGetProperty("x", out var cx))
                {
                    castAt[(src, e.GetProperty("abilityGameID").GetInt64(), tgt)] = (cx.GetDouble() / 100, me.GetProperty("y").GetDouble() / 100, trueNorth.Contains(src));
                    continue;
                }
                if (type != "damage" || e.TryGetProperty("tick", out var tick) && tick.GetBoolean()) continue;
                if (!castAt.Remove((src, e.GetProperty("abilityGameID").GetInt64(), tgt), out var p) || !e.TryGetProperty("targetResources", out var them) ||
                    !them.TryGetProperty("x", out var ex) || !them.TryGetProperty("facing", out var ef)) continue;
                enemyAt[tgt] = (ex.GetDouble() / 100, them.GetProperty("y").GetDouble() / 100, Math.PI / 2 - ef.GetDouble() / 100);
                var dx = p.X - ex.GetDouble() / 100;
                var dz = p.Z - them.GetProperty("y").GetDouble() / 100;
                var bearing = Math.IEEERemainder(Math.Atan2(dx, dz) - (Math.PI / 2 - ef.GetDouble() / 100), 2 * Math.PI) * 180 / Math.PI;
                var ability = e.GetProperty("abilityGameID").GetInt64();
                var (phase, t) = When(e.GetProperty("timestamp").GetInt64());
                rows.Append($"{kill}\t{phase}\t{t.ToString("0.000", Inv)}\t{job}\t{ability}\t{names.GetValueOrDefault(ability)}\t{enemy}\t" +
                    $"{Math.Sqrt(dx * dx + dz * dz).ToString("0.0", Inv)}\t{bearing.ToString("0", Inv)}\t{(p.TrueNorth ? 1 : 0)}\n");
            }
        }
        var outDir = Path.GetDirectoryName(Path.GetFullPath(dirs[0]).TrimEnd('/', '\\'))!;
        File.WriteAllText(Path.Combine(outDir, "positionals.tsv"), rows.ToString());
        Console.WriteLine($"positionals.tsv written to {outDir}");
        // The bearing convention: the tanks under the bosses' auto-attacks should sit at 0.
        for (var from = -180; from < 180; from += 30)
            Console.WriteLine($"auto-attack bearing {from}..{from + 30}: {autoBearings.Count(b => b >= from && b < from + 30)}");
    }
}
