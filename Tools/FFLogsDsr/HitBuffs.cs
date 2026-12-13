using System.Text.Json;

// `hitbuffs <ability name> <dir> ...`: every hit of one enemy ability on a player, with the
// player-given buffs on the target and the debuffs on the enemy at that moment, the unmitigated
// amount, the HP lost and what shields absorbed. For checking a hit against the mitigation the
// retail player had up.
static class HitBuffs
{
    public static void Run(string ability, string[] dirs)
    {
        foreach (var dir in dirs)
        {
            using var masterDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "masterdata.json")));
            var master = masterDoc.RootElement.GetProperty("data").GetProperty("reportData").GetProperty("report").GetProperty("masterData");
            var names = new Dictionary<long, string>();
            foreach (var a in master.GetProperty("abilities").EnumerateArray()) names[a.GetProperty("gameID").GetInt64()] = a.GetProperty("name").GetString() ?? "";
            var players = new Dictionary<int, string>();
            foreach (var a in master.GetProperty("actors").EnumerateArray())
                if (a.GetProperty("type").GetString() == "Player") players[a.GetProperty("id").GetInt32()] = a.TryGetProperty("subType", out var s) ? s.GetString() ?? "" : "";
            var auras = new Dictionary<(int, long), int>();
            var seen = new HashSet<string>();
            foreach (var line in File.ReadLines(Path.Combine(dir, "events.jsonl")))
            {
                if (!seen.Add(line)) continue;
                using var doc = JsonDocument.Parse(line);
                var e = doc.RootElement;
                var type = e.GetProperty("type").GetString()!;
                var src = e.TryGetProperty("sourceID", out var si) ? si.GetInt32() : -1;
                var tgt = e.TryGetProperty("targetID", out var ti) ? ti.GetInt32() : -1;
                var id = e.TryGetProperty("abilityGameID", out var ab) ? ab.GetInt64() : 0;
                if (type is "applybuff" or "applydebuff" or "refreshbuff" or "refreshdebuff" && players.ContainsKey(src)) auras[(tgt, id)] = src;
                else if (type is "removebuff" or "removedebuff") auras.Remove((tgt, id));
                else if (type == "damage" && players.ContainsKey(tgt) && !players.ContainsKey(src) && names.GetValueOrDefault(id) == ability)
                {
                    string Names(int who) => string.Join(",", auras.Where(a => a.Key.Item1 == who).Select(a => names.GetValueOrDefault(a.Key.Item2, a.Key.Item2.ToString())));
                    Console.WriteLine($"{Path.GetFileName(dir.TrimEnd('/'))[..4]}\t{e.GetProperty("timestamp").GetInt64()}\t{players[tgt]}\tunmit={(e.TryGetProperty("unmitigatedAmount", out var u) ? u.GetInt64() : -1)}\tlost={(e.TryGetProperty("amount", out var am) ? am.GetInt64() : 0)}\tabsorbed={(e.TryGetProperty("absorbed", out var abs) ? abs.GetInt64() : 0)}\ton={Names(tgt)}\tboss={Names(src)}");
                }
            }
        }
    }
}
