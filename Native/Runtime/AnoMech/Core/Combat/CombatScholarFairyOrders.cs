#nullable enable
using System;
using System.Numerics;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

// Installed CN PetAction rows. A command addresses the exact summon shown
// when the user clicked, even if the pet is replaced before the next frame.
internal enum FairyOrder : uint { Withdraw = 1, Follow, Place, Stay, Guard, Wait }
internal sealed record FairyControls(CombatActorToken Pet, FairyOrder Movement, bool Waiting, int Gauge);

public sealed partial class CombatJobModelBridge
{
    private bool ScholarPetReady(string key, uint helper, ref uint? checkedRow)
    {
        if (job != "SCH" || transport is not OwnedWorldCombatTransport owner ||
            !owner.JobSync.IsSynchronized()) return true;
        if (key is not ("SUMMON_SERAPH" or "DISSIPATION" or "SERAPHISM") && helper == 0 &&
            CombatPetCommandRules.Embedded.Find(job, key, profile.Level) == null) return true;
        checkedRow ??= ConfirmedCommandSummon(false)?.Rule.PetRow ?? 0;
        var row = checkedRow.Value;
        // The source models Dissipation and Seraph's timers independently
        // of the manually withdrawn persistent summon.
        if (key is "SUMMON_SERAPH" or "DISSIPATION")
            return row == 6;
        if (key == "SERAPHISM") return row != 0;
        foreach (var rule in CombatPetCommandRules.Embedded.Rules)
            if (rule.Job == job && rule.InputKey == key && rule.PetRow == row && rule.MinimumLevel <= profile.Level)
                return true;
        return false;
    }

    // Reject an impossible command before the native hotbar starts its recast.
    // Other locks, queueing, MP and individual cooldowns still belong to the client.
    internal bool MissingFairyFor(uint button)
    {
        if (!localPlayer || job != "SCH" || !ManualTargeting || disposed || Faulted ||
            transport is not OwnedWorldCombatTransport owner || !owner.JobSync.IsSynchronized()) return false;
        var rule = CombatPetCommandRules.Embedded.FindAction(job, button, profile.Level);
        if (rule == null && button is not (16545 or 3587 or SeraphismAction)) return false;
        uint? row = null;
        var key = rule?.InputKey ?? (button == 16545 ? "SUMMON_SERAPH" : button == 3587 ? "DISSIPATION" : "SERAPHISM");
        return !ScholarPetReady(key, rule?.EffectActionId ?? 0, ref row);
    }

    internal FairyControls? FairyBar => !disposed && !Faulted && localPlayer && ManualTargeting && job == "SCH" &&
        transport is OwnedWorldCombatTransport owner ? owner.FairyBarFor(source, summonLifetime, (int)Resource("FAERIE_GAUGE")) : null;

    internal bool OrderFairy(CombatActorToken pet, FairyOrder order, Vector3? worldPoint)
    {
        if (FairyBar?.Pet != pet || transport is not OwnedWorldCombatTransport owner ||
            !owner.CommandFairy(source, pet, order, worldPoint)) return false;
        if (order != FairyOrder.Withdraw) return true;
        // Seraph temporarily suppresses Eos. A withdrawal must retire the
        // underlying Eos grant too, until a new Summon Eos is confirmed.
        foreach (var row in snapshot.GetProperty("resources").EnumerateArray())
            if (row.GetProperty("key").ValueEquals("MONIQI_PERSISTENT_EOS") &&
                row.TryGetProperty("grant", out var grant) && grant.ValueKind == System.Text.Json.JsonValueKind.Object &&
                grant.GetProperty("sequence").GetString() is { } origin)
                retiredPersistentOrigins.Add(origin);
        RetireSourceSummons();
        return true;
    }
}

public sealed partial class OwnedWorldCombatTransport
{
    private SummonSlot? ReadyFairySlot(CombatActorToken owner, Guid lifetime) =>
        Ready && summonedPawns.TryGetValue(owner, out var slot) && slot.Key.ModelLifetime == lifetime &&
        slot.State == "ready" && slot.Movement != null && slot.Token != null &&
        slot.Pawn is { IsActive: true, Dead: false } ? slot : null;

    internal uint ReadyScholarPet(CombatActorToken owner, Guid lifetime) =>
        ReadyFairySlot(owner, lifetime) is { } slot && TryGetScholarFairy(owner, out _, out _)
            ? slot.Source.Rule.PetRow : 0;

    internal FairyControls? FairyBarFor(CombatActorToken owner, Guid lifetime, int gauge)
    {
        if (ReadyFairySlot(owner, lifetime) is not { Token: { } pet, Movement: { } movement } slot ||
            world.Party.Player is not { Dead: false } player ||
            player.EntityId != owner.EntityId || player.GameObjectId.Id != owner.GameObjectId ||
            !TryGetScholarFairy(owner, out _, out _)) return null;
        return new(pet, movement, slot.WaitingForOrders, gauge);
    }

    internal bool FairyWaiting(CombatActorToken owner) =>
        summonedPawns.TryGetValue(owner, out var slot) && slot.WaitingForOrders;

    internal bool CommandFairy(CombatActorToken owner, CombatActorToken pet, FairyOrder order, Vector3? worldPoint)
    {
        if (!TryGetScholarFairy(owner, out var pawn, out _) || pawn == null ||
            !summonedPawns.TryGetValue(owner, out var slot) || slot.Token != pet ||
            Get(owner).Actor is not SimPlayer player || player.ActionsLocked || !ReferenceEquals(world.Party.Player, player))
            return false;
        if (order is FairyOrder.Place or FairyOrder.Follow && (pawn.MovementLocked || !pawn.IsAlive())) return false;
        switch (order)
        {
            case FairyOrder.Withdraw: return true;
            case FairyOrder.Follow:
                pawn.Follow(player);
                break;
            case FairyOrder.Stay:
                pawn.Follow(null);
                break;
            case FairyOrder.Place:
                if (worldPoint is not { } point || !float.IsFinite(point.X) || !float.IsFinite(point.Y) ||
                    !float.IsFinite(point.Z)) return false;
                pawn.Follow(null);
                pawn.MovePreciselyTo(world.Coordinates.ToLocal(point));
                break;
            case FairyOrder.Guard:
            case FairyOrder.Wait:
                slot.WaitingForOrders = order == FairyOrder.Wait;
                return true;
            default: return false;
        }
        slot.Movement = order;
        return true;
    }
}
