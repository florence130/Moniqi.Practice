#nullable enable
using System;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations.Pointers;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Gauge;
using FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace AnoMech.Core.Native.Implementations;

internal sealed unsafe partial class PracticeJobOverride
{
    private CombatMnk100Context? actualMnk100;
    private PracticeWeaponFrame? actualMnk100Weapon;
    internal bool OwnsActualMnk100=>changed&&actualMnk100!=null;
    internal CombatMnk100Context? ConfirmedMnk100
        =>changed&&actualMnk100!=null&&failure==null&&ValidateActualMnk100()==null?actualMnk100:null;

    internal bool CanApplyActualMnk100(out string reason)
    {
        reason="Select current-equipment MNK100 only in the idle ready local world, after restoring any previous profile.";
        if(!Plugin.Framework.IsInFrameworkUpdateThread||!readyContained()||ZoneControl.Current?.IsContained!=true||changed||failure!=null||
            BattleCharaProxy.VitalContextsPending||BattleCharaProxy.EffectContextsPending)return false;
        if(Current!=null&&!ReferenceEquals(Current,this)&&Current.RestorationBlockedReason()!=null)return false;
        var native=(BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address??0);
        var ui=UIState.Instance();var gauge=JobGaugeManager.Instance();var manager=ActionManager.Instance();
        if(native==null||ui==null||gauge==null||manager==null||gauge->CurrentGauge==null||gauge->ClassJobId!=20||native->Health==0||
            native->EntityId!=ui->PlayerState.EntityId||native->ClassJob!=20||native->Level!=100||ui->PlayerState.CurrentClassJobId!=20||
            ui->PlayerState.CurrentLevel!=100||ui->PlayerState.SyncedLevel!=0||ui->PlayerState.IsLevelSynced)return false;
        if(PendingInputRejection(native->CastInfo.IsCasting,manager->ActionQueued,manager->AnimationLock,
            manager->CastActionId!=0&&manager->CastTimeTotal>manager->CastTimeElapsed,manager->AreaTargetingActionId!=0,
            manager->LastUsedActionSequence,manager->LastHandledActionSequence) is{} pending){reason=pending;return false;}
        if(PacketDispatcherPointers.HandleActorGaugePacket==null||PacketDispatcherPointers.HandlePlayerStatsPacket==null||
            PacketDispatcherPointers.HandleUpdateClassInfoPacket==null||PacketDispatcherPointers.HandleStatusEffectListDoublePacket==null||
            PacketDispatcherPointers.HandleUpdateRecastTimesPacket==null){reason="MNK100 restoration entries are unavailable.";return false;}
        if(!TryIndex(20,ui->PlayerState.ClassJobLevels.Length,out var index)||ui->PlayerState.ClassJobLevels[index]!=100)
        {reason="The actual recorded MNK level must be100; no learned or account state is projected.";return false;}
        if(!new CombatMnk100Reader().TryReadContained(out _,out reason))return false;
        try
        {
            var frame=new PracticeWeaponNativeMemory().Read();
            if((frame.ValidMask&1)==0||frame.Main.WeaponRange is 0 or >100){reason="Current real MNK weapon cache/range is not ready.";return false;}
        }
        catch(Exception error){reason=error.Message;return false;}
        reason="Current equipped MNK100, original restoration snapshot and real learned/native input gates; no90 weapon or attributes are substituted.";
        return true;
    }

    internal void ApplyActualMnk100()
    {
        if(!CanApplyActualMnk100(out var reason))throw new InvalidOperationException(reason);
        if(!new CombatMnk100Reader().TryReadContained(out var context,out reason)||context==null)throw new InvalidOperationException(reason);
        var native=(BattleChara*)Plugin.ObjectTable.LocalPlayer!.Address;
        var frame=new PracticeWeaponNativeMemory().Read().Freeze();
        var snapshot=Capture(native,&UIState.Instance()->PlayerState);
        if(frame.Entity!=context.Stats.EntityId||frame.Player!=(nint)native)throw new InvalidOperationException("MNK100 owner changed before capture commit.");
        saved=snapshot;actualMnk100=context;actualMnk100Weapon=frame;selectedJob=20;Current=this;changed=true;restoreIssued=false;lastRejection=null;
        try
        {
            if(ValidateActualMnk100() is{} drift)throw new InvalidOperationException(drift);
            var packet=new ActorGaugePacket{ClassJobId=20};
            PacketDispatcherPointers.HandleActorGaugePacket(JobGaugeManager.Instance(),&packet);
            RecastTimes.ClearAll();
            if(ValidateActualMnk100() is{} changedOwner)throw new InvalidOperationException(changedOwner);
        }
        catch(Exception error)
        {
            lastRejection=failure="MNK100 activation stopped: "+error.Message;
            Restore();
            throw new InvalidOperationException(lastRejection+"; original ready state restored.",error);
        }
    }

    private string? ValidateActualMnk100()
    {
        if(!Plugin.Framework.IsInFrameworkUpdateThread||ZoneControl.Current?.IsContained!=true||saved==null||actualMnk100==null)
            return "Actual MNK100 ownership is unavailable.";
        var player=Plugin.ObjectTable.LocalPlayer;var ui=UIState.Instance();var gauge=JobGaugeManager.Instance();
        if(player==null||player.Address!=saved.Player||player.EntityId!=saved.Entity||player.ClassJob.RowId!=20||player.Level!=100||
            ui==null||ui->PlayerState.EntityId!=saved.Entity||ui->PlayerState.CurrentClassJobId!=20||ui->PlayerState.CurrentLevel!=100||
            ui->PlayerState.IsLevelSynced||ui->PlayerState.SyncedLevel!=0||gauge==null||gauge->CurrentGauge==null||gauge->ClassJobId!=20)
            return "Actual MNK100 actor, player-state or gauge identity changed.";
        if(!new CombatStatsReader().TryRead(out var current,out var reason)||current==null||!CombatMnk100Profile.SameCurrentInputs(actualMnk100,current))
            return "Actual MNK100 attributes/equipment changed: "+reason;
        var native=(BattleChara*)player.Address;
        if(native->MaxHealth!=saved.MaximumHealth||native->MaxMana!=saved.MaximumMana)return "Actual MNK100 vital maxima changed.";
        return ValidateActualMnk100Weapon();
    }

    private string? ValidateActualMnk100Weapon()
    {
        try
        {
            var current=new PracticeWeaponNativeMemory().Read();var expected=actualMnk100Weapon;
            return expected!=null&&PracticeWeaponCacheSession.SameIdentity(expected,current)&&expected.Main.Same(current.Main)&&
                expected.Off.Same(current.Off)&&expected.ValidMask==current.ValidMask?null:"Actual MNK100 equipped inventory/cache identity changed.";
        }
        catch(Exception error){return "Actual MNK100 weapon observation failed: "+error.Message;}
    }
}
