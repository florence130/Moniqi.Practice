using System.Globalization;
using System.Text;
using System.Text.Json;

// `mitigation <dir> <dir> ...`: what each kill's party had up on every raidwide, from the logged
// aura events. A raidwide is one enemy ability hitting six or more players within 1.5 seconds. Per
// raidwide, mitigation.tsv (in the parent directory of the first kill) keeps the enemy's debuffs a
// player put on it and the player-given buffs on at least half the targets, with how many targets
// had each, and the median unmitigated hit and HP lost of the non-tanks. Statuses are named as the
// log's master data names them; the status id is the ability id minus 1,000,000.
static class Mitigation
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly HashSet<string> Tanks = ["Paladin", "Warrior", "DarkKnight", "Gunbreaker"];

    private sealed class Hit
    {
        public double T;
        public int Target;
        public string Job = "";
        public long? Unmitigated;
        public long Amount;
        public List<long> Buffs = [];
        public List<long> SourceDebuffs = [];
    }

    public static void Run(string[] dirs)
    {
        var output = new StringBuilder("kill\tphase\tt\tability\tname\ttype\ttargets\tother_unmitigated\tother_lost\tenemy_debuffs\tparty_buffs\n");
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
            var types = new Dictionary<long, string>();
            foreach (var a in master.GetProperty("abilities").EnumerateArray())
            {
                names[a.GetProperty("gameID").GetInt64()] = a.GetProperty("name").GetString() ?? "";
                types[a.GetProperty("gameID").GetInt64()] = a.GetProperty("type").GetString() ?? "";
            }
            var players = new Dictionary<int, string>();
            foreach (var a in master.GetProperty("actors").EnumerateArray())
                if (a.GetProperty("type").GetString() == "Player") players[a.GetProperty("id").GetInt32()] = a.TryGetProperty("subType", out var s) ? s.GetString() ?? "" : "";

            (string Phase, double T) When(long ts)
            {
                var current = phaseStarts.LastOrDefault(p => p.Start <= ts);
                var id = current.Id == 0 ? 1 : current.Id;
                var name = id switch { 1 => "P1", 2 => "P2", 3 => "P3", 4 => "P4", 5 => "P4.5", 6 => "P5", 7 => "P6", 8 => "P7", _ => "P" + id };
                return (name, (ts - (current.Start == 0 ? pull : current.Start)) / 1000.0);
            }

            // Player-given auras up now: (target, status ability id) -> giver.
            var auras = new Dictionary<(int Target, long Status), int>();
            var groups = new List<(string Phase, double T, long Ability, List<Hit> Hits)>();
            var seen = new HashSet<string>();
            foreach (var line in File.ReadLines(Path.Combine(dir, "events.jsonl")))
            {
                if (!seen.Add(line)) continue;
                using var doc = JsonDocument.Parse(line);
                var e = doc.RootElement;
                var type = e.GetProperty("type").GetString()!;
                var src = e.TryGetProperty("sourceID", out var si) ? si.GetInt32() : -1;
                var tgt = e.TryGetProperty("targetID", out var ti) ? ti.GetInt32() : -1;
                var ability = e.TryGetProperty("abilityGameID", out var ab) ? ab.GetInt64() : 0;
                switch (type)
                {
                    case "applybuff" or "applydebuff" or "refreshbuff" or "refreshdebuff" when players.ContainsKey(src):
                        auras[(tgt, ability)] = src;
                        break;
                    case "removebuff" or "removedebuff":
                        auras.Remove((tgt, ability));
                        break;
                    case "damage" when !players.ContainsKey(src) && players.ContainsKey(tgt) && !(e.TryGetProperty("tick", out var tk) && tk.GetBoolean()):
                    {
                        var (phase, t) = When(e.GetProperty("timestamp").GetInt64());
                        var group = groups.LastOrDefault(g => g.Ability == ability && g.Phase == phase && t - g.T <= 1.5);
                        if (group.Hits == null) groups.Add(group = (phase, t, ability, []));
                        group.Hits.Add(new Hit
                        {
                            T = t, Target = tgt, Job = players[tgt],
                            Unmitigated = e.TryGetProperty("unmitigatedAmount", out var u) ? u.GetInt64() : null,
                            Amount = e.TryGetProperty("amount", out var am) ? am.GetInt64() : 0,
                            Buffs = auras.Where(a => a.Key.Target == tgt).Select(a => a.Key.Status).ToList(),
                            SourceDebuffs = auras.Where(a => a.Key.Target == src).Select(a => a.Key.Status).ToList(),
                        });
                        break;
                    }
                }
            }
            foreach (var (phase, t, ability, hits) in groups)
            {
                var targets = hits.Select(h => h.Target).Distinct().Count();
                if (targets < 6) continue;
                var others = hits.Where(h => !Tanks.Contains(h.Job) && h.Unmitigated is > 0).ToList();
                var debuffs = hits.SelectMany(h => h.SourceDebuffs).Distinct().Select(id => names.GetValueOrDefault(id, id.ToString()));
                var buffs = hits.SelectMany(h => h.Buffs.Distinct()).GroupBy(id => id).Where(g => g.Count() * 2 >= targets)
                    .OrderByDescending(g => g.Count()).Select(g => $"{names.GetValueOrDefault(g.Key, g.Key.ToString())}:{g.Count()}");
                output.Append($"{Path.GetFileName(dir.TrimEnd('/', '\\'))}\t{phase}\t{t.ToString("0.0", Inv)}\t{ability}\t{names.GetValueOrDefault(ability)}\t{types.GetValueOrDefault(ability)}\t{targets}\t" +
                    $"{Median(others.Select(h => h.Unmitigated!.Value))}\t{Median(others.Select(h => h.Amount))}\t{string.Join(";", debuffs)}\t{string.Join(";", buffs)}\n");
            }
        }
        var outDir = Path.GetDirectoryName(Path.GetFullPath(dirs[0]).TrimEnd('/', '\\'))!;
        File.WriteAllText(Path.Combine(outDir, "mitigation.tsv"), output.ToString());
        Console.WriteLine($"mitigation.tsv written to {outDir}");
    }

    private static string Median(IEnumerable<long> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        return sorted.Count == 0 ? "" : sorted[sorted.Count / 2].ToString(Inv);
    }
}
