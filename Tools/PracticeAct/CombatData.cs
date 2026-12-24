using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Moniqi.PracticeAct
{
    // The ACT receiver and the existing standalone web page use the same field names,
    // units and seat / job mapping. Only the ACT encounter supplies hits and healing.
    internal static class CombatData
    {
        internal static readonly string[] Jobs = "PLD MNK WAR DRG BRD WHM BLM ACN SMN SCH ROG NIN MCH DRK AST SAM RDM BLU GNB DNC RPR SGE VPR PCT".Split(' ');
        internal static readonly string[] Seats = "MT ST H1 H2 D1 D2 D3 D4".Split(' ');
        internal static readonly int[] DefaultPreviewJobs = { 21, 19, 24, 28, 34, 39, 38, 27 };
        internal static readonly long[] DefaultPreviewDamages = { 935000, 910000, 685000, 660000, 1795000, 1740000, 1485000, 1620000 };
        private static string Job(int id) => id >= 19 && id <= 42 ? Jobs[id - 19] : "";

        internal sealed class MeterEntry
        {
            internal int Role, Job;
            internal bool Player;
            internal long Damage;
            internal long Healed { get; set; }
            internal long Hits { get; set; }
            internal long Heals { get; set; }
            internal string Name;
        }

        internal static Dictionary<string, object> BuildCombatData(IList<MeterEntry> sourceRows, double seconds, string title, string zoneName, bool isActive, int minimumHits = 0)
        {
            var members = new Dictionary<string, object>();
            double clampedSeconds = Math.Max(0, seconds);
            string Dps(long damage) => (clampedSeconds > 0 ? damage / clampedSeconds : 0).ToString("F2", CultureInfo.InvariantCulture);
            string DpsK(long damage) => ((long)Math.Floor(clampedSeconds > 0 ? damage / clampedSeconds / 1000d : 0)).ToString(CultureInfo.InvariantCulture);
            var rows = sourceRows.Where(r => r != null && r.Role >= 0 && r.Role <= Seats.Length).OrderByDescending(r => r.Damage).ThenBy(r => r.Role).ToArray();
            var total = rows.Sum(r => r.Damage);
            var healing = rows.Sum(r => r.Healed);
            var duration = ((int)clampedSeconds / 60).ToString("D2") + ":" + ((int)clampedSeconds % 60).ToString("D2");
            // MopiMopi2 recomputes each row from DURATION. Preserve ACT's sub-second time.
            var elapsed = clampedSeconds.ToString("0.###", CultureInfo.InvariantCulture);
            long totalHits = 0;
            foreach (var row in rows)
            {
                var seat = row.Role == Seats.Length ? "LB" : Seats[row.Role];
                var name = row.Player ? "YOU" : string.IsNullOrWhiteSpace(row.Name) ? seat : row.Name;
                while (members.ContainsKey(name) || (!row.Player && name == "YOU") || (row.Role != Seats.Length && name == "LB")) name += " · " + seat;
                var dps = Dps(row.Damage);
                var dpsInt = ((long)Math.Floor(clampedSeconds > 0 ? row.Damage / clampedSeconds : 0)).ToString(CultureInfo.InvariantCulture);
                var dpsK = DpsK(row.Damage);
                long hits = row.Hits > 0 ? row.Hits : minimumHits > 0 && row.Damage > 0 ? 1L : 0L;
                totalHits += hits;
                var hitText = hits.ToString(CultureInfo.InvariantCulture);
                var dmgK = (row.Damage / 1000L).ToString(CultureInfo.InvariantCulture);
                var dmgM = (row.Damage / 1000000L).ToString(CultureInfo.InvariantCulture);
                var pct = (total == 0 ? 0 : 100d * row.Damage / total).ToString("F0", CultureInfo.InvariantCulture) + "%";
                var acc = hits > 0 ? "100.00" : "0.00";
                var accInt = hits > 0 ? "100" : "0";
                members.Add(name, new Dictionary<string, string> {
                    ["name"] = name, ["Job"] = row.Role == Seats.Length ? "LB" : Job(row.Job), ["duration"] = duration, ["DURATION"] = elapsed,
                    ["damage"] = row.Damage.ToString(CultureInfo.InvariantCulture), ["DAMAGE-k"] = dmgK, ["DAMAGE-m"] = dmgM, ["damage%"] = pct,
                    ["encdps"] = dps, ["ENCDPS"] = dps, ["ENCDPS-k"] = dpsK, ["dps"] = dps, ["DPS"] = dpsInt, ["DPS-k"] = dpsK,
                    ["Last10DPS"] = dps, ["Last30DPS"] = dps, ["Last60DPS"] = dps, ["Last180DPS"] = dps,
                    ["ENCHPS"] = Dps(row.Healed), ["enchps"] = Dps(row.Healed), ["ENCHPS-k"] = DpsK(row.Healed), ["hps"] = Dps(row.Healed), ["HPS"] = Dps(row.Healed),
                    ["healed"] = row.Healed.ToString(CultureInfo.InvariantCulture),
                    ["healed%"] = (healing > 0 ? 100d * row.Healed / healing : 0).ToString("F0", CultureInfo.InvariantCulture) + "%",
                    ["heals"] = row.Heals.ToString(CultureInfo.InvariantCulture), ["cures"] = "0", ["critheals"] = "0", ["critheal%"] = "0%",
                    ["damageShield"] = "0", ["overHeal"] = "0", ["OverHealPct"] = "0%", ["absorbHeal"] = "0",
                    ["damagetaken"] = "0", ["healstaken"] = "0",
                    ["deaths"] = "0", ["swings"] = hitText, ["hits"] = hitText, ["misses"] = "0", ["tohit"] = acc, ["TOHIT"] = accInt,
                    ["crithits"] = "0", ["crithit%"] = "0%", ["DirectHitCount"] = "0", ["DirectHitPct"] = "0%", ["CritDirectHitCount"] = "0", ["CritDirectHitPct"] = "0%",
                    ["ParryPct"] = "0%", ["BlockPct"] = "0%", ["maxhit"] = "", ["MAXHIT"] = "0", ["maxheal"] = "", ["MAXHEAL"] = "0"
                });
            }
            if (totalHits < minimumHits) totalHits = minimumHits;
            var hitSum = totalHits.ToString(CultureInfo.InvariantCulture);
            var safeZone = string.IsNullOrWhiteSpace(zoneName) ? "Practice" : zoneName;
            var encounter = new Dictionary<string, string> {
                ["title"] = title, ["DURATION"] = elapsed, ["duration"] = duration, ["CurrentZoneName"] = safeZone,
                ["damage"] = total.ToString(CultureInfo.InvariantCulture), ["encdps"] = Dps(total), ["ENCDPS"] = Dps(total), ["ENCDPS-k"] = DpsK(total),
                ["ENCHPS"] = Dps(healing), ["enchps"] = Dps(healing), ["ENCHPS-k"] = DpsK(healing),
                ["healed"] = healing.ToString(CultureInfo.InvariantCulture), ["heals"] = rows.Sum(r => r.Heals).ToString(CultureInfo.InvariantCulture),
                ["hits"] = hitSum, ["swings"] = hitSum, ["misses"] = "0", ["crithits"] = "0", ["crithit%"] = "0%",
                ["deaths"] = "0", ["maxhit"] = "", ["MAXHIT"] = "0"
            };
            return new Dictionary<string, object> {
                ["type"] = "CombatData", ["Encounter"] = encounter, ["Combatant"] = members, ["isActive"] = isActive
            };
        }

        internal static Dictionary<string, object> ForSkin(Dictionary<string, object> meter, string preset)
        {
            if (preset != "MopiMopi2" || meter == null) return meter;

            // MopiMopi2 coerces empty text to a number before splitting the ACT action-amount tags.
            // Keep numeric fields intact when single-action peaks are unavailable.
            foreach (var member in ((Dictionary<string, object>)meter["Combatant"]).Values)
            {
                var row = (Dictionary<string, string>)member;
                if (string.IsNullOrEmpty(row["maxhit"])) row["maxhit"] = "未统计-0";
                if (string.IsNullOrEmpty(row["maxheal"])) row["maxheal"] = "未统计-0";
            }
            return meter;
        }

    }
}
