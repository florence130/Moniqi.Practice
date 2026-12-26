#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Moniqi.Control.Protocol
{
    internal sealed class FormationRecommendation
    {
        private static readonly FormationRecommendation Eden = new FormationRecommendation(
            5,
            32, 19, 24, 28, 30, 22, 31, 25);
        private static readonly FormationRecommendation Dragonsong = new FormationRecommendation(
            4,
            21, 19, 24, 28, 22, 34, 23, 25);
        private static readonly FormationRecommendation Omega = new FormationRecommendation(
            -1,
            21, 19, 24, 28, 22, 34, 23, 25);
        private static readonly FormationRecommendation Alexander = new FormationRecommendation(
            -1,
            21, 19, 24, 28, 22, 34, 23, 25);

        internal static FormationRecommendation? ForDuty(string duty) =>
            (duty == "fru" || duty == "umad") ? Eden : duty == "dragonsong" ? Dragonsong : duty == "top" ? Omega : duty == "tea" ? Alexander : null;

        internal string Label => "推荐";
        private readonly int playerSeat;
        private readonly int[] jobs;

        private FormationRecommendation(int playerSeat, params int[] jobs)
        {
            this.playerSeat = playerSeat;
            this.jobs = jobs;
        }

        internal string Describe(Func<int, string> jobName) => string.Join(" / ", jobs.Select(jobName)) +
            (playerSeat < 0 ? "\n" + (this == Alexander ? "绝亚" : "绝欧") + "练习参考阵容，保留当前主控职业和席位。" :
                "\n实测主控为" + jobName(jobs[playerSeat]) + "（D" + (playerSeat - 3) + "）。");

        internal bool TryFill(PracticePartySeat[] seats, out int[] result, out bool exact)
        {
            exact = false;
            result = new int[jobs.Length];
            if (seats == null || seats.Length != jobs.Length || seats.Any(s => s?.choices == null || s.choices.Length == 0)
                || seats.Count(s => s.player) != 1) return false;

            var used = new HashSet<int>();
            for (int i = 0; i < seats.Length; i++)
            {
                var seat = seats[i];
                if (!seat.player && seat.choices.Length > 1) continue;
                if (!seat.choices.Contains(seat.job) || !used.Add(seat.job)) return false;
                result[i] = seat.job;
            }

            // Keep matching seats before assigning jobs displaced by a player or role swap.
            for (int i = 0; i < seats.Length; i++)
                if (result[i] == 0 && seats[i].choices.Contains(jobs[i]) && used.Add(jobs[i]))
                    result[i] = jobs[i];
            for (int i = 0; i < seats.Length; i++)
            {
                if (result[i] != 0) continue;
                var allowed = seats[i].choices;
                var job = jobs.Concat(allowed).FirstOrDefault(j => allowed.Contains(j) && !used.Contains(j));
                if (job == 0) return false;
                used.Add(job);
                result[i] = job;
            }
            exact = (playerSeat < 0 || seats[playerSeat].player) && jobs.SequenceEqual(result);
            return true;
        }
    }
}
