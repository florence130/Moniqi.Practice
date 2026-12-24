#nullable enable
using System;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    internal static float? SelectNpcActionRange(int sheetRange,uint job,string name,Func<uint,uint,byte?> itemRange)
    {
        if(sheetRange>=0)return sheetRange;
        if(sheetRange!=-1)return null;
        return WeaponRange(WeaponPreset(job, name, false), itemRange);
    }

    private static JobPartyPreset? WeaponPreset(uint job, string name, bool occupied) =>
        AllJobPartyPresets.All.SingleOrDefault(p => p.Member.ClassJob == job && (occupied || p.Member.Name == name));

    private static float? WeaponRange(JobPartyPreset? preset, Func<uint, uint, byte?> itemRange)
    {
        if (preset == null) return null;
        var range = itemRange(preset.Member.MainHand, preset.Member.ClassJob);
        return range is > 0 and <= 100 ? range : null;
    }

    private static byte? NpcItemRange(uint item,uint job)
    {
        if(item==0||CombatJobCatalog.Find(job) is not{} identity||
            !Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Item>().TryGetRow(item,out var row)||
            row.EquipSlotCategory.Value.MainHand<=0||
            row.ClassJobCategory.Value.GetType().GetProperty(identity.Key)?.GetValue(row.ClassJobCategory.Value) is not true)return null;
        return row.Unknown3;
    }

    // A guest's display name is a room alias. Only an occupied simulated seat may
    // use its job's practice equipment independently of the preset name.
    private static JobPartyPreset? NpcWeaponPreset(SimPartyNpc source)
    {
        bool occupied = Plugin.Multiplayer is { IsHost: true } room &&
            room.Session.ClaimedBy.TryGetValue(source.Role, out var owner) &&
            (room.UsesLiveSeat(owner) || room.DelegatedSeat(owner)) &&
            ReferenceEquals(Plugin.Game.World.Party.Get(source.Role), source);
        return WeaponPreset(source.ClassJob, source.DisplayName, occupied);
    }

    private static float? NpcActionRange(SimPartyNpc source,int sheetRange)
    {
        if(sheetRange>=0)return sheetRange;
        if(source.Proxy is not{Exists:true} proxy||proxy.ClassJob!=source.ClassJob)return null;
        return sheetRange == -1 ? WeaponRange(NpcWeaponPreset(source), NpcItemRange) : null;
    }

    private CombatJobActionMetadata? NpcModelActionMetadata(SimPartyNpc source,uint actionId)
    {
        liveJobData??=CombatJobNativeData.LoadEmbedded();var observed=liveJobData.Action(actionId);
        if (observed == null) return null;
        if (LocalEncounter90 is { } encounter)
            return Core.Combat.Player.PlayerTargeting.WithWeaponRange(observed, source.ClassJob, encounter.Sync);
        if (Plugin.DataManager is { } data && data.GetExcelSheet<Lumina.Excel.Sheets.Action>().TryGetRow(actionId, out var row) &&
            NpcActionRange(source, row.Range) is { } installedRange)
            return observed with { Range = installedRange, AttackType = DeliveryAttackType(row.AttackType.RowId, false) };
        return null;
    }

    private static object CaptureNpcWeaponContext(SimPartyNpc source)
    {
        var preset = NpcWeaponPreset(source);
        return new{preset?.Id,MainHand=preset?.Member.MainHand,DynamicRange=NpcActionRange(source,-1),
            PlayerAutoAttackRange=Range(7,-1),Scope="NPC dynamic range reads its own preset's installed Item row; global player range is diagnostic only."};
    }
}
