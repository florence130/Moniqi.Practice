using System.Globalization;
using System.Text;
using System.Text.Json;

// `actions <dir> <dir> ...`: what the retail players pressed, per kill. player-actions.tsv (in each
// kill's directory) has every player cast: phase, time, job, ability, target, the player's position
// and facing, the boss it stood nearest to (distance and angle off that boss's facing, for
// positionals) and the cue it followed, the last enemy cast begun before it. cooldowns.tsv (in the
// parent directory of the first kill) keeps, per kill, job and ability, the abilities a player
// pressed at least 30 seconds apart on median (burst windows, mitigation, invulnerabilities, tank
// swaps, healing cooldowns) with every use and its cue, so a plan can be read across the kills.
static class PlayerActions
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static void Run(string[] dirs)
    {
        var cooldowns = new StringBuilder("kill\tjob\tability\tname\tuses\tmedian_gap\tuses_at\n");
        foreach (var dir in dirs)
        {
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
                var id = a.GetProperty("id").GetInt32();
                if (a.GetProperty("type").GetString() == "Player") players[id] = a.TryGetProperty("subType", out var s) ? s.GetString() ?? "" : "";
                else enemies[id] = a.GetProperty("name").GetString() ?? "";
            }

            (string Phase, double T) When(long ts)
            {
                var current = phaseStarts.LastOrDefault(p => p.Start <= ts);
                var id = current.Id == 0 ? 1 : current.Id;
                var name = id switch { 1 => "P1", 2 => "P2", 3 => "P3", 4 => "P4", 5 => "P4.5", 6 => "P5", 7 => "P6", 8 => "P7", _ => "P" + id };
                return (name, (ts - (current.Start == 0 ? pull : current.Start)) / 1000.0);
            }

            // Last known position and facing of each enemy that cast or was hit, in yalms from centre.
            var enemyAt = new Dictionary<int, (double X, double Z, double Facing)>();
            (string Name, double T) cue = ("", 0);
            var rows = new StringBuilder("phase\tt\tjob\tplayer\tability\tname\ttarget\tx\tz\tfacing\tnearest_enemy\tenemy_distance\tangle_off_facing\tcue\tcue_age\n");
            var uses = new Dictionary<(int Player, long Ability), List<(string Phase, double T, double Pull, string Cue)>>();
            var seen = new HashSet<string>();
            foreach (var line in File.ReadLines(Path.Combine(dir, "events.jsonl")))
            {
                if (!seen.Add(line)) continue;
                using var doc = JsonDocument.Parse(line);
                var e = doc.RootElement;
                var type = e.GetProperty("type").GetString()!;
                var ts = e.GetProperty("timestamp").GetInt64();
                var src = e.TryGetProperty("sourceID", out var si) ? si.GetInt32() : -1;
                var tgt = e.TryGetProperty("targetID", out var ti) ? ti.GetInt32() : -1;
                var ability = e.TryGetProperty("abilityGameID", out var ab) ? ab.GetInt64() : 0;
                if (enemies.ContainsKey(src) && Position(e, "sourceResources") is { } es) enemyAt[src] = es;
                if (enemies.ContainsKey(tgt) && Position(e, "targetResources") is { } et) enemyAt[tgt] = et;
                var (phase, t) = When(ts);
                if (type == "begincast" && enemies.ContainsKey(src) && names.TryGetValue(ability, out var cueName) && cueName.Length > 0 && cueName != "attack" && cueName != "Attack")
                    cue = (cueName, t);
                if (type != "cast" || !players.TryGetValue(src, out var job)) continue;
                var me = Position(e, "sourceResources");
                var target = tgt == src ? "self" : players.TryGetValue(tgt, out var tj) ? tj : enemies.GetValueOrDefault(tgt, tgt < 0 ? "" : tgt.ToString());
                string nearest = "", distance = "", angle = "";
                if (me is { } p && enemyAt.Count > 0)
                {
                    var (id, at) = enemyAt.MinBy(k => Math.Pow(k.Value.X - p.X, 2) + Math.Pow(k.Value.Z - p.Z, 2));
                    nearest = enemies[id];
                    distance = Math.Sqrt(Math.Pow(at.X - p.X, 2) + Math.Pow(at.Z - p.Z, 2)).ToString("0.0", Inv);
                    // Facing from +z towards +x (Position); angle between the
                    // enemy's facing and the line out to the player, 0 in front, 180 behind.
                    var toPlayer = Math.Atan2(p.X - at.X, p.Z - at.Z);
                    var off = Math.Abs(Math.IEEERemainder(toPlayer - at.Facing, 2 * Math.PI)) * 180 / Math.PI;
                    angle = off.ToString("0", Inv);
                }
                rows.Append($"{phase}\t{t.ToString("0.000", Inv)}\t{job}\t{src}\t{ability}\t{names.GetValueOrDefault(ability)}\t{target}\t" +
                    $"{(me is { } q ? $"{q.X.ToString("0.00", Inv)}\t{q.Z.ToString("0.00", Inv)}\t{q.Facing.ToString("0.00", Inv)}" : "\t\t")}\t{nearest}\t{distance}\t{angle}\t{cue.Name}\t{(cue.Name.Length > 0 ? (t - cue.T).ToString("0.0", Inv) : "")}\n");
                var key = (src, ability);
                if (!uses.TryGetValue(key, out var list)) uses[key] = list = [];
                list.Add((phase, t, (ts - pull) / 1000.0, cue.Name.Length > 0 ? $"{cue.Name}+{(t - cue.T).ToString("0.0", Inv)}" : ""));
            }
            File.WriteAllText(Path.Combine(dir, "player-actions.tsv"), rows.ToString());
            var kill = Path.GetFileName(dir.TrimEnd('/', '\\'));
            foreach (var ((player, ability), list) in uses.OrderBy(u => players[u.Key.Player]).ThenBy(u => u.Key.Ability))
            {
                var gaps = list.Zip(list.Skip(1), (a, b) => b.Pull - a.Pull).OrderBy(g => g).ToList();
                var gap = gaps.Count == 0 ? double.PositiveInfinity : gaps[gaps.Count / 2];
                if (gap < 30) continue;
                cooldowns.Append($"{kill}\t{players[player]}\t{ability}\t{names.GetValueOrDefault(ability)}\t{list.Count}\t{(double.IsInfinity(gap) ? "" : gap.ToString("0", Inv))}\t" +
                    string.Join(" | ", list.Select(u => $"{u.Phase} {u.T.ToString("0.0", Inv)} {u.Cue}")) + "\n");
            }
        }
        var outDir = Path.GetDirectoryName(Path.GetFullPath(dirs[0]).TrimEnd('/', '\\'))!;
        File.WriteAllText(Path.Combine(outDir, "cooldowns.tsv"), cooldowns.ToString());
        Console.WriteLine($"player-actions.tsv per kill and cooldowns.tsv written to {outDir}");
    }

    private static (double X, double Z, double Facing)? Position(JsonElement e, string key)
    {
        if (!e.TryGetProperty(key, out var r) || !r.TryGetProperty("x", out var x)) return null;
        // FFLogs facing is radians x100 from +x towards +y; turned here to the game's, from +z (FFLogs
        // y) towards +x, which a boss's auto-attack on the tank it faces confirms (Positionals).
        var facing = r.TryGetProperty("facing", out var f) ? Math.PI / 2 - f.GetDouble() / 100 : 0;
        return (x.GetDouble() / 100 - 100, r.GetProperty("y").GetDouble() / 100 - 100, facing);
    }
}
