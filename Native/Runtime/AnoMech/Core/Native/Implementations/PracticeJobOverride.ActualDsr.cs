#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations.Pointers;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Gauge;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using BaseParam = Lumina.Excel.Sheets.BaseParam;

namespace AnoMech.Core.Native.Implementations;

internal sealed unsafe partial class PracticeJobOverride
{
    private CombatActualDsrProfile? actualDsr;
    private CombatAttributeObservation? actualDsrCapture;
    private PracticeWeaponFrame? actualDsrWeapon;
    private Func<IReadOnlyList<uint>>? actualDsrParty;
    private (SimStatus Grant, long Revision, int Slot, float Remaining, float Frame)? lastDsrMedicine;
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
            ui->PlayerState.ClassJobLevels[index]!=capture.Current.Level||
            capture.EquipmentIdentity.Length!=64||CombatEquipmentReader.ReadIdentity()!=capture.EquipmentIdentity)
            throw new InvalidOperationException("Actual captured job, equipment, recorded level or consumable state changed before activation.");
        if(PendingInputRejection(player->CastInfo.IsCasting,manager->ActionQueued,manager->AnimationLock,
            manager->CastActionId!=0&&manager->CastTimeTotal>manager->CastTimeElapsed,manager->AreaTargetingActionId!=0,
            manager->LastUsedActionSequence,manager->LastHandledActionSequence) is{} pending)throw new InvalidOperationException(pending);
        var inn = ZoneControl.Current.EntryConsumables;
        foreach(var status in player->StatusManager.Status)
        {
            if(status.StatusId==0 || CombatAttributeReader.NonCombatStatus(status.StatusId,status.Param)) continue;
            if (status.StatusId is 48 or 49 &&
                inn?.Matches(player->EntityId, status.StatusId, status.Param, status.SourceObject.ObjectId) == true &&
                capture.ObservedStatuses?.Any(s => s.Id == status.StatusId && s.Parameter == status.Param) == true) continue;
            throw new InvalidOperationException($"Resolve active status {status.StatusId} (parameter={status.Param}) before selecting actual DSR attributes.");
        }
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
            SendCharacter(player,checked((byte)selectedJob),90,value.Practice.MaxHealth,value.Practice.MaxHealth,10000,10000,inn);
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
    internal string? ValidatePracticeConsumables(SimPlayer? owner, uint entity, ReadOnlySpan<Status> statuses, float frameSeconds)
    {
        var previous = lastDsrMedicine;
        lastDsrMedicine = null;
        var slot = -1;
        for (var i = 0; i < statuses.Length; ++i)
        {
            if (statuses[i].StatusId == 48) return "Actual DSR gained a food status.";
            if (statuses[i].StatusId != CombatMedicineProfile.StatusId) continue;
            if (slot >= 0) return "Actual DSR has duplicate medicine statuses.";
            slot = i;
        }
        if (slot < 0) return null;
        ref readonly var actual = ref statuses[slot];
        if (owner is not { IsActive: true, Dead: false } || owner.EntityId != entity || actual.SourceObject.ObjectId != entity)
            return "Actual DSR medicine owner or source changed.";
        if (owner.FindStatus(actual.StatusId, owner.GameObjectId) is not
            { IsPracticeMedicine: true, IsActive: true, Hidden: false, RoomObservation: false, Slot: >= 0,
                RemainingTime: > 0 and <= 30.1f } grant || grant.Stacks != actual.Param)
            return $"Actual DSR medicine has no matching local grant (param={actual.Param}, native={actual.RemainingTime:F4}s).";
        var remaining = actual.RemainingTime;
        if (!float.IsFinite(remaining) || remaining > 30.1f || !float.IsFinite(frameSeconds) || frameSeconds < 0)
            return $"Actual DSR medicine timer is invalid (native={remaining:F4}s, frame={frameSeconds:F4}s).";

        // The guard runs before Game.Tick. Only a previously observed, still-owned countdown
        // can cross zero here. A status-list refresh can also resync it to the simulation clock.
        if (remaining <= 0)
        {
            const float clockTolerance = .001f;
            if (previous is not { } prior || !ReferenceEquals(prior.Grant, grant) || prior.Revision != grant.Revision ||
                prior.Slot != slot ||
                Math.Min(prior.Remaining, grant.RemainingTime) - remaining > Math.Max(prior.Frame, frameSeconds) + clockTolerance)
                return $"Actual DSR medicine timer changed unexpectedly (native={remaining:F4}s, model={grant.RemainingTime:F4}s, previous={previous?.Remaining:F4}s, frame={frameSeconds:F4}s).";
            if (prior.Remaining > 0)
                DiagnosticLog.Info($"[DsrMedicine] Native timer reached expiry before the model tick (native={remaining:F4}s, model={grant.RemainingTime:F4}s, previous={prior.Remaining:F4}s, frame={frameSeconds:F4}s).");
        }
        lastDsrMedicine = (grant, grant.Revision, slot, remaining, frameSeconds);
        return null;
    }

    private string? ValidateActualDsr()
    {
        if(!Plugin.Framework.IsInFrameworkUpdateThread||ZoneControl.Current?.IsContained!=true||saved==null||actualDsr==null||actualDsrCapture==null)
            return "Actual DSR ownership is unavailable.";
        var player=(BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address??0);var ui=UIState.Instance();var gauge=JobGaugeManager.Instance();
        var p=actualDsr.Practice;
        if(player==null||ui==null||gauge==null||gauge->CurrentGauge==null||(nint)player!=saved.Player||player->EntityId!=saved.Entity||
            ui->PlayerState.EntityId!=saved.Entity||ui->PlayerState.ContentId!=actualDsrCapture.ContentId)
            return "Actual DSR player or gauge identity changed.";
        if(player->ClassJob!=p.JobId||ui->PlayerState.CurrentClassJobId!=p.JobId||gauge->ClassJobId!=p.JobId)
            return "Actual DSR character, player state or gauge job changed.";
        if(player->Level!=90||ui->PlayerState.CurrentLevel!=actualDsrCapture.Current.Level||
            ui->PlayerState.SyncedLevel!=(actualDsrCapture.Current.Level>90?90:0)||ui->PlayerState.IsLevelSynced!=(actualDsrCapture.Current.Level>90))
            return "Actual DSR level or level sync changed.";
        var expectedHp = BattleCharaProxy.LocalPlayer.ExpectedVitalMaximum ?? EncounterMaxHealth ?? p.MaxHealth;
        if (player->MaxHealth != expectedHp || player->MaxMana != p.MaxMana)
            return $"Actual DSR vital maxima changed (HP={player->MaxHealth}/{expectedHp}, MP={player->MaxMana}/{p.MaxMana}).";
        var framework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance();
        if (ValidatePracticeConsumables(Plugin.Game?.Player, player->EntityId, player->StatusManager.Status,
            framework == null ? 0 : framework->FrameDeltaTime) is { } drift) return drift;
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
