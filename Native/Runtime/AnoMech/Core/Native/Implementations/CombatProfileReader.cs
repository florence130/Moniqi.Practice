#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using Lumina.Excel.Sheets;

namespace AnoMech.Core.Native.Implementations;

public sealed record CombatProfileObservation(uint EntityId, DateTimeOffset CapturedAt,
    uint TraitId, int TraitLevel, int TraitValue, string TraitDescription, uint[] StatusIds,
    CombatProfileBuildResult Profiles, int PartyLength = 0, uint[]? PartyEntityIds = null, uint ClassJobId = 28,
    int? CurrentSpellSpeed = null, int? ProjectedSpellSpeed = null);

public sealed unsafe class CombatProfileReader
{
    internal static (int? Current, int? Projected) SpellSpeeds(CombatStatsSnapshot stats,
        CombatEquipmentObservation equipment, uint currentEntityId, uint currentJobId, bool projectedCoverage)
    {
        if (stats.EntityId == 0 || stats.EntityId == 0xE0000000 || stats.EntityId != equipment.EntityId ||
            stats.EntityId != currentEntityId || stats.ClassJobId != currentJobId ||
            CombatHealerJobs.Find(stats.ClassJobId) == null || stats.EffectiveLevel != 90 || stats.IsLevelSynced ||
            stats.SpellSpeed is < 400 or > 100000) return (null, null);
        var current = stats.SpellSpeed;
        if (!projectedCoverage || equipment.TargetItemLevel != 605 || !equipment.FullCoverage || !equipment.Sync.Supported ||
            equipment.Unsupported.Length != 0 || equipment.Sync.Unsupported.Length != 0) return (current, null);
        var projected = (long)current + equipment.Sync.StatDelta.GetValueOrDefault(46u);
        return (current, projected is >= 400 and <= 100000 ? (int)projected : null);
    }

    static int Number(object row,string property) => Convert.ToInt32(row.GetType().GetProperty(property)?.GetValue(row)
        ?? throw new InvalidOperationException("Missing typed field "+property));
    public bool TryRead(out CombatProfileObservation? result,out string reason)
    {
        result=null;
        if (ZoneControl.Current?.IsContained == true || Plugin.Game.Zone != null)
        { reason="Use the pre-entry captured profile inside a local world; projecting current local attributes again is unsupported"; return false; }
        if(!new CombatStatsReader().TryRead(out var stats,out reason)||stats==null) return false;
        if(!new CombatEquipmentReader().TryRead(out var equipment,out reason)||equipment==null) return false;
        if(stats.EntityId!=equipment.EntityId) { reason="Equipment and attribute identity differ"; return false; }
        try
        {
            var definition=CombatHealerJobs.Find(stats.ClassJobId);
            if(definition==null||stats.EffectiveLevel!=90||stats.IsLevelSynced) { reason="Only unsynced WHM/SCH/AST/SGE level90 profiles are supported"; return false; }
            var job=Plugin.DataManager.GetExcelSheet<ClassJob>().GetRow(stats.ClassJobId);
            if(job.PrimaryStat!=5 || job.ModifierMind<=0) { reason="Installed healer primary stat or Mind modifier is unsupported"; return false; }
            var trait=Plugin.DataManager.GetExcelSheet<Trait>().GetRow(definition.TraitId);
            var traitLevel=Number(trait,"Level"); var traitValue=Number(trait,"Value");
            var category=trait.ClassJobCategory.Value;
            if(category.GetType().GetProperty(definition.Category)?.GetValue(category) is not true || traitLevel!=40 || traitLevel>stats.EffectiveLevel || traitValue!=30)
            { reason="Installed healer trait membership/level/value did not match the supported model"; return false; }
            var description=Plugin.DataManager.GetExcelSheet<TraitTransient>().GetRow(definition.TraitId).Description.ExtractText();
            var weapon=stats.EquippedWeapon;
            if(weapon==null||weapon.Condition==0) { reason="Main-hand weapon unavailable/broken"; return false; }
            var wd=weapon.SheetMagicDamage+weapon.HighQualityMagicDamageBonus;
            var target=Plugin.DataManager.GetExcelSheet<ItemLevel>().GetRow(605);
            var projectedWd=weapon.ItemLevel>605?Math.Min(wd,target.MagicalDamage):wd;
            var local=Plugin.ObjectTable.LocalPlayer;
            if(local==null||local.EntityId!=stats.EntityId||local.ClassJob.RowId!=stats.ClassJobId) { reason="Player identity/job changed"; return false; }
            var player=(BattleChara*)local.Address;
            var statusIds=new List<uint>();
            foreach(var status in player->StatusManager.Status)
                if(status.StatusId!=0&&!CombatAttributeReader.NonCombatStatus(status.StatusId,status.Param)) statusIds.Add(status.StatusId);
            var unresolved=new List<string>(equipment.Unsupported);
            var currentUnresolved=new List<string>();
            var partyLength=Plugin.PartyList.Length;
            var partyEntities=Plugin.PartyList.Select(member=>member.EntityId).ToArray();
            var solo=partyLength==0 || (partyLength==1 && partyEntities.Length==1 && partyEntities[0]==stats.EntityId);
            if(!solo) unresolved.Add("Party bonus already included in current totals; equipment projection requires party scaling recomposition");
            if(statusIds.Count>0)
            {
                unresolved.Add("Active statuses require food/medicine/buff decomposition before projected profile settlement: "+string.Join(",",statusIds));
                currentUnresolved.Add("Current healing/damage effect modifiers from active statuses are unresolved: "+string.Join(",",statusIds));
            }
            var input=new CombatProfileInput("2026.10.06.0000.0000",stats.ClassJobId,90,false,
                new Dictionary<uint,int>{{5,stats.Mind},{44,stats.Determination},{19,stats.Tenacity}},wd,projectedWd,
                job.ModifierMind,1+traitValue/100m,"CN Trait"+definition.TraitId+" level"+traitLevel+" value"+traitValue+" category"+definition.Category+"=true: "+description,
                equipment.Sync,equipment.FullCoverage,unresolved.ToArray(),currentUnresolved.ToArray(),definition,equipment.Defense);
            var profiles=CombatProfileBuilder.Build(input);
            var speeds=SpellSpeeds(stats,equipment,local.EntityId,local.ClassJob.RowId,profiles.ProjectedCoverage);
            result=new(stats.EntityId,DateTimeOffset.UtcNow,definition.TraitId,traitLevel,traitValue,description,statusIds.ToArray(),profiles,partyLength,partyEntities,stats.ClassJobId,
                speeds.Current,speeds.Projected);
            reason="Current "+definition.Category+"90 profile and i605 equipment-only projection; inspect coverage before settlement";
            return true;
        }
        catch(Exception e) { reason="Profile observation unsupported: "+e.Message; return false; }
    }
}
