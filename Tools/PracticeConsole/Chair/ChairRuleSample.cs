using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Moniqi.Control.Protocol;

namespace Moniqi.Desktop
{
    // Exercise the selected export with an isolated eight-seat sample. No simulated
    // log, player data or encounter state is sent to ACT or the live chair worker.
    internal static class ChairRuleSample
    {
        internal static ChairEngine.Frame Evaluate(ChairProfile profile, IDictionary<string, string> options)
        {
            var now = DateTimeOffset.Now;
            var stamp = now.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture);
            bool dragon = profile.Group == "U6a";
            var lines = new List<string> { $"20|{stamp}|4000FE01|Boss|{(dragon ? "63C8" : "9D14")}|Skill|4000FE01|Boss|3|100|100|0|0|" };
            if (!dragon)
            {
                lines.Add($"263|{stamp}|4000FE01|9D14|100|100|0|0|");
                int[] chain = { 1, 2, 3, 6, 5, 4, 1 };
                for (int i = 1; i < chain.Length; i++)
                    lines.Add($"35|{stamp}|1000001{chain[i-1]}|Seat|1000001{chain[i]}|Seat|||006E|");
            }
            int[] jobs = { 21, 19, 24, 28, 22, 20, 23, 25 };
            var sample = new RuntimeSnapshot
            {
                state = "running", elapsed = dragon ? 1 : 7, playerRoleOverride = 2, dutyId = dragon ? "dragonsong" : "fru",
                actors = jobs.Select((job, i) => new ActorSnapshot { role = i, kind = i == 2 ? "player" : "bot",
                    classJob = job, id = "actor:1000001" + i, alive = true, hp = 1000, maxHp = 1000,
                    x = (float)(10 * Math.Sin(i * Math.PI / 4)), z = (float)(10 * Math.Cos(i * Math.PI / 4)) }).ToArray(),
                raidboss = new RaidbossEvents { run = "preview", scene = 1, zone = dragon ? 968u : 1238u, last = lines.Count, lines = lines.ToArray() }
            };
            var engine = new ChairEngine(profile, 2, options);
            engine.Observe(sample, now);
            var frame = engine.Capture();
            frame.Phase = (dragon ? "龙诗" : "伊甸") + " · H1 测试";
            return frame;
        }
    }
}
