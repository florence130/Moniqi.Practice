#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.Native.Implementations.Pointers;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace AnoMech.Core.Native.Implementations;

internal static unsafe class SourceJobGaugeMirror
{
    // One interpretation of the local job model for training and party combat.
    // Registered pets and pending demi-summons must not expose Return prematurely.
    internal static (byte? ReturnPet, bool HasOwnedSummon) SummonerState(
        CombatJobModelBridge model, uint jobId, bool ownsSummons)
    {
        if (jobId != 27 || !ownsSummons) return (null, false);
        var owned = model.Summons is [{ State: "pending" or "ready" }];
        if (!owned && model.Summons is not [{ State: "registered" }] &&
            !(Natives.BattleCharas is ICombatPetCommandContext pets &&
              pets.ReadPetCommandContext(model.SourceActor.EntityId).LocalSummonerBuddyListed == true))
            return (null, false);
        return (model.Summons is [{ State: "ready", Pawn: not null, PetRow: 10 or 14 or 30 or 31 or 32 or 46 }]
            ? (byte)23 : (byte)0, owned);
    }

    private readonly record struct MirroredBuddyPetLease(
        uint OwnerEntityId,
        uint OriginalEntityId,
        uint OriginalCurrentHealth,
        uint OriginalMaxHealth,
        byte OriginalDataId,
        byte OriginalSynced,
        byte OriginalOrder,
        byte OriginalStance,
        bool AdoptedArenaPet,
        uint CommandEntity = 0,
        byte CommandRow = 0);

    private static MirroredBuddyPetLease? mirroredBuddyPet;

    internal static bool IsSummonerPetModel(uint modelCharaId) => modelCharaId is
        411 or 1930 or 2620 or 3122 or 3123 or 3124 or 4038;

    internal static bool IsMirroredArenaBuddyPet(uint ownerEntityId, uint petEntityId) =>
        mirroredBuddyPet is { AdoptedArenaPet: true } lease &&
        lease.OwnerEntityId == ownerEntityId && petEntityId is not (0 or 0xE0000000) &&
        (lease.CommandEntity == 0 || lease.CommandEntity == petEntityId);

    internal static byte ExpectedSummonerBuddyPetRow(JsonElement snapshot, string? localGaugeProfile = null)
    {
        if (!snapshot.TryGetProperty("resources", out var list) || list.ValueKind != JsonValueKind.Array) return 23;
        foreach (var resource in list.EnumerateArray())
        {
            if (!resource.TryGetProperty("key", out var key) || key.GetString() != "ACTIVE_DEMI") continue;
            if (resource.TryGetProperty("enabled", out var enabled) && !enabled.GetBoolean()) return 23;
            if (!resource.TryGetProperty("remaining", out var remaining) || remaining.ValueKind != JsonValueKind.Number ||
                remaining.GetDouble() <= 0) return 23;
            var demi = (int)Math.Floor(resource.GetProperty("value").GetDouble());
            return demi switch
            {
                2 => 10,
                3 => 14,
                1 when localGaugeProfile != null => 46,
                _ => 23,
            };
        }
        return 23;
    }

    internal static void SyncSummonerBuddyPetBuffer(
        Buddy.BuddyMember* buddy,
        ref byte order,
        ref byte stance,
        uint sourceEntityId,
        Interfaces.CombatPetIdentity? lookupPet,
        uint petHealth,
        uint petMaxHealth,
        JsonElement snapshot,
        string? localGaugeProfile,
        bool hasOwnedArenaSummon)
    {
        if (buddy == null) return;
        var expected = ExpectedSummonerBuddyPetRow(snapshot, localGaugeProfile);

        if (mirroredBuddyPet is { AdoptedArenaPet: true } arenaLease && arenaLease.OwnerEntityId == sourceEntityId)
        {
            if (!hasOwnedArenaSummon && lookupPet == null)
            {
                RestoreSummonerBuddyPetBuffer(buddy, ref order, ref stance, null);
                return;
            }
            if (lookupPet is { SubKind: 2 } active && active.EntityId is not (0 or 0xE0000000) &&
                active.OwnerEntityId == sourceEntityId && IsSummonerPetModel(active.ModelCharaId))
            {
                buddy->EntityId = active.EntityId;
                buddy->CurrentHealth = Math.Max(1u, petHealth);
                buddy->MaxHealth = Math.Max(1u, petMaxHealth);
                buddy->Synced = 0;
            }
            if (buddy->DataId != expected) buddy->DataId = expected;
            if (order == 0) order = 2;
            if (stance == 0) stance = 5;
            return;
        }

        if (lookupPet is not { SubKind: 2 } pet || pet.EntityId is 0 or 0xE0000000 || pet.OwnerEntityId != sourceEntityId)
            return;

        if (pet.ModelCharaId == 411 && buddy->EntityId == pet.EntityId && buddy->DataId is 23 or 10 or 14 or 46)
        {
            if (mirroredBuddyPet == null && expected != 23)
            {
                mirroredBuddyPet = new(
                    sourceEntityId,
                    buddy->EntityId,
                    buddy->CurrentHealth,
                    buddy->MaxHealth,
                    23,
                    buddy->Synced,
                    order,
                    stance,
                    AdoptedArenaPet: false);
            }
            if (buddy->DataId != expected) buddy->DataId = expected;
            if (expected == 23 && mirroredBuddyPet is { AdoptedArenaPet: false }) mirroredBuddyPet = null;
            return;
        }

        if (hasOwnedArenaSummon && IsSummonerPetModel(pet.ModelCharaId) &&
            (buddy->DataId == 0 || buddy->EntityId is 0 or 0xE0000000))
            AdoptArenaPet(buddy, ref order, ref stance, pet, expected, petHealth, petMaxHealth);
    }

    internal static void SyncCommandBuddyPetBuffer(Buddy.BuddyMember* buddy, ref byte order, ref byte stance,
        uint owner, uint jobId, CombatPetIdentity? lookup, uint health, uint maxHealth, CombatCommandPet? summon)
    {
        if (buddy == null) return;
        // The spell, a timer or a native pet alone cannot establish ownership.
        var ready = summon != null &&
            (jobId, summon.Resource, summon.PetRow, summon.ModelCharaId) is
                (28, "MONIQI_PERSISTENT_EOS", 6, 407) or (28, "SERAPH_SUMMON_TIMER", 15, 2619) or
                (31, "QUEEN", 18, 2618) &&
            lookup is { SubKind: 2, EntityId: not (0 or 0xE0000000) } &&
            lookup.OwnerEntityId == owner && lookup.EntityId == summon.EntityId &&
            lookup.ModelCharaId == summon.ModelCharaId && health > 0 && health <= maxHealth;
        if (mirroredBuddyPet is { } lease)
        {
            if (lease.OwnerEntityId != owner || lease.CommandEntity == 0) return;
            if (ready && lease.CommandEntity == lookup!.EntityId && lease.CommandRow == summon!.PetRow &&
                (buddy->EntityId == lease.CommandEntity || buddy->EntityId is 0 or 0xE0000000) &&
                (buddy->DataId == lease.CommandRow || buddy->DataId == 0))
            {
                // Native UI refreshes can clear individual Buddy fields while the
                // same owned command pet is still present in CharacterManager.
                buddy->EntityId = lease.CommandEntity;
                buddy->DataId = lease.CommandRow;
                buddy->CurrentHealth = health;
                buddy->MaxHealth = maxHealth;
                if (order == 0) order = 2;
                if (stance == 0) stance = 5;
                return;
            }
            RestoreSummonerBuddyPetBuffer(buddy, ref order, ref stance, lookup);
        }
        var entry = ready && jobId == 28 && summon!.EntryEos is { SubKind: 2, EntityId: not (0 or 0xE0000000) } eos &&
            eos.OwnerEntityId == owner && eos.EntityId != lookup!.EntityId &&
            buddy->EntityId == eos.EntityId && ScholarEntryFairy.Model(buddy->DataId) == eos.ModelCharaId;
        if (ready && (entry || (buddy->EntityId is 0 or 0xE0000000 || buddy->EntityId == lookup!.EntityId) &&
            (buddy->DataId == 0 || buddy->DataId == summon!.PetRow)))
            AdoptArenaPet(buddy, ref order, ref stance, lookup!, (byte)summon!.PetRow, health, maxHealth,
                bindIdentity: true, preserveEntry: entry);
    }

    private static void AdoptArenaPet(Buddy.BuddyMember* buddy, ref byte order, ref byte stance,
        CombatPetIdentity pet, byte row, uint health, uint maxHealth, bool bindIdentity = false, bool preserveEntry = false)
    {
        // A partially published practice pawn is already temporary. Saving its ID
        // as the previous pet would put a retired Eos back over the next Seraph.
        var temporary = bindIdentity && !preserveEntry && (buddy->EntityId == pet.EntityId || buddy->DataId == row);
        mirroredBuddyPet = new(pet.OwnerEntityId, bindIdentity && buddy->EntityId == pet.EntityId ? 0xE0000000u : buddy->EntityId,
            temporary ? 0 : buddy->CurrentHealth, temporary ? 0 : buddy->MaxHealth,
            temporary ? (byte)0 : buddy->DataId, buddy->Synced, order, stance, true,
            bindIdentity ? pet.EntityId : 0, bindIdentity ? row : (byte)0);
        buddy->EntityId = pet.EntityId;
        buddy->CurrentHealth = Math.Max(1u, health);
        buddy->MaxHealth = Math.Max(1u, maxHealth);
        buddy->DataId = row;
        buddy->Synced = 0;
        if (order == 0) order = 2;
        if (stance == 0) stance = 5;
    }

    internal static void RestoreSummonerBuddyPetBuffer(
        Buddy.BuddyMember* buddy,
        ref byte order,
        ref byte stance,
        Interfaces.CombatPetIdentity? lookupPet)
    {
        if (mirroredBuddyPet is not { } lease) return;
        mirroredBuddyPet = null;
        if (buddy == null) return;
        if (lease.AdoptedArenaPet)
        {
            if (lease.CommandEntity != 0 &&
                (buddy->EntityId != lease.CommandEntity && buddy->EntityId is not (0 or 0xE0000000) ||
                 buddy->DataId != lease.CommandRow && buddy->DataId != 0))
                return; // A native Buddy has replaced the practice pet.
            if (lease.CommandEntity != 0 && ScholarEntryFairy.Model(lease.OriginalDataId) is { } originalModel &&
                Natives.BattleCharas is ICombatPetRegistry registry &&
                registry.ReadOwnedPets(lease.OwnerEntityId) is { } owned &&
                !owned.Contains(new CombatPetIdentity(lease.OriginalEntityId, lease.OwnerEntityId, originalModel, 2)))
                lease = lease with { OriginalEntityId = 0xE0000000, OriginalDataId = 0,
                    OriginalCurrentHealth = 0, OriginalMaxHealth = 0, OriginalSynced = 0 };
            buddy->EntityId = lease.OriginalEntityId;
            buddy->CurrentHealth = lease.OriginalCurrentHealth;
            buddy->MaxHealth = lease.OriginalMaxHealth;
            buddy->DataId = lease.OriginalDataId;
            buddy->Synced = lease.OriginalSynced;
            order = lease.OriginalOrder;
            stance = lease.OriginalStance;
            return;
        }
        if (buddy->DataId is 10 or 14 or 46 &&
            (buddy->EntityId == lease.OriginalEntityId ||
             lookupPet is { ModelCharaId: 411, SubKind: 2 } pet && buddy->EntityId == pet.EntityId))
            buddy->DataId = 23;
    }

    private static void SyncBuddyPet(uint sourceEntityId, uint jobId, JsonElement snapshot, string? localGaugeProfile,
        bool hasOwnedArenaSummon, CombatCommandPet? commandPet)
    {
        var ui = UIState.Instance();
        var manager = CharacterManager.Instance();
        var owner = (BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
        if (ui == null || manager == null || owner == null || owner->EntityId != sourceEntityId)
        {
            PracticeFairyHotbar.Release();
            return;
        }
        var pet = manager->LookupPetByOwnerObject(owner);
        Interfaces.CombatPetIdentity? identity = pet == null
            ? null
            : new(pet->EntityId, pet->OwnerId, (uint)pet->ModelContainer.ModelCharaId, (byte)pet->BattleNpcSubKind);
        if (jobId is 28 or 31)
        {
            var health = pet == null ? 0u : pet->Health;
            var maximum = pet == null ? 0u : pet->MaxHealth;
            // LookupPetByOwnerObject can keep returning the inn Eos while
            // the owned slot has switched to Seraph. Resolve only the exact
            // confirmed practice pawn. Never write either character.
            if (jobId == 28 && commandPet is { EntryEos: { } entry } && (identity == null || identity == entry))
            {
                for (var i = 0; i < manager->BattleCharas.Length; ++i)
                {
                    var candidate = manager->BattleCharas[i].Value;
                    if (candidate == null || candidate->EntityId != commandPet.EntityId || candidate->OwnerId != sourceEntityId ||
                        (byte)candidate->BattleNpcSubKind != 2 || (uint)candidate->ModelContainer.ModelCharaId != commandPet.ModelCharaId)
                        continue;
                    identity = new(candidate->EntityId, sourceEntityId, commandPet.ModelCharaId, 2);
                    health = candidate->Health;
                    maximum = candidate->MaxHealth;
                    break;
                }
            }
            SyncCommandBuddyPetBuffer(ui->Buddy.PetInfo.Pet, ref ui->Buddy.PetInfo.Order, ref ui->Buddy.PetInfo.Stance,
                sourceEntityId, jobId, identity, health, maximum, commandPet);
            var buddy = ui->Buddy.PetInfo.Pet;
            if (jobId == 28 && buddy != null && health > 0 && health <= maximum &&
                commandPet is { Movement: FairyOrder.Follow or FairyOrder.Place or FairyOrder.Stay } fairy &&
                identity?.EntityId == fairy.EntityId && buddy->EntityId == fairy.EntityId && buddy->DataId == fairy.PetRow &&
                IsMirroredArenaBuddyPet(sourceEntityId, fairy.EntityId))
            {
                ui->Buddy.PetInfo.Order = (byte)fairy.Movement.Value;
                ui->Buddy.PetInfo.Stance = (byte)(fairy.Waiting ? FairyOrder.Wait : FairyOrder.Guard);
                PracticeFairyHotbar.Sync();
            }
            else PracticeFairyHotbar.Release();
            return;
        }
        PracticeFairyHotbar.Release();
        SyncSummonerBuddyPetBuffer(
            ui->Buddy.PetInfo.Pet,
            ref ui->Buddy.PetInfo.Order,
            ref ui->Buddy.PetInfo.Stance,
            sourceEntityId,
            identity,
            pet == null ? 0u : pet->Health,
            pet == null ? 0u : pet->MaxHealth,
            snapshot,
            localGaugeProfile,
            hasOwnedArenaSummon);
    }

    internal static void RestoreSummonerBuddyPet()
    {
        PracticeFairyHotbar.Release();
        if (mirroredBuddyPet == null) return;
        if (!Plugin.Framework.IsInFrameworkUpdateThread || ZoneControl.Current?.IsContained != true)
        {
            mirroredBuddyPet = null;
            return;
        }
        var ui = UIState.Instance();
        if (ui == null)
        {
            mirroredBuddyPet = null;
            return;
        }
        var manager = CharacterManager.Instance();
        var owner = (BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
        var pet = manager != null && owner != null ? manager->LookupPetByOwnerObject(owner) : null;
        Interfaces.CombatPetIdentity? identity = pet == null
            ? null
            : new(pet->EntityId, pet->OwnerId, (uint)pet->ModelContainer.ModelCharaId, (byte)pet->BattleNpcSubKind);
        RestoreSummonerBuddyPetBuffer(
            ui->Buddy.PetInfo.Pet,
            ref ui->Buddy.PetInfo.Order,
            ref ui->Buddy.PetInfo.Stance,
            identity);
    }

    internal static bool TryApply(uint sourceEntityId, uint jobId, JsonElement snapshot, out string reason, string? dragoon90Profile = null, bool samuraiFollowUps = false, byte? returnPet = null, string? localGaugeProfile = null, bool hasOwnedArenaSummon = false, CombatCommandPet? commandPet = null)
    {
        reason = "A live owned local-player source session is required for global job gauge presentation.";
        if (ZoneControl.Current?.IsContained != true || !Plugin.Framework.IsInFrameworkUpdateThread) return false;
        var player = Plugin.ObjectTable.LocalPlayer;
        var live = JobGaugeManager.Instance();
        if (localGaugeProfile != null && player?.Level != 100) return false;
        var synced80 = player?.Level == 80 && PracticeJobOverride.Current?.ConfirmedEquipment80 is { } gear &&
            gear.Practice.JobId == jobId && gear.Sync.IsLevel80();
        if (player?.Level == 80 && !synced80) return false;
        if (Plugin.Game.CombatSession is not { Ended: false } ||
            player == null || player.EntityId != sourceEntityId || player.ClassJob.RowId != jobId ||
            Plugin.Game.Player?.Proxy?.EntityId != sourceEntityId || live == null ||
            live->CurrentGauge == null || live->ClassJobId != jobId) return false;
        try
        {
            byte[] expected;
            using (var edit = JobGaugeEdit.Begin())
            {
                if (edit.Gauge == null) return false;
                Project(edit.Gauge, jobId, snapshot, localGaugeProfile == null ? PracticeJobOverride.Current?.ConfirmedMnk100 : null,dragoon90Profile,samuraiFollowUps,returnPet,localGaugeProfile,synced80);
                expected = new ReadOnlySpan<byte>((byte*)edit.Gauge + ActorGaugePacket.ManagerValuesOffset, ActorGaugePacket.ValuesLength).ToArray();
            }
            var actual = new ReadOnlySpan<byte>((byte*)live + ActorGaugePacket.ManagerValuesOffset, ActorGaugePacket.ValuesLength);
            if (live->CurrentGauge == null || live->ClassJobId != jobId ||
                !expected.AsSpan().SequenceEqual(actual) && !PracticeJobOverride.GaugePacketMatches(jobId, expected, actual))
            { reason = "The source job gauge did not read back after its native packet."; return false; }
            if (jobId == 27 || jobId is 28 or 31 && (commandPet != null || mirroredBuddyPet != null))
                SyncBuddyPet(sourceEntityId, jobId, snapshot, localGaugeProfile, hasOwnedArenaSummon, commandPet);
            else if (mirroredBuddyPet != null) RestoreSummonerBuddyPet();
            reason = "Source resource values mirrored to the owned local player's gauge; packed visual mappings require per-job client acceptance.";
            return true;
        }
        catch (Exception error) when (error is InvalidOperationException or JsonException or KeyNotFoundException or OverflowException)
        { reason = error.Message; return false; }
    }

    internal static void Project(JobGaugeManager* destination, uint jobId, JsonElement snapshot,
        CombatMnk100Context? mnk100 = null, string? dragoon90Profile = null, bool samuraiFollowUps = false,
        byte? returnPet = null, string? localGaugeProfile = null, bool synced80 = false)
    {
        var identity = CombatJobCatalog.Find(jobId) ?? throw new InvalidOperationException("Unsupported source job gauge.");
        int level = snapshot.GetProperty("level").GetInt32();
        bool levelAllowed = (synced80, localGaugeProfile, mnk100) switch
        {
            (true, null, null) => level == 80,
            (false, not null, null) => level == 100 && localGaugeProfile == CombatJobActionPolicy.Level100GaugeProfile(identity.Key),
            (false, null, not null) => CombatMnk100Profile.AllowsOwnedSnapshot(jobId, snapshot, mnk100),
            (false, null, null) => level == 90,
            _ => false
        };
        if (destination == null || snapshot.GetProperty("job").GetString() != identity.Key || !levelAllowed ||
            !snapshot.TryGetProperty("ruleProfile", out var ruleProfile) || ruleProfile.GetString() != "cn-2026.10.06-shell7.5-additions-v1")
            throw new InvalidOperationException("The source gauge job/level does not match its native owner.");
        if (dragoon90Profile != null) CombatDsrDragoonNativeRules.Validate(dragoon90Profile, identity.Key, level);

        // Keep the live gauge unchanged if any required resource or clock fails validation.
        var source = new SourceGaugeProjection(snapshot);
        var copy = *destination;
        source.Write(&copy, jobId, level, synced80 || dragoon90Profile != null || localGaugeProfile != null,
            localGaugeProfile, samuraiFollowUps, returnPet);
        *destination = copy;
    }
}
