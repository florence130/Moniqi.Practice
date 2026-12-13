using System.Collections.Generic;
using System.Linq;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations.Pointers;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;

namespace AnoMech.Core.Native.Implementations;

// The duty's level and item-level sync on the local player, undone on the way back to the inn.
internal sealed unsafe class LevelSync
{
    private bool levelSynced;
    private int level;
    private int exp;
    private uint restedExp;
    private bool statsSynced;
    private PlayerStatsPacket savedStats;
    private CombatProfileObservation? capturedProfile;
    private CombatEquipmentObservation? capturedEquipment;
    private uint originalHealth, originalMaxHealth;
    private bool healthSynced;
    private bool statsChanged, healthChanged, levelChanged, restoreIssued;
    private uint capturedEntity;
    private byte capturedJob;
    private CombatMnk100Context? currentMnk100;
    internal bool NeedsRestoration => statsSynced || healthSynced || levelSynced;

    // Before the zone load, while the player still has the inn's values.
    public void Capture()
    {
        level = Plugin.ObjectTable.LocalPlayer!.Level;
        exp = Plugin.PlayerState.GetClassJobExperience(Plugin.PlayerState.ClassJob.Value);
        restedExp = Plugin.PlayerState.BaseRestedExperience;
        levelSynced = false;
        statsSynced = false;
        healthSynced = false;
        statsChanged = healthChanged = levelChanged = restoreIssued = false;
        var player = (Character*)Plugin.ObjectTable.LocalPlayer.Address;
        capturedEntity = player->EntityId;
        capturedJob = player->ClassJob;
        originalHealth = player->Health;
        originalMaxHealth = player->MaxHealth;
        new CombatProfileReader().TryRead(out capturedProfile, out _);
        new CombatEquipmentReader().TryRead(out capturedEquipment, out _);
        new CombatMnk100Reader().TryReadBeforeSync(out currentMnk100,out _);
    }

    public void Apply(ContentFinderCondition cfc, Character* player, byte classJobId)
    {
        if(PracticeJobOverride.Current is{OwnsActualDsr:true} dsrOwner)
        {
            if(cfc.RowId!=788||dsrOwner.ConfirmedActualDsr==null)throw new InvalidOperationException("Actual DSR attribute owner changed before local handoff.");
            return;
        }
        if(PracticeJobOverride.Current is{OwnsActualMnk100:true} actualOwner)
        {
            if(actualOwner.ConfirmedMnk100==null)throw new InvalidOperationException("MNK100 context changed before local zone handoff; do not substitute duty90 synchronization.");
            return;
        }
        if(PracticeJobOverride.Current?.ConfirmedProfile!=null)return;
        if(currentMnk100!=null&&classJobId==20&&player->EntityId==currentMnk100.Stats.EntityId&&
            new CombatStatsReader().TryRead(out var current,out _)&&current!=null&&CombatMnk100Profile.SameCurrentInputs(currentMnk100,current))
        {
            DiagnosticLog.Info("[LevelSync] Preserving the independently captured actual MNK100 equipment/stat context for local practice.");
            return;
        }
        var cfcLevelSync = cfc.ClassJobLevelSync;
        var currentLevel = (byte)Plugin.PlayerState.Level;
        levelSynced = cfcLevelSync != 0 && currentLevel > cfcLevelSync;

        if (levelSynced)
        {
            levelChanged = true;
            var updateClassInfoPacket = new UpdateClassInfoPacket
            {
                ClassJobId = classJobId,
                CurrentLevel = currentLevel,
                ClassJobLevel = currentLevel,
                SyncedLevel = cfcLevelSync,
                ClassJobExp = 0,
                BaseRestedExperience = 0
            };

            PacketDispatcherPointers.HandleUpdateClassInfoPacket(0, &updateClassInfoPacket);
            SendCharacterLevel(player, cfcLevelSync);
        }

        var ilvlSync = cfc.ItemLevelSync != 0 ? cfc.ItemLevelSync : cfc.ItemLevelRequired;

        if (ilvlSync != 0)
        {
            Plugin.Log.Debug($"Setting up iLvl sync to {ilvlSync}");
            savedStats = ReadPlayerStats();
            statsSynced = true;
            statsChanged = true;

            var stats = savedStats;
            var completeProjection = capturedProfile != null && CombatHealerJobs.CanProject605(classJobId, capturedProfile.ClassJobId, cfcLevelSync, ilvlSync) &&
                capturedProfile is { Profiles.ProjectedCoverage: true } && capturedEquipment is { FullCoverage: true } &&
                capturedProfile.EntityId == player->EntityId && capturedEquipment.EntityId == player->EntityId;
            if (completeProjection)
            {
                foreach (var (attribute, delta) in capturedEquipment!.Sync.StatDelta)
                {
                    if (PacketIndex(attribute) is not { } index) throw new InvalidOperationException("The synchronized attribute has no native packet index.");
                    stats.Attributes[index] = checked(savedStats.Attributes[index] + delta);
                }
                var mindIndex = PacketIndex((uint)PlayerAttribute.Mind)!.Value;
                foreach (var derived in new[] { PlayerAttribute.AttackMagicPotency, PlayerAttribute.HealingMagicPotency })
                    if (PacketIndex((uint)derived) is { } derivedIndex && savedStats.Attributes[derivedIndex] == savedStats.Attributes[mindIndex])
                        stats.Attributes[derivedIndex] = stats.Attributes[mindIndex];
            }
            else
                foreach (var (baseParamId, value) in GetSyncedAttributes(cfcLevelSync, ilvlSync))
                    if (PacketIndex((uint)baseParamId) is { } index) stats.Attributes[index] = value;

            PacketDispatcherPointers.HandlePlayerStatsPacket(0, &stats);
            if (completeProjection)
            {
                var vitIndex = PacketIndex((uint)PlayerAttribute.Vitality)!.Value;
                var hpMod = Plugin.DataManager.GetExcelSheet<ClassJob>().GetRow(classJobId).ModifierHitPoints;
                var health = Level90DerivedStats.MaxHealth(stats.Attributes[vitIndex], hpMod, false);
                healthSynced = true;
                healthChanged = true;
                SendCharacterLevel(player, 90, health, health);
                DiagnosticLog.Info("[LevelSync] Applied complete unbuffed healer90 i605 equipment projection and max HP; formula native calibration is scoped separately.");
            }
        }
    }

    public void Reset(Character* player, byte classJobId)
    {
        if(PracticeJobOverride.Current?.OwnsActualDsr==true)return;
        if (levelSynced)
        {
            var updateClassInfoPacket = new UpdateClassInfoPacket
            {
                ClassJobId = classJobId,
                CurrentLevel = (ushort)level,
                ClassJobLevel = (ushort)level,
                SyncedLevel = 0,
                ClassJobExp = checked((uint)exp),
                BaseRestedExperience = restedExp
            };

            PacketDispatcherPointers.HandleUpdateClassInfoPacket(0, &updateClassInfoPacket);
            SendCharacterLevel(player, (byte)level);
        }

        if (statsSynced)
        {
            var stats = savedStats;
            PacketDispatcherPointers.HandlePlayerStatsPacket(0, &stats);
        }
        if (healthSynced)
        {
            SendCharacterLevel(player, (byte)level, originalHealth, originalMaxHealth);
        }
        restoreIssued = true;
        if (RestorationBlockedReason() is { } reason) throw new InvalidOperationException(reason);
        statsSynced = healthSynced = levelSynced = false;
        capturedProfile = null;
        capturedEquipment = null;
    }

    internal string? RestorationBlockedReason()
    {
        if (!statsChanged && !healthChanged && !levelChanged) return null;
        if (!restoreIssued) return "the original combat attributes have not been restored";
        var player = (Character*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
        if (player == null || player->EntityId != capturedEntity) return "the combat-attribute restoration player identity changed";
        if (player->ClassJob != capturedJob) return "the original class/job has not been restored";
        if (levelChanged)
        {
            var ui = UIState.Instance();
            if (player->Level != level || ui == null || ui->PlayerState.IsLevelSynced || ui->PlayerState.SyncedLevel != 0 ||
                ui->PlayerState.CurrentLevel != level || ui->PlayerState.CurrentClassJobId != capturedJob)
                return "the original character and player-state level have not been observed after restoration";
            if (Plugin.PlayerState.ClassJob.RowId != capturedJob || Plugin.PlayerState.GetClassJobExperience(Plugin.PlayerState.ClassJob.Value) != exp ||
                Plugin.PlayerState.BaseRestedExperience != restedExp)
                return "the original experience/rested experience have not been observed after restoration";
        }
        if (healthChanged && (player->Health != originalHealth || player->MaxHealth != originalMaxHealth))
            return "the original HP/max HP have not been observed after restoration";
        if (statsChanged)
        {
            if (UIState.Instance() == null) return "the restored attribute state is unavailable";
            var actual = ReadPlayerStats();
            for (var i = 0; i < PlayerStatsPacket.AttributesCapacity; i++)
                if (actual.Attributes[i] != savedStats.Attributes[i]) return "restored combat attribute packet index " + i + " does not match the captured value";
            for (var i = 0; i < PlayerStatsPacket.BaseStatsCapacity; i++)
                if (actual.BaseStats[i] != savedStats.BaseStats[i]) return "restored base attribute " + i + " does not match the captured value";
        }
        return null;
    }

    // UpdateClassInfo only reaches PlayerState; the character's own level comes with its status
    // list, so the player's current statuses go along unchanged.
    private static void SendCharacterLevel(Character* player, byte characterLevel, uint? health = null, uint? maxHealth = null)
    {
        if (player == null) return;

        var packet = new StatusEffectListDoublePacket
        {
            ClassJob = player->ClassJob,
            Level = characterLevel,
            Level_2 = characterLevel,
            CurrentHP = health ?? player->Health,
            MaxHP = maxHealth ?? player->MaxHealth,
            CurrentMP = (ushort)player->Mana,
            MaxMP = (ushort)player->MaxMana,
            DamageShield = player->ShieldValue,
        };
        var first = (StatusEffectListStatus*)((byte*)&packet + StatusEffectListDoublePacket.StatusesOffset);
        var second = (StatusEffectListStatus*)((byte*)&packet + StatusEffectListDoublePacket.ExtraStatusesOffset);
        var statuses = ((BattleChara*)player)->StatusManager.Status;
        for (var i = 0; i < statuses.Length && i < 2 * StatusEffectListDoublePacket.Capacity; i++)
        {
            var entry = i < StatusEffectListDoublePacket.Capacity ? &first[i] : &second[i - StatusEffectListDoublePacket.Capacity];
            entry->StatusId = statuses[i].StatusId;
            entry->Param = statuses[i].Param;
            entry->RemainingTime = statuses[i].RemainingTime;
            entry->SourceEntityId = statuses[i].SourceObject.ObjectId;
        }

        PacketDispatcherPointers.HandleStatusEffectListDoublePacket(player->EntityId, &packet, 0);
    }

    // Re-read the whole current packet so a personal haste change preserves every other attribute.
    internal static bool TryChangeHaste(int expected, int next)
    {
        if (UIState.Instance() == null || PacketDispatcherPointers.HandlePlayerStatsPacket == null ||
            PacketIndex((uint)PlayerAttribute.Haste) is not { } index) return false;
        var state = &UIState.Instance()->PlayerState;
        if (state->Attributes[(int)PlayerAttribute.Haste] != expected) return false;
        var stats = ReadPlayerStats();
        stats.Attributes[index] = next;
        PacketDispatcherPointers.HandlePlayerStatsPacket(0, &stats);
        return state->Attributes[(int)PlayerAttribute.Haste] == next;
    }

    private static PlayerStatsPacket ReadPlayerStats()
    {
        var packet = new PlayerStatsPacket();
        var playerState = &UIState.Instance()->PlayerState;

        foreach (var row in Plugin.DataManager.GetExcelSheet<BaseParam>())
        {
            if (row.RowId < playerState->Attributes.Length && PacketIndex(row.RowId) is { } index)
            {
                packet.Attributes[index] = playerState->Attributes[(int)row.RowId];
            }
        }

        var baseStats = &playerState->BaseStrength;
        for (var i = 0; i < PlayerStatsPacket.BaseStatsCapacity; i++)
        {
            packet.BaseStats[i] = baseStats[i];
        }

        return packet;
    }

    private static int? PacketIndex(uint baseParamId)
    {
        if (!Plugin.DataManager.GetExcelSheet<BaseParam>().TryGetRow(baseParamId, out var row)) return null;
        int index = row.PacketIndex;
        return index is >= 0 and < PlayerStatsPacket.AttributesCapacity ? index : null;
    }

    private static Dictionary<int, int> GetSyncedAttributes(byte level, ushort ilvl)
    {
        var stats = new Dictionary<int, int>();

        var itemSheet = Plugin.DataManager.GetExcelSheet<Item>();
        var baseParamSheet = Plugin.DataManager.GetExcelSheet<BaseParam>();
        var paramGrowSheet = Plugin.DataManager.GetExcelSheet<ParamGrow>();

        var supportedAttributes = new PlayerAttribute[]
        {
                PlayerAttribute.SkillSpeed,
                PlayerAttribute.SpellSpeed
        };

        foreach (var attribute in supportedAttributes)
        {
            switch (attribute)
            {
                case PlayerAttribute.SkillSpeed:
                case PlayerAttribute.SpellSpeed:
                    stats[(int)attribute] = paramGrowSheet[level].BaseSpeed;
                    break;
                default:
                    continue;
            }
        }

        // Get Item Stats
        var inventoryManager = InventoryManager.Instance();
        var equippedItems = inventoryManager->GetInventoryContainer(InventoryType.EquippedItems);

        for (int i = 0; i < equippedItems->GetSize(); i++)
        {
            var inventoryItem = equippedItems->Items[i];
            var itemId = inventoryItem.ItemId;

            if (itemId == 0)
            {
                continue;
            }

            var item = itemSheet[itemId];
            var itemLevel = item.LevelItem.RowId;

            if (item.LevelItem.RowId <= ilvl) // Add it as is if the ilvl is the same or less than sync
            {
                Plugin.Log.Debug($"Item \"{item.Name}\" (ilvl {item.LevelItem.RowId}) fits the ilvl sync requirements.");

                for (int x = 0; x < item.BaseParam.Count; x++)
                {
                    var baseParam = item.BaseParam[x];
                    var baseParamId = (int)baseParam.RowId;

                    if (!supportedAttributes.Contains((PlayerAttribute)baseParamId))
                    {
                        continue;
                    }

                    stats[baseParamId] += item.BaseParamValue[x];
                }

                // Add extra stats
                ApplyExtraStats(stats, GetMateriaStats(inventoryItem));
                ApplyExtraStats(stats, GetMandervilleWeaponStats(inventoryItem));
            }
            else // Calculate the sync value
            {
                var resistanceStats = new Dictionary<int, int>();

                var resistanceSheet = Plugin.DataManager.GetExcelSheet<ResistanceWeaponAdjust>();
                if (resistanceSheet.TryGetRow(itemId, out var _))
                {
                    resistanceStats = GetMateriaStats(inventoryItem);
                }

                var mandervilleStats = GetMandervilleWeaponStats(inventoryItem);

                // Doing this instead of calling ExdModule.GetItemRowById because it's not guaranteed to always return on this frame
                var dummyItem = new byte[0xA0];
                fixed (byte* dummyItemPtr = dummyItem)
                {
                    *(dummyItemPtr + 0x54) = item.BaseParamModifier;
                    *(ushort*)(dummyItemPtr + 0x8A) = ilvl;
                    *(dummyItemPtr + 0x9A) = (byte)item.EquipSlotCategory.RowId;

                    for (int x = 0; x < item.BaseParam.Count; x++)
                    {
                        var baseParam = item.BaseParam[x];
                        var baseParamId = (int)baseParam.RowId;

                        if (!supportedAttributes.Contains((PlayerAttribute)baseParamId))
                        {
                            continue;
                        }

                        var statValue = item.BaseParamValue[x];

                        if (resistanceStats.TryGetValue(baseParamId, out var resistanceStat))
                        {
                            statValue += (short)resistanceStat;
                        }

                        if (mandervilleStats.TryGetValue(baseParamId, out var mandervilleStat))
                        {
                            statValue += (short)mandervilleStat;
                        }

                        var statMaxValue = (int)InventoryItem.GetParameterMaxValue((uint)baseParamId, dummyItemPtr);
                        var syncedValue = int.Min(statValue, statMaxValue);
                        stats[baseParamId] += syncedValue;

                        Plugin.Log.Debug($"Item \"{item.Name}\" (ilvl {item.LevelItem.RowId})'s {(PlayerAttribute)baseParamId} was synced to {syncedValue}");
                    }
                }
            }
        }

        // Get Food Buffs
        var localPlayer = (BattleChara*)Plugin.ObjectTable.LocalPlayer!.Address;

        if (localPlayer != null)
        {
            var statusManager = localPlayer->StatusManager;

            foreach (var status in statusManager.Status)
            {
                var statusId = status.StatusId;

                if (statusId == 0 || statusId != 48)
                {
                    continue;
                }

                var hq = status.Param > 10000;
                var foodId = hq ? status.Param - 10000 : status.Param;

                if (!Plugin.DataManager.GetExcelSheet<ItemFood>().TryGetRow((uint)foodId, out var food))
                {
                    continue;
                }

                foreach (var bonus in food.Params)
                {
                    var stat = (int)bonus.BaseParam.RowId;

                    if (stat == 0 || !stats.ContainsKey(stat))
                    {
                        continue;
                    }

                    var value = hq ? bonus.ValueHQ : bonus.Value;
                    var max = hq ? bonus.MaxHQ : bonus.Max;
                    int statBuff;

                    if (bonus.IsRelative)
                    {
                        var currentStat = stats[stat];
                        var percentBuff = (int)(currentStat * (value / 100f));
                        statBuff = int.Min(percentBuff, max);
                    }
                    else
                    {
                        statBuff = value;
                    }

                    stats[stat] += statBuff;
                }
            }
        }

        return stats;
    }

    // This also works for Resistance Weapons
    private static Dictionary<int, int> GetMateriaStats(InventoryItem inventoryItem)
    {
        var stats = new Dictionary<int, int>();
        var materiaSheet = Plugin.DataManager.GetExcelSheet<Materia>();

        for (int i = 0; i < inventoryItem.Materia.Length; i++)
        {
            var materiaId = inventoryItem.Materia[i];

            if (materiaId == 0 || !materiaSheet.TryGetRow(materiaId, out var materiaRow))
            {
                continue;
            }

            var index = inventoryItem.MateriaGrades[i];
            var statValue = materiaRow.Value[index];
            var stat = materiaRow.BaseParam.RowId;
            stats[(int)stat] = statValue;
        }

        return stats;
    }

    // https://github.com/VioletStardustXIV/XivGearExport/blob/main/XivGearExport/XivGearSet.cs#L447
    private static Dictionary<int, int> GetMandervilleWeaponStats(InventoryItem inventoryItem)
    {
        var stats = new Dictionary<int, int>();

        var statsSheet = Plugin.DataManager.GetExcelSheet<MandervilleWeaponEnhance>();
        var materiaSheet = Plugin.DataManager.GetExcelSheet<Materia>();

        if (!statsSheet.TryGetRow(inventoryItem.ItemId, out var _))
        {
            return stats;
        }

        for (int i = 0; i < inventoryItem.Materia.Length; i++)
        {
            var materiaId = inventoryItem.Materia[i];

            if (materiaId == 0 || !materiaSheet.TryGetRow(materiaId, out var materiaRow))
            {
                continue;
            }

            var index = inventoryItem.MateriaGrades[i];
            var statValue = materiaRow.Value[index];

            switch (materiaId)
            {
                case 1403:
                    stats[(int)PlayerAttribute.CriticalHit] = statValue;
                    break;
                case 1404:
                    stats[(int)PlayerAttribute.DirectHitRate] = statValue;
                    break;
                case 1405:
                    stats[(int)PlayerAttribute.Determination] = statValue;
                    break;
                case 1406:
                    stats[(int)PlayerAttribute.SkillSpeed] = statValue;
                    break;
                case 1407:
                    stats[(int)PlayerAttribute.SpellSpeed] = statValue;
                    break;
                case 1408:
                    stats[(int)PlayerAttribute.Tenacity] = statValue;
                    break;
                case 1409:
                    stats[(int)PlayerAttribute.Piety] = statValue;
                    break;
            }
        }

        return stats;
    }

    private static void ApplyExtraStats(Dictionary<int, int> stats, Dictionary<int, int> extraStats)
    {
        foreach (var (attribute, value) in extraStats)
        {
            if (!stats.ContainsKey(attribute))
            {
                continue;
            }

            stats[attribute] += value;
        }
    }
}
