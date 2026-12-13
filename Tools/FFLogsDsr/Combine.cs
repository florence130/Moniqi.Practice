using System.Globalization;
using System.Text;

// Merges several kills' incoming.tsv and enemy-hp.tsv. Per enemy ability and phase, numbers.tsv keeps
// the median unmitigated hit over every kill (hits a shield took whole have no unmitigated amount and
// are left out, as are zero hits), the 10th and 90th percentiles, each kill's own median and the
// spread between those, so an ability whose kills disagree stands out. Damage-over-time ticks are
// kept apart from the hits. The logged unmitigated amount still has the target's defence in it, so a
// tank takes about two thirds of what the others do: tank_median and other_median keep them apart.
// tank_lost and other_lost are the median HP each lost to the hit after the party's mitigation and
// shields, over every hit of the ability with an unmitigated amount or a shield that took it whole.
static class Combine
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static void Run(string[] dirs)
    {
        var hits = new Dictionary<(string Phase, long Ability, bool Tick), Entry>();
        var hp = new Dictionary<long, (string Name, List<long> MaxHp, SortedSet<string> Phases)>();
        for (var k = 0; k < dirs.Length; k++)
        {
            foreach (var line in File.ReadLines(Path.Combine(dirs[k], "incoming.tsv")).Skip(1))
            {
                var c = line.Split('\t');
                var key = (c[0], long.Parse(c[2], Inv), c[11] == "1");
                var shielded = c[7].Length == 0 && long.Parse(c[9], Inv) > 0;
                if (shielded && hits.TryGetValue(key, out var held)) (Tanks.Contains(c[6]) ? held.TankLost : held.OtherLost).Add(0);
                if (c[7].Length == 0 || !long.TryParse(c[7], out var unmitigated) || unmitigated <= 0) continue;
                if (!hits.TryGetValue(key, out var entry)) hits[key] = entry = new(c[3], c[4], dirs.Length);
                (Tanks.Contains(c[6]) ? entry.TankLost : entry.OtherLost).Add(long.Parse(c[8], Inv));
                entry.Sources.Add(c[5]);
                entry.PerKill[k].Add(unmitigated);
                (Tanks.Contains(c[6]) ? entry.Tank : entry.Other).Add(unmitigated);
            }
            foreach (var line in File.ReadLines(Path.Combine(dirs[k], "enemy-hp.tsv")).Skip(1))
            {
                var c = line.Split('\t');
                var id = long.Parse(c[0], Inv);
                if (!hp.TryGetValue(id, out var e)) hp[id] = e = (c[1], [], []);
                e.MaxHp.Add(long.Parse(c[2], Inv));
                foreach (var p in c[3].Split(',')) e.Phases.Add(p);
            }
        }
        string[] order = ["P1", "P2", "P3", "P4", "P4.5", "P5", "P6", "P7"];
        var sb = new StringBuilder("phase\tability\tname\ttype\ttick\tsources\thits_per_kill\tmedian\tp10\tp90\tkill_medians\tkill_spread\ttank_median\tother_median\ttank_lost\tother_lost\n");
        foreach (var ((phase, ability, tick), e) in hits.OrderBy(h => Array.IndexOf(order, h.Key.Phase)).ThenBy(h => h.Key.Ability).ThenBy(h => h.Key.Tick))
        {
            var all = e.PerKill.SelectMany(h => h).Order().ToList();
            var medians = e.PerKill.Where(h => h.Count > 0).Select(h => Median(h.Order().ToList())).ToList();
            var spread = medians.Count > 1 ? medians.Max() / (double)medians.Min() - 1 : 0;
            sb.Append($"{phase}\t{ability}\t{e.Name}\t{e.Type}\t{(tick ? 1 : 0)}\t{string.Join(",", e.Sources.Order())}\t" +
                $"{string.Join(",", e.PerKill.Select(h => h.Count))}\t{Median(all)}\t{Percentile(all, .1)}\t{Percentile(all, .9)}\t" +
                $"{string.Join(",", medians)}\t{spread.ToString("0.000", Inv)}\t{Median(e.Tank.Order().ToList())}\t{Median(e.Other.Order().ToList())}\t{Median(e.TankLost.Order().ToList())}\t{Median(e.OtherLost.Order().ToList())}\n");
        }
        var root = Path.GetDirectoryName(Path.GetFullPath(dirs[0]).TrimEnd(Path.DirectorySeparatorChar))!;
        File.WriteAllText(Path.Combine(root, "numbers.tsv"), sb.ToString());
        File.WriteAllText(Path.Combine(root, "enemy-hp.tsv"), "game_id\tname\tmax_hp_per_kill\tphases\n" + string.Concat(hp.OrderBy(p => p.Key)
            .Select(p => $"{p.Key}\t{p.Value.Name}\t{string.Join(",", p.Value.MaxHp)}\t{string.Join(",", p.Value.Phases)}\n")));
        Console.WriteLine($"{root}: numbers.tsv ({hits.Count} rows), enemy-hp.tsv ({hp.Count} models)");
    }

    private static readonly HashSet<string> Tanks = ["Paladin", "Warrior", "DarkKnight", "Gunbreaker"];

    private static long Median(List<long> sorted) => sorted.Count == 0 ? 0 : sorted[sorted.Count / 2];
    private static long Percentile(List<long> sorted, double p) => sorted.Count == 0 ? 0 : sorted[(int)Math.Floor(p * (sorted.Count - 1))];

    private sealed class Entry(string name, string type, int kills)
    {
        public string Name { get; } = name;
        public string Type { get; } = type;
        public HashSet<string> Sources { get; } = [];
        public List<long>[] PerKill { get; } = Enumerable.Range(0, kills).Select(_ => new List<long>()).ToArray();
        public List<long> Tank { get; } = [];
        public List<long> Other { get; } = [];
        public List<long> TankLost { get; } = [];
        public List<long> OtherLost { get; } = [];
    }
}
