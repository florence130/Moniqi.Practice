#nullable enable
using System.Linq;

namespace AnoMech.Core.Combat;

internal readonly record struct CombatPrecastChoice(CombatJobModelAction? Spell,
    uint AlternateAction = 0, bool YieldToHealer = false);

internal interface ICombatPrecast
{
    CombatPrecastChoice SelectPrecast(uint job, bool allowAlternate);
}

internal static class CombatCountdown
{
    // Callers with a live proxy must verify that it belongs to the selected 100 profile.
    internal static uint Level100(uint job, int level) => level != 100 ? 0 : job switch
    {
        35 => 25856,
        25 => 154,
        42 => 34688,
        _ => SharedSpell(job)
    };

    internal static uint Level90(uint job) => job switch
    {
        35 => 25855,
        25 => 152,
        42 => 34650,
        _ => SharedSpell(job)
    };

    private static uint SharedSpell(uint job) => job switch
    {
        24 => 25859,
        28 => 25865,
        33 => 25871,
        40 => 24312,
        27 => 3579,
        _ => 0
    };

    internal static CombatPrecastChoice Select90(CombatJobModelBridge model, uint job, bool allowAlternate)
    {
        var id = Level90(job);
        if (id == 0) return default;
        CombatJobModelAction? Hardcast(uint actionId) => model.Actions(actionId)
            .FirstOrDefault(a => a.ActionId == actionId && IsDamagingSpell(a) && a.CastSeconds > 0);
        if (Hardcast(id) is { } normal) return new(normal);
        if (!allowAlternate) return default;

        // A proc or a carried combo can turn the usual opener into an instant.
        var alternative = job switch
        {
            25 when model.Resource("FIRESTARTER") > 0 =>
                Hardcast(model.Resource("ASTRAL_FIRE") > 0 ? 3577u : 3576u) ?? Hardcast(154),
            42 => model.Actions().FirstOrDefault(a => a.ActionId is >= 34651 and <= 34655 &&
                IsDamagingSpell(a) && a.CastSeconds > 0),
            _ => null
        };
        if (alternative != null) return new(alternative, alternative.ActionId);
        bool Instant(uint actionId) => model.Actions(actionId)
            .Any(a => a.ActionId == actionId && IsDamagingSpell(a) && a.CastSeconds == 0);
        var instantOnly = Instant(id) || job == 35 && model.Resource("MANA_STACKS") == 3 &&
            (Instant(7525) || Instant(7526));
        return new(null, YieldToHealer: instantOnly);
    }

    private static bool IsDamagingSpell(CombatJobModelAction action) =>
        action.Ready && action.ComboReady && action.Kind == "spell" && action.DamagePotency > 0;
}
