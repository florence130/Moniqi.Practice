namespace AnoMech.Core.Combat.ActionCombat;

// Adventure prices a whole release on the local i735 scale. A counter never
// raises each arrow or each conditional hit to a flat finisher potency.
internal static class AdventureBalance
{
    internal const int CounterPercent = 35, EdgePercent = 4, SecondaryPercent = 70;

    internal static int Potency(uint action, int normal, bool counter)
    {
        int value = action switch
        {
            29491 => 285, 29492 => 260, 29495 => 285, 29499 => 360,
            29489 => 360, 41450 => 335, 29490 => 310,
            29097 => 315, 41437 => 420,
            29393 => 300, 29394 => 345, 41464 => 225,
            43248 => 220, 43251 => 365,
            ActionLoadout.Kick => 245,
            _ => normal
        };
        return counter ? value * (100 + CounterPercent) / 100 : value;
    }

    // Keep the job's own distance, HP curve and thresholds. Scale just the bonus.
    internal static float Condition(uint action, float normal) => action switch
    {
        29492 => 1 + .55f * (normal - 1),
        29495 or 41434 or 41435 or 41436 or 41438 => 1 + .60f * (normal - 1),
        29499 or 29097 => 1 + .45f * (normal - 1),
        43248 => 1 + .375f * (normal - 1),
        _ => normal
    };
}
