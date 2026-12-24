#nullable disable
using System;
using System.Globalization;

namespace Moniqi.Control.Protocol
{
    // This is the entire combat export. Neither actor IDs nor character names leave the runtime.
    [Serializable] public sealed class PracticeActPage
    {
        public const string Feature = "desktopActHits.v1";
        public const int PageSize = 96;
        public const int RetainedHits = 32768;
        public string pull;
        public int zone, first, count, lost, self = -1;
        public bool ended;
        public long damage, healed;
        public int[] jobs = Array.Empty<int>();
        public PracticeActHit[] hits = Array.Empty<PracticeActHit>();

        public PracticeActPage Copy()
        {
            var copy = (PracticeActPage)MemberwiseClone();
            copy.jobs = (int[])jobs.Clone();
            copy.hits = Array.ConvertAll(hits, h => h.Copy());
            return copy;
        }

        public static string Request(string pull, int next) =>
            Guid.TryParseExact(pull, "N", out _) && next >= 0
                ? Feature + "." + pull + "." + next.ToString(CultureInfo.InvariantCulture) : Feature;

        public static bool TryRequest(string token, out string pull, out int next)
        {
            pull = null;
            next = 0;
            if (token == Feature) return true;
            if (token == null || !token.StartsWith(Feature + ".", StringComparison.Ordinal)) return false;
            var parts = token.Substring(Feature.Length + 1).Split('.');
            if (parts.Length != 2 || !Guid.TryParseExact(parts[0], "N", out _) ||
                !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out next)) return false;
            pull = parts[0];
            return true;
        }
    }

    [Serializable] public sealed class PracticeActHit
    {
        // Party subjects are 0..7, LB is 8. Negative targets are pull-local enemy ordinals.
        public int ms, seat, target;
        public uint action, amount;
        public string skill;
        public PracticeActHit Copy() => (PracticeActHit)MemberwiseClone();
    }
}
