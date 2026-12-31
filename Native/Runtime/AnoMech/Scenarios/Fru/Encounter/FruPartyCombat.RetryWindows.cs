using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using Input = AnoMech.Scenarios.Fru.Encounter.FruPartyProfile.Input;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed partial class FruPartyCombat
{
    // Specific late-phase assignments take priority over the general 5.5s burst window.
    internal static int AssignedRetryMs(EdenPhase? phase, PartyRole rotation, uint action, int fallback) => (phase, rotation, action) switch
    {
        (EdenPhase.Usurper, PartyRole.MeleeDpsA, 36960) => 12000,
        (EdenPhase.Usurper, PartyRole.MeleeDpsA, 16489 or 36961) => 5500,
        (EdenPhase.Usurper, PartyRole.MeleeDpsB, 36969 or 24399 or 24390) => 5500,
        (EdenPhase.Usurper, PartyRole.CasterDps, 25858 or 25856) => 5500,
        (EdenPhase.Usurper, PartyRole.PhysRangedDps, 15990 or 16007 or 16009) => 5500,
        (EdenPhase.Oracle or EdenPhase.Both, PartyRole.MeleeDpsB, 24394) => 15000,
        (EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora, PartyRole.MeleeDpsB, 24385) => 13000,
        (EdenPhase.Usurper or EdenPhase.Both or EdenPhase.Pandora, PartyRole.MeleeDpsB, 24398 or 24385 or 24394 or 24393) => 5500,
        (EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora, PartyRole.PhysRangedDps, >= 15999 and <= 16002 or 16192 or 16196) => 5500,
        (EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora, PartyRole.MainTank, 36932) => 5500,
        _ => fallback
    };

    private int RetryWindow(Input input, float elapsedMs, IReadOnlyList<SimEnemy> openTargets)
    {
        var rotation = Rotation(input.Seat);
        // A recorded potion weave can fall inside a fresh-entry hardcast. Keep it through
        // that cast and the next GCD, while leaving other available actions free to run.
        var maxDelayMs = input.MedicineItem == 0 ? SupportRetryMs(phase, input) : 7500;
        // Frost locks the party for 16 seconds. The recorded early doses can be taken after thaw.
        if (phase == EdenPhase.Ice && input.TimeMs < 3000 && (input.MedicineItem != 0 || FreshUsurperPractice && input.Action == 16534)) maxDelayMs = 20000;
        // Ice doses can move to thaw. Preserve the following P4 dose through its real recast.
        if (phase == EdenPhase.Both && input.MedicineItem != 0) maxDelayMs = 23000;
        // A delayed burst GCD can push the first sign past the ordinary retry window.
        // Keep the signs and their finisher in order; each still requires its own recast.
        if (rotation == PartyRole.MeleeDpsA && IsNinjutsuInput(input.Action)) maxDelayMs = 4500;
        if (phase is EdenPhase.Usurper or EdenPhase.Oracle && !preparing && hasNinjaRotation && rotation == PartyRole.MeleeDpsA)
            maxDelayMs = NinjaPlans.BunshinRetry(input.Action, maxDelayMs);
        maxDelayMs = AssignedRetryMs(phase, rotation, input.Action, maxDelayMs);
        // Meisui can leave Ninki at cap or one Raiju away while the last
        // Raiton and Tenri Jindo occupy the recorded weave.
        if (phase == EdenPhase.Usurper && input.Action == 7402 &&
            world.Party.Get(input.Seat) is { } spender && models.TryGetValue(spender, out var gauge) &&
            gauge.JobRotationProfile == CombatNinja90Rotation.Level100 && gauge.Resource("NINKI") >= 95)
            maxDelayMs = 5500;
        // A delayed Gibbet can occupy Harvest Moon's entire GCD. Give the stored
        // Soulsow one more slot on the two originals without displacing an earned strike.
        if (phase == EdenPhase.Both && input.Action == 24388 && elapsedMs - input.TimeMs > maxDelayMs &&
            openTargets.Count(CombatAttackTarget.Available) == 2 && world.Party.Get(input.Seat) is { } ownerOfMoon &&
            models.TryGetValue(ownerOfMoon, out var moon) && moon.JobRotationProfile == CombatReaperActionPolicy.Level100 &&
            moon.Resource("SOULSOW") > 0 && moon.Resource("ENSHROUDED") == 0 && CombatReaperActionPolicy.EarnedStrike(moon) == 0)
            maxDelayMs = 5000;
        // Keep the five-second Soulsow cast eligible during downtime. Retire it when attacks resume.
        if (input.Action == 24387 && (encounter.DamageTargets.Count == 0 || encounter is IFruCombatTimeline { PreparingJoint: true }))
            maxDelayMs = int.MaxValue;
        // The previous kill determines how much real recast carries into the next burst.
        // Stop retrying when this target window ends, even for self-targeted buffs.
        if (phase == EdenPhase.Usurper && !FreshUsurperPractice && input.TimeMs is >= 80000 and <= 100000 &&
            IsTwoMinuteBurst(input.Action) && openTargets.Any(CombatAttackTarget.Available))
            maxDelayMs = 15000;
        if (phase == EdenPhase.Pandora && encounter is IFruCombatTimeline { StartingPhase: not EdenPhase.Pandora } &&
            IsTwoMinuteBurst(input.Action)) maxDelayMs = 32000;
        // Fresh Pandora needs Dokumori's forty Ninki before its first Bunshin. Keep
        // later Bunshins long enough for the actual ninety-second recast to return.
        if (phase == EdenPhase.Pandora && rotation == PartyRole.MeleeDpsA && input.Action is 16493 or 36960)
            maxDelayMs = 14000;
        if (phase is EdenPhase.Usurper or EdenPhase.Pandora && CombatNinja90Rotation.BurstRetryMs(input.Action) is > 0 and var retryMs &&
            openTargets.Any(target => target.BNpcBaseId == input.Target && CombatAttackTarget.Available(target)) &&
            world.Party.Get(input.Seat) is { } ninja && models.TryGetValue(ninja, out var nin) && nin.JobRotationProfile == CombatNinja90Rotation.Level100)
            maxDelayMs = Math.Max(maxDelayMs, retryMs);
        // A short drift can put the recorded Fleche just before its own recast.
        // Keep the request for the next weave so an entire 25s use is not lost.
        if (phase == EdenPhase.Pandora && rotation == PartyRole.CasterDps && input.Action == 7517) maxDelayMs = 6500;
        if (IsRoleDebuff(input) && world.Party.Get(input.Seat) is { } mitigator && UsesAlternateRotation(mitigator))
            maxDelayMs = Math.Max(maxDelayMs, AlternateDebuffRetryMs);
        if (input.Action == 7521 && world.Party.Get(input.Seat) is { } caster &&
            models.TryGetValue(caster, out var redMage) && redMage.JobRotationProfile == CombatRedMageActionPolicy.Level100)
            maxDelayMs = CombatRedMageActionPolicy.ManaficationReservationMs;
        if (phase == EdenPhase.Pandora && rotation == PartyRole.ShieldHealer && input.Action == 188) maxDelayMs = 4500;
        if (phase == EdenPhase.Usurper && input.TimeMs is >= 38000 and <= 50000 && input.Action is 185 or 3585 or 37010)
            maxDelayMs = Math.Max(maxDelayMs, 6500);
        // A fast P1 can carry Temperance, its follow-up and Divine Veil into the
        // split. Keep each request through the third pulse, subject to its real recast.
        if (phase == EdenPhase.Usurper && input.TimeMs is >= 41000 and <= 49000 && input.Action is 16536 or 37011 or 3540)
            maxDelayMs = 55000 - input.TimeMs;
        if (phase == EdenPhase.Ice && FreshUsurperPractice && input.Action == 3571) maxDelayMs = 6500;
        if (phase == EdenPhase.Pandora && rotation == PartyRole.OffTank && input.Action is 16459 or 36922) maxDelayMs = 6000;
        if (phase == EdenPhase.Pandora && input.Action == 16532 && input.TimeMs < 1000) maxDelayMs = 6500;
        return maxDelayMs;
    }
}
