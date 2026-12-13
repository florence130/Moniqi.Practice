using System.Globalization;
using System.Text;
using System.Text.Json;

// `partyplan <dir> <dir> ...`: the retail party's mitigation plan per raidwide, over the kills, in
// party-plan.tsv (parent directory of the first kill). A raidwide is one enemy ability hitting six or
// more players within 1.5 seconds. Per phase and ability:
// - cast, lead: the enemy cast begun before the first hit whose bar ends within 1.5s of it (the cue a
//   plan can wait for) and the seconds from its start to the hit; median over the occurrences;
// - kinds: the mitigation kinds up on it in at least half the kills that had a job able to give
//   them (a kind is up when its status is on at least half the targets, or on the enemy);
// - factor: the median, over every non-tank hit with an unmitigated amount, of what the
//   percentage mitigation on the target and on the enemy let through (shields left out), by the
//   ability's damage type.
// Percentages are level 90's, as AnoMech's Mitigation.ByStatusId has them.
static class PartyPlan
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly HashSet<string> Tanks = ["Paladin", "Warrior", "DarkKnight", "Gunbreaker"];

    // Status id: (all, magic, physical) reduction.
    private static readonly Dictionary<long, (double All, double Magic, double Physical)> Percent = new()
    {
        [1193] = (0.10, 0, 0), [1203] = (0, 0.10, 0.05), [1195] = (0, 0.05, 0.10), [2101] = (0.10, 0, 0),
        [1839] = (0, 0.10, 0.05), [1894] = (0, 0.10, 0.05), [1175] = (0.15, 0, 0),
        [1934] = (0.10, 0, 0), [1951] = (0.10, 0, 0), [1826] = (0.10, 0, 0), [2707] = (0, 0.10, 0),
        [299] = (0.10, 0, 0), [2618] = (0.10, 0, 0), [3003] = (0.10, 0, 0), [1873] = (0.10, 0, 0),
        [849] = (0.10, 0, 0), [2711] = (0.10, 0, 0), [317] = (0, 0.05, 0), [1875] = (0, 0.05, 0),
        [2717] = (0.10, 0, 0), [2619] = (0.10, 0, 0), [2708] = (0.15, 0, 0),
    };

    // Mitigation kind: its statuses, and the jobs that give them.
    private static readonly (string Kind, long[] Statuses, string[] Jobs)[] Kinds =
    [
        ("Reprisal", [1193], ["Paladin", "Warrior", "DarkKnight", "Gunbreaker"]),
        ("Addle", [1203], ["BlackMage", "Summoner", "RedMage", "Pictomancer"]),
        ("Feint", [1195], ["Monk", "Dragoon", "Ninja", "Samurai", "Reaper", "Viper"]),
        ("TankParty", [1839, 1894, 1457, 1362, 1175], ["Paladin", "Warrior", "DarkKnight", "Gunbreaker"]),
        ("RangedParty", [1934, 1951, 1826], ["Bard", "Machinist", "Dancer"]),
        ("MagickBarrier", [2707], ["RedMage"]),
        ("HealerField", [299, 2618, 849], ["Scholar", "Sage", "Astrologian"]),
        ("HealerBig", [1873, 2711, 3003], ["WhiteMage", "Scholar", "Sage"]),
        ("Illumination", [317, 1875], ["Scholar"]),
    ];

    private sealed class Entry(string name, string type)
    {
        public string Name = name, Type = type;
        public List<(string Cast, double Lead)> Cues = [];
        public List<double> Factors = [];
        public Dictionary<string, (int Up, int Able)> KindsUp = [];
        public HashSet<string> Kills = [];
    }

    public static void Run(string[] dirs)
    {
        var entries = new Dictionary<(string Phase, long Ability), Entry>();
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
            var types = new Dictionary<long, string>();
            foreach (var a in master.GetProperty("abilities").EnumerateArray())
            {
                names[a.GetProperty("gameID").GetInt64()] = a.GetProperty("name").GetString() ?? "";
                types[a.GetProperty("gameID").GetInt64()] = a.GetProperty("type").GetString() ?? "";
            }
            var players = new Dictionary<int, string>();
            foreach (var a in master.GetProperty("actors").EnumerateArray())
                if (a.GetProperty("type").GetString() == "Player") players[a.GetProperty("id").GetInt32()] = a.TryGetProperty("subType", out var s) ? s.GetString() ?? "" : "";
            var jobs = players.Values.ToHashSet();

            (string Phase, double T) When(long ts)
            {
                var current = phaseStarts.LastOrDefault(p => p.Start <= ts);
                var id = current.Id == 0 ? 1 : current.Id;
                var name = id switch { 1 => "P1", 2 => "P2", 3 => "P3", 4 => "P4", 5 => "P4.5", 6 => "P5", 7 => "P6", 8 => "P7", _ => "P" + id };
                return (name, (ts - (current.Start == 0 ? pull : current.Start)) / 1000.0);
            }

            var auras = new HashSet<(int Target, long Status)>();
            var casts = new List<(long At, long Ability, double Duration)>();
            var groups = new List<(string Phase, long First, long Ability, List<(int Target, string Job, long? Unmitigated, List<long> On, List<long> Enemy)> Hits)>();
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
                switch (type)
                {
                    case "applybuff" or "applydebuff" or "refreshbuff" or "refreshdebuff" when players.ContainsKey(src):
                        auras.Add((tgt, ability - 1_000_000));
                        break;
                    case "removebuff" or "removedebuff":
                        auras.Remove((tgt, ability - 1_000_000));
                        break;
                    case "begincast" when !players.ContainsKey(src):
                        casts.Add((ts, ability, e.TryGetProperty("duration", out var d) ? d.GetDouble() / 1000 : 0));
                        break;
                    case "damage" when !players.ContainsKey(src) && players.ContainsKey(tgt) && !(e.TryGetProperty("tick", out var tk) && tk.GetBoolean()):
                    {
                        var phase = When(ts).Phase;
                        var g = groups.LastOrDefault(x => x.Ability == ability && x.Phase == phase && ts - x.First <= 1500);
                        if (g.Hits == null) groups.Add(g = (phase, ts, ability, []));
                        g.Hits.Add((tgt, players[tgt], e.TryGetProperty("unmitigatedAmount", out var u) ? u.GetInt64() : null,
                            auras.Where(a => a.Target == tgt).Select(a => a.Status).ToList(),
                            auras.Where(a => a.Target == src).Select(a => a.Status).ToList()));
                        break;
                    }
                }
            }
            foreach (var (phase, first, ability, hits) in groups)
            {
                var targets = hits.Select(h => h.Target).Distinct().Count();
                if (targets < 6) continue;
                if (!entries.TryGetValue((phase, ability), out var entry))
                    entries[(phase, ability)] = entry = new(names.GetValueOrDefault(ability, ""), types.GetValueOrDefault(ability, ""));
                var cue = casts.Where(c => c.At <= first && first - c.At <= 12_000 && Math.Abs(c.At + c.Duration * 1000 - first) <= 1500)
                    .OrderByDescending(c => c.At).FirstOrDefault();
                if (cue.Ability != 0) entry.Cues.Add((cue.Ability + " " + names.GetValueOrDefault(cue.Ability, ""), (first - cue.At) / 1000.0));
                var magic = entry.Type == "1024";
                foreach (var h in hits.Where(h => !Tanks.Contains(h.Job) && h.Unmitigated is > 0))
                {
                    var through = 1.0;
                    foreach (var id in h.On.Concat(h.Enemy).Distinct())
                        if (Percent.TryGetValue(id, out var p)) through *= (1 - p.All) * (1 - (magic ? p.Magic : entry.Type == "128" ? p.Physical : 0));
                    entry.Factors.Add(through);
                }
                // Once per kill: a kind counts when up on any occurrence.
                if (!entry.Kills.Add(kill)) continue;
                foreach (var (kind, statuses, givers) in Kinds)
                {
                    var able = givers.Any(jobs.Contains);
                    var up = hits.Any(h => h.Enemy.Any(statuses.Contains)) ||
                        hits.Count(h => h.On.Any(statuses.Contains)) * 2 >= hits.Count;
                    var (u0, a0) = entry.KindsUp.GetValueOrDefault(kind);
                    entry.KindsUp[kind] = (u0 + (able && up ? 1 : 0), a0 + (able ? 1 : 0));
                }
            }
        }
        var output = new StringBuilder("phase\tability\tname\ttype\tkills\tcast\tlead\tfactor\tkinds\n");
        foreach (var ((phase, ability), e) in entries.OrderBy(k => k.Key.Phase).ThenBy(k => k.Key.Ability))
        {
            var cue = e.Cues.GroupBy(c => c.Cast).OrderByDescending(g => g.Count()).FirstOrDefault();
            var leads = cue?.Select(c => c.Lead).OrderBy(l => l).ToList();
            var factors = e.Factors.OrderBy(f => f).ToList();
            var kinds = e.KindsUp.Where(k => k.Value.Able > 0 && k.Value.Up * 2 >= k.Value.Able).Select(k => k.Key);
            output.Append($"{phase}\t{ability}\t{e.Name}\t{e.Type}\t{e.Kills.Count}\t{cue?.Key ?? ""}\t{(leads is { Count: > 0 } ? leads[leads.Count / 2].ToString("0.0", Inv) : "")}\t" +
                $"{(factors.Count > 0 ? factors[factors.Count / 2].ToString("0.000", Inv) : "")}\t{string.Join(",", kinds)}\n");
        }
        var outDir = Path.GetDirectoryName(Path.GetFullPath(dirs[0]).TrimEnd('/', '\\'))!;
        File.WriteAllText(Path.Combine(outDir, "party-plan.tsv"), output.ToString());
        Console.WriteLine($"party-plan.tsv written to {outDir}");
    }
}
