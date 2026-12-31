#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace AnoMech.Core.Native.Implementations;

public sealed record CombatAttributeObservation(uint EntityId, ulong ContentId, DateTimeOffset CapturedAt,
    CombatAttributeSnapshot Current, CombatAttributeSnapshot Dsr90, string Scope, string EquipmentIdentity = "",
    IReadOnlyList<CombatAttributeStatus>? ObservedStatuses = null);

public sealed record CombatAttributeStatus(ushort Id,ushort Parameter,string Name,bool NonCombat);

internal sealed record PracticeEquipmentAlternative(uint Entity, uint Job, string EquipmentIdentity)
{
    // Installed CN combat weapons and shields, excluding the i1 replicas.
    internal static bool Manderville(uint item) => item is >= 38400 and <= 38419 or >= 39144 and <= 39163
        or >= 39920 and <= 39939 or >= 40932 and <= 40951;

    internal bool Matches(uint entity, uint job, string equipment) =>
        Entity == entity && Job == job && EquipmentIdentity.Length == 64 && EquipmentIdentity == equipment;
}

public sealed unsafe class CombatAttributeReader
{
    internal PracticeEquipmentAlternative? Alternative { get; private set; }
    internal const string StatusPolicy = "cn-2026.10.06-attribute-status-v4";
    // 4209 (慢跑, Jog; parameter 20) is the client's walk/jog movement-speed status: it appeared on the real player after
    // a protected run was left (game run 2026-11-14 22:51, duration 0, never removed) and every scenario start was then
    // refused as "Unresolved active status context", with no way for the control CLI to clear it.
    internal static bool NonCombatStatus(ushort id, ushort parameter) => id switch
    {
        // Commercial Engineering / Survival Manuals
        45 or 46 => parameter is 0 or 50 or 100 or 150,
        // CN CompanyAction: Brave New World ends at level 49. The other actions
        // affect gathering, crafting or the duration of Sprint in cities only.
        353 => parameter is 0 or 5 or 10 or 49,
        354 or 355 or 356 or 357 => parameter is 0 or 5 or 10 or 15,
        2932 => parameter is 0 or 25 or 50,
        // Free Company Actions (I / II / III / IV): food duration, spiritbond, gear wear,
        // teleport rates, battle/companion/gathering/crafting EXP, Wolf Marks, seals, MGP.
        360 => parameter is 5 or 10 or 15 or 20,
        361 => parameter is 1 or 2 or 3 or 4 or 10 or 20 or 30,
        362 => parameter is 10 or 20 or 30 or 40,
        364 => parameter is 20 or 30 or 40 or 50,
        365 or 366 or 367 or 368 or 413 or 414 or 902 => parameter is 5 or 10 or 15 or 20,
        // Companion / Party / Preferred-World EXP bonuses
        536 or 537 or 1050 => parameter == 0,
        1411 => parameter is 0 or 80 or 90,
        // Squadron / Grand Company Manuals and Priority Passes
        1061 => parameter is 40 or 50,
        1078 or 1079 or 1080 or 1081 or 1082 or 1084 => parameter is 15 or 20,
        1083 => parameter is 3 or 4 or 15 or 20,
        1085 => parameter is 0 or 30 or 40,
        1086 => parameter == 0,
        // Client walk/jog out-of-combat movement speed
        4209 => parameter == 20,
        _ => false,
    };

    internal static string? StatusContextRejection(IReadOnlyList<(ushort Id,ushort Param)> statuses,
        Func<ushort,string> name)
    {
        // Collective Unconscious mitigation, regen and channel leave panel attributes
        // unchanged. They remain combat statuses for activation and native slot ownership.
        bool Unresolved((ushort Id,ushort Param) s)=>s.Id is not (48 or 49)&&
            s is not (849 or 956 or 2283, 0)&&!NonCombatStatus(s.Id,s.Param);
        var unresolved=statuses.Where(Unresolved).ToArray();
        var duplicates=statuses.GroupBy(s=>s.Id).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
        if(unresolved.Length==0&&duplicates.Count==0)return null;
        var entries=statuses.Where(s=>Unresolved(s)||duplicates.Contains(s.Id))
            .Select(s=>$"{s.Id} ({name(s.Id)}; parameter={s.Param}"+(duplicates.Contains(s.Id)?"; duplicate":"")+")");
        return "Unresolved active status context: "+string.Join(", ",entries)+". No status was removed or altered.";
    }

    internal static CombatConsumableSelection DecodeConsumable(ushort statusId,ushort parameter)
    {
        if(statusId is not (48 or 49)||parameter is 0 or 10000)throw new InvalidOperationException("Unresolved consumable status parameter.");
        var hq=parameter>10000;var row=hq?parameter-10000:parameter;
        var matches=CombatAttributeRules.Embedded.Consumables.Where(c=>c.StatusId==statusId&&c.ItemFoodId==row&&(!hq||c.HighQualityAllowed)).ToArray();
        if(matches.Length==0 || matches.Any(c=>!c.Parameters.SequenceEqual(matches[0].Parameters)))
            throw new InvalidOperationException("Active consumable lacks an unambiguous attribute rule.");
        // Multiple market items can share a food row; this is a rule key, not an inventory-item observation.
        return new(matches.Min(c=>c.ItemId),hq);
    }

    internal static bool MatchesCurrent(CombatStatsSnapshot actual,CombatAttributeSnapshot composed)
    {
        var a=composed.Attributes;
        return actual.ClassJobId==composed.JobId&&actual.EffectiveLevel==composed.Level&&
            new[]{actual.Strength,actual.Dexterity,actual.Vitality,actual.Intelligence,actual.Mind,actual.Piety,
                actual.Tenacity,actual.DirectHit,actual.CriticalHit,actual.Determination,actual.SkillSpeed,actual.SpellSpeed}
            .SequenceEqual(new uint[]{1,2,3,4,5,6,19,22,27,44,45,46}.Select(s=>a[s]));
    }

    internal static CombatAttributeSnapshot PracticeProjection(CombatAttributeRequest request) =>
        CombatAttributeProfile.Compose(request with { Profile = CombatAttributeProfile.Dsr90, Food = null, Medicine = null });

    public bool TryRead(out CombatAttributeObservation? observation,out string reason)
    {
        Alternative = null;
        observation=null;reason="Capture attributes outside the local world before practice.";
        if(Plugin.Game.Zone!=null||ZoneControl.Current?.IsContained==true)return false;
        if(!new CombatStatsReader().TryRead(out var actual,out reason)||actual==null)return false;
        if(actual.IsLevelSynced||actual.CurrentLevel is not (90 or 100)||actual.EquippedWeapon is not{} weapon)
        {reason="Attribute reconstruction requires actual unsynced90/100 equipment.";return false;}
        try
        {
            var local=Plugin.ObjectTable.LocalPlayer;
            if(local==null||local.Address==0||UIState.Addresses.Instance.Value==0)throw new InvalidOperationException("Actual player identity unavailable.");
            var ui=UIState.Instance();if(ui==null)throw new InvalidOperationException("PlayerState unavailable.");
            var tribe=ui->PlayerState.Tribe;
            var statuses=Statuses((BattleChara*)local.Address);
            string StatusName(ushort id)=>Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Status>().TryGetRow(id,out var row)?row.Name.ExtractText():"unknown";
            var statusRejection=StatusContextRejection(statuses,StatusName);
            if(statusRejection!=null)throw new InvalidOperationException(statusRejection);
            CombatConsumableSelection? Consumable(ushort id) => statuses.Where(s=>s.Id==id).Select(s=>DecodeConsumable(s.Id,s.Param)).SingleOrDefault();
            var partyJobs=Plugin.PartyList.Select(p=>p.ClassJob.RowId).ToArray();
            var party=PartyPercent(partyJobs);
            var equipmentIdentity=CombatEquipmentReader.ReadIdentity();
            // A reviewed job preset is independent of the player's allocations. Never pass
            // an incomplete or mismatched equipment snapshot to the actual-gear model.
            var manderville = PracticeEquipmentAlternative.Manderville(weapon.ItemId);
            var consumable = statuses.Any(s => s.Id is 48 or 49);
            if(!new CombatEquipmentReader().TryReadAttributes(out var equipment,out reason)||equipment==null)
                throw new InvalidOperationException(reason);
            if(equipment.EntityId!=actual.EntityId)throw new InvalidOperationException("Equipment and attribute identities differ.");
            if (weapon.Condition > 0 && (manderville || consumable) && equipment.Slots.Length == CombatEquipmentSheet.Slots.Length &&
                equipment.Slots.All(s => s.ItemId == 0 || s.Condition > 0 && (s.Item.ResolvedQualityAndRelicStats ||
                    manderville && s.Index is 0 or 1 && PracticeEquipmentAlternative.Manderville(s.ItemId) && !s.HighQuality)) &&
                CombatEquipmentReader.ReadIdentity() == equipmentIdentity)
                Alternative = new(actual.EntityId, actual.ClassJobId, equipmentIdentity);
            if(!equipment.FullCoverage)
                throw new InvalidOperationException(string.Join("; ",equipment?.Unsupported??[reason]));
            var source=$"actual entity{actual.EntityId} content{actual.ContentId}; equipment at {equipment.CapturedAt:O}; current panel cross-check; consumables identified by status/ItemFood rule; {StatusPolicy}";
            var request=new CombatAttributeRequest(actual.CurrentLevel==90?CombatAttributeProfile.Unsynced90:CombatAttributeProfile.Unsynced100,
                CombatAttributeRules.Embedded.GameVersion,actual.ClassJobId,tribe,party,equipment.Slots.Select(s=>s.Item).ToArray(),
                new(weapon.ItemId,(int)weapon.ItemLevel,weapon.SheetPhysicalDamage+weapon.HighQualityPhysicalDamageBonus,
                    weapon.SheetMagicDamage+weapon.HighQualityMagicDamageBonus,weapon.SheetDelayMilliseconds,"Actual equipped quality-adjusted weapon"),
                Consumable(48),Consumable(49),source);
            var current=CombatAttributeProfile.Compose(request);
            if(!MatchesCurrent(actual,current))throw new InvalidOperationException("Reconstructed attributes differ from the actual panel; no inferred correction is applied.");
            // Verify the real panel with its buffs, but the practice clock owns all combat consumables.
            var dsr=PracticeProjection(request);
            Alternative = null;
            if(!new CombatStatsReader().TryRead(out var final,out _)||final==null||final.EntityId!=actual.EntityId||final.ContentId!=actual.ContentId||
                final.EquippedWeapon!=actual.EquippedWeapon||!MatchesCurrent(final,current)||ui->PlayerState.Tribe!=tribe||
                Plugin.ObjectTable.LocalPlayer?.Address!=local.Address||!Statuses((BattleChara*)local.Address).SequenceEqual(statuses)||
                !Plugin.PartyList.Select(p=>p.ClassJob.RowId).SequenceEqual(partyJobs)||CombatEquipmentReader.ReadIdentity()!=equipmentIdentity)
                throw new InvalidOperationException("Equipment, identity, party or consumable context changed during capture.");
            observation=new(actual.EntityId,actual.ContentId,DateTimeOffset.UtcNow,current,dsr,
                "Read-only current-panel verified reconstruction and DSR90/i605 reference. No local attribute writes, action ownership, live sync acceptance or automatic use of a stale consumable snapshot.",equipmentIdentity,
                statuses.Select(s=>new CombatAttributeStatus(s.Id,s.Param,StatusName(s.Id),NonCombatStatus(s.Id,s.Param))).ToArray());
            reason="All-job attributes reconstructed and cross-checked against the actual panel.";return true;
        }
        catch(Exception error){reason="Attribute reconstruction unavailable: "+error.Message;return false;}
    }

    private static (ushort Id,ushort Param)[] Statuses(BattleChara* player)
    {
        var result=new List<(ushort,ushort)>();
        foreach(var s in player->StatusManager.Status)if(s.StatusId!=0)result.Add((s.StatusId,s.Param));
        return result.OrderBy(s=>s.Item1).ThenBy(s=>s.Item2).ToArray();
    }

    internal static int PartyPercent(IReadOnlyList<uint> jobs)
    {
        if(jobs.Count<=1)return 0;
        if(jobs.Count>8)throw new InvalidOperationException("Party attribute context exceeds one party.");
        var rules=CombatAttributeRules.Embedded;
        return jobs.Select(id=>rules.Jobs.SingleOrDefault(j=>j.JobId==id)??throw new InvalidOperationException("Party role is unavailable."))
            .Select(j=>j.Tank?1:j.PrimaryStat==5?2:j.PrimaryStat==4?3:j.JobId is 23 or 31 or 38?4:5).Distinct().Count();
    }
}
