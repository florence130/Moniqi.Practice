#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.Native.Implementations.Pointers;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Gauge;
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
        var entry = ready && jobId == 28 && summon!.EntryEos is { ModelCharaId: 407, SubKind: 2 } eos &&
            eos.OwnerEntityId == owner && eos.EntityId != lookup!.EntityId &&
            buddy->EntityId == eos.EntityId && buddy->DataId == 6;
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
            if (lease.CommandEntity != 0 && lease.OriginalDataId == 6 &&
                Natives.BattleCharas is ICombatPetRegistry registry &&
                registry.ReadOwnedPets(lease.OwnerEntityId) is { } owned &&
                !owned.Contains(new CombatPetIdentity(lease.OriginalEntityId, lease.OwnerEntityId, 407, 2)))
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
        if (ui == null || manager == null || owner == null || owner->EntityId != sourceEntityId) return;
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
            if (jobId == 28 && commandPet is { EntryEos: { } entry } && identity == entry)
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
            }
            return;
        }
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

    internal static void Project(JobGaugeManager* destination, uint jobId, JsonElement snapshot,CombatMnk100Context? mnk100=null,string? dragoon90Profile=null, bool samuraiFollowUps=false, byte? returnPet=null, string? localGaugeProfile=null, bool synced80=false)
    {
        var identity = CombatJobCatalog.Find(jobId) ?? throw new InvalidOperationException("Unsupported source job gauge.");
        int level = snapshot.GetProperty("level").GetInt32();
        bool levelAllowed = synced80 ? level == 80 && localGaugeProfile == null && mnk100 == null : localGaugeProfile != null
            ? level == 100 && mnk100 == null && localGaugeProfile == CombatJobActionPolicy.Level100GaugeProfile(identity.Key)
            : mnk100 != null ? CombatMnk100Profile.AllowsOwnedSnapshot(jobId, snapshot, mnk100) : level == 90;
        if (destination == null || snapshot.GetProperty("job").GetString() != identity.Key || !levelAllowed ||
            !snapshot.TryGetProperty("ruleProfile",out var ruleProfile) || ruleProfile.GetString() != "cn-2026.10.06-shell7.5-additions-v1")
            throw new InvalidOperationException("The source gauge job/level does not match its native owner.");
        if(dragoon90Profile!=null)CombatDsrDragoonNativeRules.Validate(dragoon90Profile,identity.Key,snapshot.GetProperty("level").GetInt32());
        var resources = snapshot.GetProperty("resources").EnumerateArray().ToDictionary(r => r.GetProperty("key").GetString()!, r => r);
        static bool Enabled(JsonElement resource) => !resource.TryGetProperty("enabled", out var enabled) || enabled.GetBoolean();
        int Value(string key, int maximum = 255)
        {
            if (!resources.TryGetValue(key, out var resource)) throw new InvalidOperationException("Source gauge resource is missing: " + key);
            if (!Enabled(resource)) return 0;
            var value = resource.GetProperty("value").GetDouble();
            if (!double.IsFinite(value) || value < 0 || value > maximum) throw new InvalidOperationException("Invalid source gauge value: " + key);
            return (int)Math.Floor(value);
        }
        int Optional(string key, int maximum = 255) => resources.ContainsKey(key) ? Value(key, maximum) : 0;
        int Milliseconds(string key, string field = "remaining")
        {
            if (!resources.TryGetValue(key, out var resource) || !resource.TryGetProperty(field, out var time) || time.ValueKind == JsonValueKind.Null) return 0;
            var seconds = time.GetDouble();
            if (!double.IsFinite(seconds) || seconds < 0 || seconds > 65.535) throw new InvalidOperationException("Invalid source gauge timer: " + key);
            return (int)Math.Floor(seconds * 1000);
        }
        // A pending event alone is not an active status. Refill clocks and DRG life
        // have separate contracts and may tick even when the displayed amount is zero.
        int ActiveMilliseconds(string key, int maximum = 1) => Value(key, maximum) > 0 ? Milliseconds(key) : 0;
        short SummonMilliseconds(int duration)
        {
            if (!snapshot.TryGetProperty("summonTimeRemaining", out var remaining)) return 0;
            var seconds = remaining.GetDouble();
            if (!double.IsFinite(seconds) || seconds < 0 || seconds > duration + 1e-6)
                throw new InvalidOperationException("Invalid source summon timer.");
            return checked((short)Math.Floor(seconds * 1000));
        }
        int ElapsedMilliseconds(string timer, string amount, int maximum)
        {
            if (Value(amount, maximum) == maximum || !resources.TryGetValue(timer, out var resource) ||
                !resource.TryGetProperty("remaining", out var remaining) || remaining.ValueKind == JsonValueKind.Null ||
                !resource.TryGetProperty("timerDuration", out var duration) || duration.ValueKind == JsonValueKind.Null) return 0;
            var total = duration.GetDouble();var left = remaining.GetDouble();
            if (!double.IsFinite(total) || !double.IsFinite(left) || total < 0 || total > 32.767 || left < 0 || left > total)
                throw new InvalidOperationException("Invalid source gauge fill timer: " + timer);
            return (int)Math.Floor((total - left) * 1000);
        }
        var copy = *destination;
        var gauge = &copy;
        switch (jobId)
        {
            case 19:
                gauge->Paladin.OathGauge = (byte)Value("OATH_GAUGE",100);
                gauge->Paladin.ConfiteorComboStep = (byte)Value("PLD_CONFITEOR_COMBO_TRACKER",3);
                gauge->Paladin.ConfiteorComboTimer = gauge->Paladin.ConfiteorComboStep > 0
                    ? (ushort)Milliseconds("PLD_CONFITEOR_COMBO_TRACKER") : (ushort)0;
                break;
            case 21: gauge->Warrior.BeastGauge = (byte)Value("BEAST_GAUGE",100); break;
            case 32:
                gauge->DarkKnight.Blood = (byte)Value("BLOOD_GAUGE",100);
                gauge->DarkKnight.DarkArtsState = (byte)Value("DARK_ARTS",1);
                gauge->DarkKnight.DarksideTimer = (ushort)ActiveMilliseconds("DARKSIDE");
                gauge->DarkKnight.ShadowTimer = (ushort)SummonMilliseconds(22);
                // The combo tracker outlives the shorter permission to use its next step.
                gauge->DarkKnight.DeliriumStep = level == 100 && Value("DELIRIUM", 3) > 0
                    ? (ushort)Value("DRK_DELIRIUM_COMBO_TRACKER", 2) : (ushort)0;
                break;
            case 37:
                gauge->Gunbreaker.Ammo = (byte)Value("POWDER_GAUGE",3);
                var reign = localGaugeProfile == null ? 0 : Value("GNB_REIGN_COMBO_TRACKER", 2);
                var route = reign > 0 ? "GNB_REIGN_COMBO_TRACKER" : "GNB_GNASHING_COMBO_TRACKER";
                gauge->Gunbreaker.AmmoComboStep = (byte)(reign > 0 ? 2 + reign : Value(route, 2));
                gauge->Gunbreaker.MaxTimerDuration = gauge->Gunbreaker.AmmoComboStep > 0
                    ? checked((short)Milliseconds(route, "timerDuration")) : (short)0;
                break;
            case 24:
                gauge->WhiteMage.Lily = (byte)Value("LILLIES",3);
                gauge->WhiteMage.BloodLily = (byte)Value("BLOOD_LILY",3);
                gauge->WhiteMage.LilyTimer = (short)ElapsedMilliseconds("LILY_TIMER","LILLIES",3);
                break;
            case 28:
                gauge->Scholar.Aetherflow = (byte)Value("AETHERFLOW",3);
                gauge->Scholar.FairyGauge = (byte)Value("FAERIE_GAUGE",100);
                gauge->Scholar.SeraphTimer = (short)Math.Min(short.MaxValue, ActiveMilliseconds("SERAPH_SUMMON_TIMER"));
                break;
            case 33:
                var astral = Value("NEXT_DRAW",1) == 0;
                var first = Value("ARCANA_1",1) != 0 ? astral ? AstrologianCard.Balance : AstrologianCard.Spear : AstrologianCard.None;
                var second = Value("ARCANA_2",1) != 0 ? astral ? AstrologianCard.Arrow : AstrologianCard.Bole : AstrologianCard.None;
                var third = Value("ARCANA_3",1) != 0 ? astral ? AstrologianCard.Spire : AstrologianCard.Ewer : AstrologianCard.None;
                var minor = Value("MINOR_ARCANA",1) != 0 ? astral ? AstrologianCard.Lord : AstrologianCard.Lady : AstrologianCard.None;
                gauge->Astrologian.Cards = unchecked((short)((int)first | (int)second << 4 | (int)third << 8 | (int)minor << 12));
                gauge->Astrologian.CurrentDraw = astral ? AstrologianDraw.Umbral : AstrologianDraw.Astral;
                break;
            case 40:
                gauge->Sage.Addersgall = (byte)Value("ADDERSGALL",3);
                gauge->Sage.Addersting = (byte)Value("ADDERSTING",3);
                gauge->Sage.AddersgallTimer = (short)ElapsedMilliseconds("ADDERSGALL","ADDERSGALL",3);
                gauge->Sage.Eukrasia = (byte)Value("EUKRASIA",1);
                break;
            case 20:
                gauge->Monk.Chakra = (byte)Value("CHAKRA",10);
                gauge->Monk.BeastChakra1 = (BeastChakraType)Value("BEAST_CHAKRA_1",3);
                gauge->Monk.BeastChakra2 = (BeastChakraType)Value("BEAST_CHAKRA_2",3);
                gauge->Monk.BeastChakra3 = (BeastChakraType)Value("BEAST_CHAKRA_3",3);
                gauge->Monk.Nadi = (Value("LUNAR_NADI",1) != 0 ? NadiFlags.Lunar : 0) | (Value("SOLAR_NADI",1) != 0 ? NadiFlags.Solar : 0);
                // The three packed pairs hold Fury, independent of the ordered Blitz slots.
                gauge->Monk.OpoOpoStacks = Value("OPO_OPOS_FURY", 1);
                gauge->Monk.RaptorStacks = Value("RAPTORS_FURY", 1);
                gauge->Monk.CoeurlStacks = Value("COEURLS_FURY", 2);
                gauge->Monk.BlitzTimeRemaining = gauge->Monk.BeastChakra3 != BeastChakraType.None
                    ? (ushort)Milliseconds("BEAST_CHAKRA_3") : (ushort)0;
                break;
            case 22:
                gauge->Dragoon.FirstmindsFocusCount = (byte)Value("FIRSTMINDS_FOCUS",2);
                gauge->Dragoon.LotdTimer = (short)Math.Min(short.MaxValue,Milliseconds("LIFE_OF_THE_DRAGON"));
                gauge->Dragoon.LotdState = (byte)(Value("LIFE_OF_THE_DRAGON",1) * (synced80 || dragoon90Profile != null || localGaugeProfile != null ? 2 : 1));
                break;
            case 30:
                gauge->Ninja.Ninki = (byte)Value("NINKI",100); gauge->Ninja.Kazematoi = (byte)Value("KAZEMATOI",5); break;
            case 34:
                gauge->Samurai.Kenki = (byte)Value("KENKI",100); gauge->Samurai.MeditationStacks = (byte)Value("MEDITATION",3);
                if (localGaugeProfile == CombatJobActionPolicy.Samurai100)
                {
                    gauge->Samurai.Kaeshi = Value("KAESHI_OGI_READY", 1) > 0 ? KaeshiAction.Namikiri :
                        (Value("TSUBAME_GAESHI_READY", 1), Value("KAESHI_TRACKER", 4)) switch
                        {
                            (1, 1 or 2) => KaeshiAction.Goken,
                            (1, 3 or 4) => KaeshiAction.Setsugekka,
                            _ => default,
                        };
                }
                else if (samuraiFollowUps)
                {
                    gauge->Samurai.Kaeshi = Value("KAESHI_OGI_READY", 1) != 0 ? KaeshiAction.Namikiri :
                        (Optional("TSUBAME_GAESHI_READY", 1), Optional("KAESHI_TRACKER", 4)) switch
                        {
                            (1, 1 or 2) => KaeshiAction.Goken,
                            (1, 3 or 4) => KaeshiAction.Setsugekka,
                            _ => default,
                        };
                }
                gauge->Samurai.SenFlags = (Value("SETSU",1)>0 ? SenFlags.Setsu : 0) | (Value("GETSU",1)>0 ? SenFlags.Getsu : 0) | (Value("KA_SEN",1)>0 ? SenFlags.Ka : 0);
                break;
            case 39:
                gauge->Reaper.Soul = (byte)Value("SOUL",100); gauge->Reaper.Shroud = (byte)Value("SHROUD",100);
                // Communio and timeout can leave unspent stacks in the source after Enshroud ends.
                var enshroud = ActiveMilliseconds("ENSHROUDED");
                var lemure = Value("LEMURE_SHROUD", 5);
                var voidShroud = Value("VOID_SHROUD", 5);
                gauge->Reaper.EnshroudedTimeRemaining = (ushort)enshroud;
                gauge->Reaper.LemureShroud = (byte)(enshroud > 0 ? lemure : 0);
                gauge->Reaper.VoidShroud = (byte)(enshroud > 0 ? voidShroud : 0);
                break;
            case 41:
                gauge->Viper.RattlingCoilStacks = (byte)Value("RATTLING_COIL",3); gauge->Viper.SerpentOffering = (byte)Value("SERPENT_OFFERINGS",100);
                var reawakened = ActiveMilliseconds("REAWAKENED");
                var tribute = Value("ANGUINE_TRIBUTE", 5);
                gauge->Viper.AnguineTribute = (byte)(reawakened > 0 ? tribute : 0);
                gauge->Viper.ReawakenedTimer = (ushort)reawakened;
                var legacy = Value("LEGACY_READY",4);
                var tail = legacy > 0 ? (SerpentCombo)((int)SerpentCombo.FirstLegacy + legacy - 1) :
                    Value("DEATH_RATTLE_READY", 1) > 0 ? SerpentCombo.DeathRattle :
                    Value("LAST_LASH_READY", 1) > 0 ? SerpentCombo.LastLash :
                    Optional("COIL_OGCD_READY", 2) > 0 ? (SerpentCombo)7 :
                    Optional("DEN_OGCD_READY", 2) > 0 ? (SerpentCombo)8 :
                    Optional("UNCOILED_OGCD_READY", 2) > 0 ? (SerpentCombo)9 : 0;
                gauge->Viper.SerpentComboState = (byte)((gauge->Viper.SerpentComboState & 3) | ((int)tail << 2));
                var hunterCoil = Value("HUNTERS_COIL_READY", 1) > 0;
                var swiftCoil = Value("SWIFTSKINS_COIL_READY", 1) > 0;
                var hunterDen = Value("HUNTERS_DEN_READY", 1) > 0;
                var swiftDen = Value("SWIFTSKINS_DEN_READY", 1) > 0;
                gauge->Viper.DreadCombo = (hunterCoil, swiftCoil, hunterDen, swiftDen) switch
                {
                    (true, true, _, _) => DreadCombo.Dreadwinder,
                    (true, false, _, _) => DreadCombo.SwiftskinsCoil,
                    (false, true, _, _) => DreadCombo.HuntersCoil,
                    (_, _, true, true) => DreadCombo.PitOfDread,
                    (_, _, true, false) => DreadCombo.SwiftskinsDen,
                    (_, _, false, true) => DreadCombo.HuntersDen,
                    _ when Value("COIL_OGCD_READY", 2) is var coil and > 0 =>
                        (Value("HUNTERS_VENOM", 1) > 0) == (coil == 2) ? DreadCombo.HuntersCoil : DreadCombo.SwiftskinsCoil,
                    _ when Value("DEN_OGCD_READY", 2) is var den and > 0 =>
                        (Value("FELLHUNTERS_VENOM", 1) > 0) == (den == 2) ? DreadCombo.HuntersDen : DreadCombo.SwiftskinsDen,
                    _ => 0
                };
                break;
            case 23:
                gauge->Bard.SoulVoice = (byte)Value("SOUL_VOICE",100);
                var minuet = ActiveMilliseconds("WANDERERS_MINUET");
                var ballad = ActiveMilliseconds("MAGES_BALLAD");
                var paeon = ActiveMilliseconds("ARMYS_PAEON");
                var (song, songTime, repertoire) = minuet > 0 ? (SongFlags.WanderersMinuet, minuet, Value("PITCH_PERFECT", 3)) :
                    ballad > 0 ? (SongFlags.MagesBallad, ballad, 0) :
                    paeon > 0 ? (SongFlags.ArmysPaeon, paeon, Value("REPERTOIRE", 4)) : (SongFlags.None, 0, 0);
                gauge->Bard.SongFlags = song | (Value("WANDERERS_CODA", 1) > 0 ? SongFlags.WanderersMinuetCoda : 0) |
                    (Value("MAGES_CODA", 1) > 0 ? SongFlags.MagesBalladCoda : 0) | (Value("ARMYS_CODA", 1) > 0 ? SongFlags.ArmysPaeonCoda : 0);
                gauge->Bard.Repertoire = (byte)repertoire;
                gauge->Bard.SongTimer = (ushort)songTime;
                // RADIANT_CODA caches the spent count even after Finale and Encore have expired.
                var finale = Optional("RADIANT_FINALE", 1) > 0 && Milliseconds("RADIANT_FINALE") > 0;
                var encore = level == 100 && Optional("RADIANT_ENCORE_READY", 1) > 0 && Milliseconds("RADIANT_ENCORE_READY") > 0;
                gauge->Bard.RadiantFinaleCoda = (byte)(finale || encore ? Value("RADIANT_CODA", 3) : 0);
                break;
            case 31:
                gauge->Machinist.Heat = (byte)Value("HEAT_GAUGE", 100);
                gauge->Machinist.Battery = (byte)Value("BATTERY_GAUGE", 100);
                var overheat = ActiveMilliseconds("OVERHEATED", 5);
                var summon = Value("QUEEN", 7) > 0 ? SummonMilliseconds(12) : (short)0;
                var queen = summon > 0;
                gauge->Machinist.OverheatTimeRemaining = checked((short)overheat);
                gauge->Machinist.SummonTimeRemaining = summon;
                gauge->Machinist.LastSummonBatteryPower = (byte)(queen && Value("QUEEN_FINISHERS", 2) > 0
                    ? 50 + Value("BATTERY_BONUS", 50) : 0);
                gauge->Machinist.TimerActive = (byte)((gauge->Machinist.TimerActive & ~3) | (overheat > 0 ? 1 : 0) | (queen ? 2 : 0));
                break;
            case 38:
                gauge->Dancer.Feathers = (byte)Value("FEATHER_GAUGE",4); gauge->Dancer.Esprit = (byte)Value("ESPRIT_GAUGE",100);
                var steps = Value("TECHNICAL_STEP",1)>0 ? 4 : Value("STANDARD_STEP",1)>0 ? 2 : 0;
                gauge->Dancer.StepIndex = (byte)(steps==4 ? Value("TECHNICAL_DANCE",4) : steps==2 ? Value("STANDARD_DANCE",2) : 0);
                for(var i=0;i<4;i++) gauge->Dancer.DanceSteps[i] = i<steps ? (byte)((int)DanceStep.Emboite+i) : (byte)DanceStep.Finish;
                break;
            case 25:
                gauge->BlackMage.ElementStance = (sbyte)(Value("ASTRAL_FIRE",3)-Value("UMBRAL_ICE",3));
                gauge->BlackMage.UmbralHearts = (byte)Value("UMBRAL_HEART",3); gauge->BlackMage.PolyglotStacks = (byte)Value("POLYGLOT",3);
                gauge->BlackMage.EnochianActive = Value("ENOCHIAN",1)>0; gauge->BlackMage.ParadoxActive = Value("PARADOX",1)>0;
                gauge->BlackMage.AstralSoulStacks = Value("ASTRAL_SOUL",6);
                // POLYGLOT schedules a recurring tick even before Enochian starts.
                gauge->BlackMage.EnochianTimer = gauge->BlackMage.EnochianActive && Enabled(resources["POLYGLOT"])
                    ? (short)Math.Min(short.MaxValue, Milliseconds("POLYGLOT")) : (short)0;
                break;
            case 27:
                if (returnPet.HasValue) gauge->Summoner.ReturnSummon = returnPet.Value;
                var flow = Value("AETHERFLOW",2);
                var cycle = Optional("NEXT_DEMI_CYCLE",3);
                var primed = localGaugeProfile == null ? (cycle % 2 == 1 ? AetherFlags.PhoenixPrimed : 0) : cycle switch
                {
                    0 => AetherFlags.SolarBahamutFirstPrimed,
                    1 => AetherFlags.None,
                    2 => AetherFlags.SolarBahamutSecondPrimed,
                    _ => AetherFlags.PhoenixPrimed,
                };
                gauge->Summoner.AetherFlags = (flow>=1 ? AetherFlags.Aetherflow1 : 0) | (flow>=2 ? AetherFlags.Aetherflow2 : 0) |
                    (Value("RUBY_ARCANUM",1)>0 ? AetherFlags.IfritReady : 0) | (Value("TOPAZ_ARCANUM",1)>0 ? AetherFlags.TitanReady : 0) |
                    (Value("EMERALD_ARCANUM",1)>0 ? AetherFlags.GarudaReady : 0) | primed;
                gauge->Summoner.SummonTimer = (ushort)ActiveMilliseconds("ACTIVE_DEMI", 3);
                var attunement = Value("FIRE_ATTUNEMENT",2)>0 ? "FIRE_ATTUNEMENT" : Value("EARTH_ATTUNEMENT",4)>0 ? "EARTH_ATTUNEMENT" : Value("WIND_ATTUNEMENT",4)>0 ? "WIND_ATTUNEMENT" : null;
                gauge->Summoner.AttunementType = attunement=="FIRE_ATTUNEMENT" ? (byte)1 : attunement=="EARTH_ATTUNEMENT" ? (byte)2 : attunement=="WIND_ATTUNEMENT" ? (byte)3 : (byte)0;
                gauge->Summoner.AttunementCount = attunement==null ? (byte)0 : (byte)Value(attunement,4);
                gauge->Summoner.AttunementTimer = attunement==null ? (ushort)0 : (ushort)Milliseconds(attunement);
                break;
            case 35:
                gauge->RedMage.WhiteMana = (byte)Value("WHITE_MANA",100); gauge->RedMage.BlackMana = (byte)Value("BLACK_MANA",100);
                gauge->RedMage.ManaStacks = (byte)Value("MANA_STACKS",3); break;
            case 42:
                gauge->Pictomancer.PalleteGauge = (byte)Value("PALETTE_GAUGE",100); gauge->Pictomancer.Paint = (byte)Value("PAINT",5);
                var depiction=Value("DEPICTIONS",3); var portrait=Value("PORTRAIT",2);
                var creatureCanvas=depiction switch {0=>CanvasFlags.Pom,1=>CanvasFlags.Wing,2=>CanvasFlags.Claw,_=>CanvasFlags.Maw};
                gauge->Pictomancer.CanvasFlags = (Value("CREATURE_CANVAS",1)>0 ? creatureCanvas : 0) | (Value("WEAPON_CANVAS",1)>0 ? CanvasFlags.Weapon : 0) | (Value("LANDSCAPE_CANVAS",1)>0 ? CanvasFlags.Landscape : 0);
                gauge->Pictomancer.CreatureFlags = (depiction>=1 ? CreatureFlags.Pom : 0) | (depiction>=2 ? CreatureFlags.Wings : 0) | (depiction>=3 ? CreatureFlags.Claw : 0) |
                    (portrait==1 ? CreatureFlags.MooglePortait : portrait==2 ? CreatureFlags.MadeenPortrait : 0);
                break;
        }
        *destination = copy;
    }
}
