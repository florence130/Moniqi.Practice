#nullable enable
using System;
using System.Threading.Tasks;

namespace AnoMech.Core.Combat;

// Only assembly resources owned by thread-safe Lazy<T> readers may run here.
// A reader retains its own exception for the original consumer. Preparation
// never gates the countdown or touches the interpreter, client or world.
internal static class CombatRulePreparation
{
    private static readonly Lazy<Task<Exception?>> scheduled = new(() => Task.Run(Load));

    internal static Task<Exception?> Start() => scheduled.Value;

    private static Exception? Load()
    {
        try
        {
            _ = CombatDeathProtectionRule.ByStatus;
            _ = CombatPartyMitigationRules.Embedded;
            _ = CombatLayeredBarrierRules.Embedded;
            _ = CombatPercentBarrierRules.Embedded;
            _ = CombatHealerBarrierRules.LoadEmbedded();
            _ = CombatHealerBarrierRules.LoadPet();
            _ = CombatConditionalHealingRules.Embedded;
            _ = CombatAbsoluteHealingRules.Embedded;
            _ = CombatComboHealingRules.Embedded;
            _ = CombatDispelRules.Embedded;
            _ = CombatResurrectionRules.Embedded;
            _ = CombatMaxHealthRules.Embedded;
            _ = CombatGroundEffectRules.Embedded;
            _ = CombatDsrRescueRules.Embedded;
            _ = CombatPersistentPetRules.Embedded;
            _ = CombatPetCommandRules.Embedded;
            _ = CombatTimedSummonRules.Embedded;
            return null;
        }
        catch (Exception error) { return error; }
    }
}
