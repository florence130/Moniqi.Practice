#nullable enable
using System;
using System.Collections.Generic;
using AnoMech.Core.Combat;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using Lumina.Excel.Sheets;

namespace AnoMech.Core.Native.Implementations;

public sealed unsafe class CombatMnk100Reader
{
    public bool TryRead(out CombatMnk100Context? context,out string reason)
    {
        context=null;reason="Capture actual MNK100 attributes before entering a local world.";
        if(ZoneControl.Current?.IsContained==true||Plugin.Game.Zone!=null)return false;
        return TryReadBeforeSync(out context,out reason);
    }
    internal bool TryReadBeforeSync(out CombatMnk100Context? context,out string reason)
    {
        context=null;reason="MNK100 entry capture requires the original uncontained owner.";
        if(ZoneControl.Current?.IsContained==true)return false;
        return ReadCurrent(out context,out reason);
    }
    internal bool TryReadContained(out CombatMnk100Context? context,out string reason)
    {
        context=null;reason="MNK100 practice capture requires a contained owner.";
        return ZoneControl.Current?.IsContained==true&&ReadCurrent(out context,out reason);
    }
    private bool ReadCurrent(out CombatMnk100Context? context,out string reason)
    {
        context=null;
        if(!new CombatStatsReader().TryRead(out var stats,out reason)||stats==null)return false;
        try
        {
            var job=Plugin.DataManager.GetExcelSheet<ClassJob>().GetRow(20);
            var level=Plugin.DataManager.GetExcelSheet<ParamGrow>().GetRow(100);
            if(job.PrimaryStat!=1||job.ModifierStrength!=110||level.BaseSpeed!=420||level.LevelModifier!=2780)
            {reason="Installed MNK100 ClassJob/ParamGrow differs from the reviewed rule.";return false;}
            var local=Plugin.ObjectTable.LocalPlayer;
            if(local==null||local.Address==0||local.EntityId!=stats.EntityId||local.ClassJob.RowId!=20||local.Level!=100)return false;
            var native=(BattleChara*)local.Address;var statuses=new List<uint>();
            foreach(var status in native->StatusManager.Status)
                if(status.StatusId!=0&&!CombatAttributeReader.NonCombatStatus(status.StatusId,status.Param))statuses.Add(status.StatusId);
            if(!CombatMnk100Profile.TryBuild(stats,CombatMnk100Profile.Rule.GameVersion,statuses,out context,out reason))return false;
            if(Plugin.ObjectTable.LocalPlayer?.Address!=local.Address||native->EntityId!=stats.EntityId||native->ClassJob!=20||native->Level!=100)
            {context=null;reason="MNK100 owner changed during capture.";return false;}
            return true;
        }
        catch(Exception error){context=null;reason="MNK100 observation failed: "+error.Message;return false;}
    }
}
