#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations.Pointers;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Gauge;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;

namespace AnoMech.Core.Native.Implementations;

internal sealed unsafe partial class PracticeJobOverride
{
    private CombatActualDsrProfile? actualDsr;
    private CombatAttributeObservation? actualDsrCapture;
    private PracticeWeaponFrame? actualDsrWeapon;
    private Func<IReadOnlyList<uint>>? actualDsrParty;
    internal bool OwnsActualDsr => changed&&actualDsr!=null;
    internal bool OwnsActualDsrStatusList(nint player,uint entity) => OwnsActualDsr&&saved!=null&&
        saved.Player==player&&saved.Entity==entity&&actualDsrCapture?.EntityId==entity;
    internal CombatActualDsrProfile? ConfirmedActualDsr => OwnsActualDsr&&failure==null&&ValidateActualDsr()==null?actualDsr:null;

    internal void ApplyActualDsr(CombatAttributeObservation capture, Func<IReadOnlyList<uint>>? configuredParty = null)
    {
        if(!Plugin.Framework.IsInFrameworkUpdateThread||!readyContained()||ZoneControl.Current?.IsContained!=true||changed||failure!=null||
            BattleCharaProxy.VitalContextsPending||BattleCharaProxy.EffectContextsPending)
            throw new InvalidOperationException("Select actual DSR attributes in the idle contained local world after restoring any previous owner.");
        if(Current!=null&&!ReferenceEquals(Current,this)&&Current.RestorationBlockedReason()!=null)
            throw new InvalidOperationException("A previous native attribute owner still requires restoration.");
        var value=configuredParty==null?CombatActualDsrProfile.Create(capture.Dsr90):
            CombatActualDsrProfile.CreateForParty(capture.Dsr90,configuredParty());
        var player=(BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address??0);
        var ui=UIState.Instance();var gauge=JobGaugeManager.Instance();var manager=ActionManager.Instance();
        if(player==null||ui==null||gauge==null||gauge->CurrentGauge==null||manager==null||player->Health==0||
            player->EntityId!=capture.EntityId||ui->PlayerState.ContentId!=capture.ContentId||ui->PlayerState.EntityId!=capture.EntityId||
            player->ClassJob!=value.Practice.JobId||ui->PlayerState.CurrentClassJobId!=value.Practice.JobId||gauge->ClassJobId!=value.Practice.JobId||
            ui->PlayerState.CurrentLevel!=capture.Current.Level||!TryIndex(value.Practice.JobId,ui->PlayerState.ClassJobLevels.Length,out var index)||
            ui->PlayerState.ClassJobLevels[index]!=capture.Current.Level||!NoAttributeConsumables(player)||
            capture.EquipmentIdentity.Length!=64||CombatEquipmentReader.ReadIdentity()!=capture.EquipmentIdentity)
            throw new InvalidOperationException("Actual captured job, equipment, recorded level or consumable state changed before activation.");
        if(PendingInputRejection(player->CastInfo.IsCasting,manager->ActionQueued,manager->AnimationLock,
            manager->CastActionId!=0&&manager->CastTimeTotal>manager->CastTimeElapsed,manager->AreaTargetingActionId!=0,
            manager->LastUsedActionSequence,manager->LastHandledActionSequence) is{} pending)throw new InvalidOperationException(pending);
        foreach(var status in player->StatusManager.Status)
            if(status.StatusId!=0&&!CombatAttributeReader.NonCombatStatus(status.StatusId,status.Param))
                throw new InvalidOperationException($"Resolve active status {status.StatusId} (parameter={status.Param}) before selecting actual DSR attributes.");
        if(PacketDispatcherPointers.HandleActorGaugePacket==null||PacketDispatcherPointers.HandlePlayerStatsPacket==null||
            PacketDispatcherPointers.HandleUpdateClassInfoPacket==null||PacketDispatcherPointers.HandleStatusEffectListDoublePacket==null||PacketDispatcherPointers.HandleUpdateRecastTimesPacket==null)
            throw new InvalidOperationException("Actual DSR projection/restoration packet entries are unavailable.");
        var frame=new PracticeWeaponNativeMemory().Read().Freeze();
        if(frame.Entity!=capture.EntityId||frame.Player!=(nint)player||(frame.ValidMask&1)==0)
            throw new InvalidOperationException("Actual native weapon identity is unavailable.");
        var original=Capture(player,&ui->PlayerState);
        var stats=original.Stats;
        foreach(var (attribute,amount) in value.NativeAttributes)
        {
            var row=Plugin.DataManager.GetExcelSheet<BaseParam>().GetRow(attribute);
            if(row.PacketIndex is <0 or >=PlayerStatsPacket.AttributesCapacity)throw new InvalidOperationException("Actual attribute has no native packet mapping.");
            stats.Attributes[row.PacketIndex]=amount;
        }
        saved=original;actualDsr=value;actualDsrCapture=capture;actualDsrWeapon=frame;actualDsrParty=configuredParty;selectedJob=(int)value.Practice.JobId;
        Current=this;changed=true;restoreIssued=false;lastRejection=null;
        try
        {
            var levelPacket=original.ClassInfo;levelPacket.SyncedLevel=(ushort)(capture.Current.Level>90?90:0);
            PacketDispatcherPointers.HandleUpdateClassInfoPacket(0,&levelPacket);
            PacketDispatcherPointers.HandlePlayerStatsPacket(0,&stats);
            SendCharacter(player,checked((byte)selectedJob),90,value.Practice.MaxHealth,value.Practice.MaxHealth,10000,10000);
            var gaugePacket=new ActorGaugePacket{ClassJobId=checked((byte)selectedJob)};
            PacketDispatcherPointers.HandleActorGaugePacket(gauge,&gaugePacket);RecastTimes.ClearAll();
            if(!ui->PlayerState.ClassJobLevels.SequenceEqual(saved.Levels)||!ui->PlayerState.ClassJobExperience.SequenceEqual(saved.Experience))
                throw new InvalidOperationException("Actual DSR projection changed a recorded class level or experience.");
            if(ValidateActualDsr() is{} reason)throw new InvalidOperationException(reason);
        }
        catch(Exception error)
        {
            lastRejection=failure="Actual DSR activation stopped: "+error.Message;
            try{Restore();}catch(Exception restore){failure=lastRejection+"; restoration outstanding: "+restore.Message;throw new InvalidOperationException(failure,error);}
            throw new InvalidOperationException(lastRejection+"; original ready state restored.",error);
        }
    }
    private static bool NoAttributeConsumables(BattleChara* player)
    {
        foreach(var status in player->StatusManager.Status)if(status.StatusId is 48 or 49)return false;
        return true;
    }
    internal static bool MatchesPracticeMedicine(SimPlayer? owner, uint entity, StatusSlot actual)
    {
        if (owner is not { IsActive: true, Dead: false } || owner.EntityId != entity || actual.SourceEntityId != entity ||
            actual.StatusId != CombatMedicineProfile.StatusId || actual.RemainingTime is not (> 0 and <= 30.1f))
            return false;
        return owner.FindStatus(actual.StatusId, owner.GameObjectId) is
            { IsPracticeMedicine: true, IsActive: true, Hidden: false, RoomObservation: false, Slot: >= 0,
                RemainingTime: > 0 and <= 30.1f } status && status.Stacks == actual.Param;
    }

    private static bool ValidPracticeConsumables(BattleChara* player)
    {
        bool found = false;
        foreach (var status in player->StatusManager.Status)
        {
            if (status.StatusId is not (48 or 49)) continue;
            if (found || !MatchesPracticeMedicine(Plugin.Game?.Player, player->EntityId,
                new(status.StatusId, status.Param, status.RemainingTime, status.SourceObject.ObjectId))) return false;
            found = true;
        }
        return true;
    }
    private string? ValidateActualDsr()
    {
        if(!Plugin.Framework.IsInFrameworkUpdateThread||ZoneControl.Current?.IsContained!=true||saved==null||actualDsr==null||actualDsrCapture==null)
            return "Actual DSR ownership is unavailable.";
        var player=(BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address??0);var ui=UIState.Instance();var gauge=JobGaugeManager.Instance();
        var p=actualDsr.Practice;
        if(player==null||ui==null||gauge==null||gauge->CurrentGauge==null||(nint)player!=saved.Player||player->EntityId!=saved.Entity||
            ui->PlayerState.EntityId!=saved.Entity||ui->PlayerState.ContentId!=actualDsrCapture.ContentId||player->ClassJob!=p.JobId||player->Level!=90||
            ui->PlayerState.CurrentClassJobId!=p.JobId||ui->PlayerState.CurrentLevel!=actualDsrCapture.Current.Level||
            ui->PlayerState.SyncedLevel!=(actualDsrCapture.Current.Level>90?90:0)||ui->PlayerState.IsLevelSynced!=(actualDsrCapture.Current.Level>90)||
            gauge->ClassJobId!=p.JobId||player->MaxHealth!=(BattleCharaProxy.LocalPlayer.ExpectedVitalMaximum??EncounterMaxHealth??p.MaxHealth)||player->MaxMana!=p.MaxMana||!ValidPracticeConsumables(player))
            return "Actual DSR identity, synced level, vital maximum or consumable state changed.";
        foreach(var (stat,value) in actualDsr.NativeAttributes)
            if(ui->PlayerState.Attributes[(int)stat]!=value)return "Actual DSR native attributes differ from the selected calculation.";
        if(actualDsr.ConfiguredPartyJobs is{} selectedParty)
        {
            try { if(actualDsrParty==null||!selectedParty.SequenceEqual(actualDsrParty()))return "Configured practice party changed; restore and select its attributes again."; }
            catch(Exception error) { return "Configured practice party is unavailable: "+error.Message; }
        }
        return ValidateActualDsrEquipment();
    }
    private string? ValidateActualDsrEquipment()
    {
        try
        {
            if(actualDsrCapture==null||CombatEquipmentReader.ReadIdentity()!=actualDsrCapture.EquipmentIdentity)return "Actual DSR equipment changed.";
            var current=new PracticeWeaponNativeMemory().Read();var expected=actualDsrWeapon;
            return expected!=null&&PracticeWeaponCacheSession.SameIdentity(expected,current)&&expected.Main.Same(current.Main)&&expected.Off.Same(current.Off)&&expected.ValidMask==current.ValidMask
                ?null:"Actual DSR native weapon cache changed.";
        }
        catch(Exception e){return "Actual DSR equipment observation failed: "+e.Message;}
    }
}
