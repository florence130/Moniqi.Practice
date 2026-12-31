#nullable enable
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Combat;

internal readonly record struct PartyCastTiming(bool Weaponskill, bool Ability, bool Spell, bool SamuraiCast)
{
    internal static PartyCastTiming ForEncounter(PartyCastPlan plan) =>
        plan.EncounterSync.IsLevel80() || plan.EncounterSync.IsLevel90() ? All : default;

    internal static PartyCastTiming All => new(true, true, true, true);

    private static bool Owned(NpcCombatPreset preset, PartyCastPlan plan) =>
        preset.Profile.Level == 90 && plan.SourceOwnedMana && plan.SourceOwnedCadence && plan.ActionId != 0;

    internal bool OriginalInstant(NpcCombatPreset preset, PartyCastPlan plan)
    {
        if (!Owned(preset, plan) || plan.CastSeconds != 0) return false;
        if (plan.SourceOwnedInstantWeaponskill)
            return Weaponskill && !plan.SourceOwnedAbility &&
                Natives.Data.Action(plan.ActionId) is { CastSeconds: 0, ActionCategory: 3, IsPlayerAction: true };
        return Ability && plan.SourceOwnedAbility &&
            Natives.Data.Action(plan.ActionId) is { CastSeconds: 0, ActionCategory: 4, IsPlayerAction: true };
    }

    internal bool OriginalCast(NpcCombatPreset preset, PartyCastPlan plan) =>
        Spell && Owned(preset, plan) && !plan.SourceOwnedAbility && plan.CastSeconds > 0 &&
        Natives.Data.Action(plan.ActionId) is { CastSeconds: > 0 } row &&
        (row.IsPlayerAction || plan.ActionId is 7487 or 7489) &&
        (row.ActionCategory == 2 || row.ActionCategory == 3 && preset.JobId == 34 && SamuraiCast);
}
