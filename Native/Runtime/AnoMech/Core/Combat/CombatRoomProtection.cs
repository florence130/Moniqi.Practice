using System;
using System.Collections.Generic;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Combat;

public sealed partial class OwnedWorldCombatTransport
{
    internal Action<CombatEffectLeaseIdentity>? ForwardRoomDeathExpiry { get; set; }

    internal CombatConfirmedHealing? RoomHealing(Guid execution, CombatActorToken target) =>
        confirmedHealing.GetValueOrDefault((execution, target));

    // HP was already committed by the encounter. Feed its original before/after
    // receipt to the source job without running a second damage or healing write.
    internal bool ObserveRoomProtection(CombatActorToken target, Guid lease, Guid execution, uint sequence,
        uint before, uint after, uint maximum, uint nominal, CombatConfirmedHealing? healing)
    {
        if (ForwardRoomDeathExpiry == null || execution == Guid.Empty ||
            !deathBindings.TryGetValue(target, out var binding) || binding.Lease.LeaseId != lease ||
            binding.Rule.Mode != "living-dead" || binding.State() is not { Remaining: > 0 } state ||
            !TryRead(target, out var recipient, out _) || recipient is not { Alive: true, LocalPlayer: true }) return false;
        if (healing != null)
        {
            if (state.Phase != "walking" || healing.Target != target || healing.ExecutionId != execution ||
                healing.Effective > healing.Nominal) return false;
            CheckDeathStatus(target, binding);
            binding.Healing(healing);
            return true;
        }
        if (state.Phase != "living" || sequence == 0 || before == 0 || before > maximum ||
            nominal < before || after != 1) return false;
        CheckDeathStatus(target, binding);
        var preview = binding.Preview(before, maximum, nominal, CombatLethalProtectionApplicability.Eligible);
        if (preview.GetProperty("transition").GetString() != "walking" ||
            preview.GetProperty("healthAfter").GetUInt32() != after) return false;
        binding.Damage(new(target, state, before, maximum, nominal, after, preview.Clone()), sequence, execution);
        return true;
    }
}

public sealed partial class CombatJobModelBridge
{
    internal void ProjectRoomProtection() => SynchronizeDeathProtection();
}
