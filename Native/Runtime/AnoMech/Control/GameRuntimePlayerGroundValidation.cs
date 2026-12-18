#nullable enable
using System;
using System.Numerics;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Control;

public sealed partial class GameRuntimeControlAdapter
{
    private unsafe object ValidatePracticeJobGround(uint actionId)
    {
        if(!CanValidatePracticeJobSupport||!practiceJobSupportProbes.CanReserve(game.LastRun,actionId)||!PracticeJobInputIdle()||
            practiceJob.ConfirmedProfile is not{} profile||game.Player?.Proxy is not{Exists:true} player||
            combat?.PlayerGroundProbeAction(actionId) is not{} action||Natives.Data.Action(actionId) is not{TargetArea:true})
            throw new InvalidOperationException("A ready reviewed ground-healing placement and idle contained local source-owned run are required.");
        var manager=ActionManager.Instance();
        var native=(GameObject*)(Plugin.ObjectTable.LocalPlayer?.Address??0);
        if(manager==null||native==null||native->EntityId!=player.EntityId||native->GetGameObjectId().Id!=player.GameObjectId.Id||
            ActionManager.Addresses.GetActionStatus.Value==0||ActionManager.Addresses.UseActionLocation.Value==0)
            throw new InvalidOperationException("The exact local player and unchanged native location-action gates must be available.");
        var point=new Vector3(native->Position.X,native->Position.Y,native->Position.Z);
        if(!float.IsFinite(point.X)||!float.IsFinite(point.Y)||!float.IsFinite(point.Z))
            throw new InvalidOperationException("The native player ground position is not finite.");
        const ulong target=0xE0000000;
        var status=manager->GetActionStatus(ActionType.Action,actionId,target);
        if(status!=0)return new{profile.JobId,action.ActionId,action.Key,InputSubmitted=false,NativeGateStatus=status,
            Scope="Native ground status gate refused; no input or state override was submitted."};
        var before=manager->LastUsedActionSequence;
        practiceJobSupportProbes.Reserve(game.LastRun!,actionId);
        var accepted=manager->UseActionLocation(ActionType.Action,actionId,target,&point);
        return new{profile.JobId,profile.Level,action.ActionId,action.Key,SourceEntityId=player.EntityId,
            InputSubmitted=true,NativeRequestAccepted=accepted,SequenceBefore=before,SequenceAfter=manager->LastUsedActionSequence,
            NativeGateStatus=status,GroundPosition=new{point.X,point.Y,point.Z},
            Scope="One explicit placement at the current native player position through original UseActionLocation checks. Sequence-matched confirmation and field effects require separate readback. No target-permission, position, resource or unlock override; no replay."};
    }
}
