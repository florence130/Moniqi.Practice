#nullable enable
using System;using System.Linq;using System.Collections.Generic;using AnoMech.Core.Native.Interfaces;using FFXIVClientStructs.FFXIV.Client.Game.Character;
namespace AnoMech.Core.Native.Implementations;
internal sealed unsafe partial class BattleCharaProxy:ICombatVitalState
{
    private readonly CombatNativeVitalLease vitalLease=new();private object? vitalWorld,vitalRun;private byte vitalJob,vitalLevel;
    private static readonly HashSet<BattleCharaProxy> vitalContexts=[];
    internal uint? ExpectedVitalMaximum=>vitalLease.Active?vitalLease.ExpectedMaximum:null;
    internal static bool VitalContextsPending=>vitalContexts.Count>0;
    internal static object CaptureVitalContexts()=>vitalContexts.Select(p=>new{p.Slot,p.vitalLease.Active,p.vitalLease.Identity,p.vitalLease.BaselineMaximum,p.vitalLease.ExpectedMaximum,p.vitalLease.Failure}).ToArray();
    internal static string? ValidateVitalContexts()
    {
        foreach(var p in vitalContexts)
        {
            var actor=p.Ptr;
            if(actor==null)return "A registered vital actor disappeared before retiring its lease.";
            if(!ReferenceEquals(p.vitalWorld,Plugin.Game?.World)||!ReferenceEquals(p.vitalRun,Plugin.Game?.CombatSession??Plugin.Game?.LastRun)||actor->ClassJob!=p.vitalJob||actor->Level!=p.vitalLevel)return "Vital run, actor job or level identity changed.";
            if(p.vitalLease.Validate(actor->EntityId,actor->GetGameObjectId().Id,actor->MaxHealth) is{} failure)return failure;
        }
        return null;
    }
    public bool TryWriteVitalState(CombatVitalWrite write,IReadOnlyList<StatusSlot> statuses,uint mana,byte shield,out string reason)
    {
        reason="Vital transition requires a contained practice instance on its Framework thread.";
        if(!Plugin.Framework.IsInFrameworkUpdateThread||ZoneControl.Current?.IsContained!=true||Plugin.Game?.World.Map.IsInInstance!=true)return false;
        reason="Vital receiver identity, mana or status capacity changed.";
        var actor=Ptr;if(actor==null||actor->EntityId!=write.Identity.EntityId||actor->GetGameObjectId().Id!=write.Identity.GameObjectId||actor->Mana!=mana||statuses.Count!=60)return false;
        if (write.Cap is { } cap && !statuses.Any(s => s.StatusId == cap.StatusId &&
            s.SourceEntityId == cap.SourceEntityId && s.RemainingTime > 0)) return false;
        var game=Plugin.Game;var run=game.CombatSession??(write.Retirement?game.LastRun:null);
        reason="Vital lease belongs to another run, job or level.";
        if(vitalLease.Active&&(!ReferenceEquals(vitalWorld,game.World)||!ReferenceEquals(vitalRun,run)||actor->ClassJob!=vitalJob||actor->Level!=vitalLevel))return false;
        if(!write.Retirement)
        {
            reason="Vital application requires an active practice run.";
            if(run==null||run.Ended)return false;
            var manager=CharacterManager.Instance();
            var source=write.SourceEntityId==actor->EntityId?actor:manager==null?null:manager->LookupBattleCharaByEntityId(write.SourceEntityId);
            reason="Vital provider identity, job or level no longer matches the accepted action.";
            if(source==null||source->EntityId!=write.SourceEntityId||source->GetGameObjectId().Id!=write.SourceGameObjectId||source->ClassJob!=write.SourceJob||source->Level!=write.SourceLevel)return false;
        }
        if(Slot<0)
        {
            if(PracticeJobOverride.Current is {} practice)
            {
                if(practice.VitalMaximumPreflight(write.BaselineMaximum,write.ExpectedMaximum) is{} rejection){reason=rejection;return false;}
            }
            else
            {
                // Unsynced practice uses the player's actual job. Only its live model may open a lease.
                // Retirement still checks the original run and actor as the model shuts down.
                reason="Vital receiver is not the current unsynced practice player.";
                if(!ReferenceEquals(this,LocalPlayer)||actor->Level!=100||game.Player?.EntityId!=actor->EntityId||
                    game.Player.GameObjectId.Id!=write.Identity.GameObjectId||(!write.Retirement&&game.PartyCombat==null))return false;
            }
        }
        if(!vitalLease.Prepare(write,actor->EntityId,actor->GetGameObjectId().Id,actor->Health,actor->MaxHealth,out reason))return false;
        vitalWorld??=game.World;vitalRun??=run;vitalJob=actor->ClassJob;vitalLevel=actor->Level;vitalContexts.Add(this);
        try
        {
            ReceiveStatusListCore(statuses,write.Health,mana,shield,write.Maximum);
            var after=Ptr;
            if(after==null||after!=actor||after->Mana!=mana||after->ShieldValue!=shield||!vitalLease.Commit(write,after->EntityId,after->GetGameObjectId().Id,after->Health,after->MaxHealth,out reason))
            {vitalLease.MarkUncertain("Vital packet failed native identity, HP/MaxHP/MP or shield HUD readback.");reason=vitalLease.Failure!;return false;}
            if(!vitalLease.Active){vitalContexts.Remove(this);vitalWorld=vitalRun=null;}
            return true;
        }
        catch(Exception error){vitalLease.MarkUncertain("Vital packet stopped without replay: "+error.Message);reason=vitalLease.Failure!;return false;}
    }
}
