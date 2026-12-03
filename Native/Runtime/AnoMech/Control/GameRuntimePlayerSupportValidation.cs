#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Control;

public sealed partial class GameRuntimeControlAdapter
{
    internal static SimCharacter? SelectPracticeSupportRecipient(SimPlayer player,IEnumerable<SimCharacter> party,string targetId)
    {
        var recipient=string.IsNullOrEmpty(targetId)?player:party.SingleOrDefault(member=>Id(member)==targetId);
        return recipient is ISimPartyMember&&recipient.IsActive&&!recipient.Dead&&recipient.Proxy is{Exists:true,Health:>0}?recipient:null;
    }
    private unsafe object ValidatePracticeJobSupport(uint actionId,string targetId)
    {
        if(!CanValidatePracticeJobSupport||!practiceJobSupportProbes.CanReserve(game.LastRun,actionId)||!PracticeJobInputIdle()||practiceJob.ConfirmedProfile is not{} profile||
            game.Player is not{Proxy:{} player} actor||combat==null)
            throw new InvalidOperationException("An idle contained local run and confirmed source-owned player profile are required.");
        var party=game.World.Party.AllMembers().ToArray();
        var recipient=SelectPracticeSupportRecipient(actor,party,targetId);
        if(recipient==null&&!string.IsNullOrEmpty(targetId))
        {
            var nominated=party.Where(member=>Id(member)==targetId).Take(2).ToArray();
            if(nominated.Length==1)recipient=combat.PlayerResurrectionProbeRecipient(actionId,nominated[0]);
        }
        if(recipient==null||combat.PlayerSupportProbeAction(actionId,ReferenceEquals(actor,recipient)) is not{} action)
            throw new InvalidOperationException("One ready source support action requires its actual living recipient or its reviewed selected dead NPC for resurrection.");
        var manager=ActionManager.Instance();
        var native=(GameObject*)(Plugin.ObjectTable.LocalPlayer?.Address??0);
        var target=ReferenceEquals(actor,recipient)?native:(GameObject*)BattleCharaProxy.PtrAt(recipient.Proxy!.Slot);
        if(manager==null||native==null||native->EntityId!=player.EntityId||native->GetGameObjectId().Id!=player.GameObjectId.Id||
            target==null||target->EntityId!=recipient.EntityId||target->GetGameObjectId().Id!=recipient.GameObjectId.Id||target->DrawObject==null||
            ActionManager.Addresses.GetActionStatus.Value==0||ActionManager.Addresses.GetActionInRangeOrLoS.Value==0||
            ActionManager.Addresses.CanUseActionOnTarget.Value==0)
            throw new InvalidOperationException("The exact local player and unchanged native action gates must be available.");
        var status=manager->GetActionStatus(ActionType.Action,actionId,recipient.GameObjectId.Id);
        var range=ActionManager.GetActionInRangeOrLoS(actionId,native,target);
        var canTarget=ActionManager.CanUseActionOnTarget(actionId,target);
        if(status!=0||range!=0||!canTarget)
            return new{profile.JobId,action.ActionId,action.Key,InputSubmitted=false,NativeGateStatus=status,
                TargetEntityId=recipient.EntityId,NativeTargetCheck=range,NativeCanTarget=canTarget,Scope="Native support gate refused; no input or state override was submitted."};
        var before=manager->LastUsedActionSequence;
        practiceJobSupportProbes.Reserve(game.LastRun!,actionId);
        var accepted=manager->UseAction(ActionType.Action,actionId,recipient.GameObjectId.Id);
        return new{profile.JobId,profile.Level,action.ActionId,action.Key,TargetEntityId=recipient.EntityId,SourceEntityId=player.EntityId,
            InputSubmitted=true,NativeRequestAccepted=accepted,SequenceBefore=before,SequenceAfter=manager->LastUsedActionSequence,
            NativeGateStatus=status,NativeTargetCheck=range,NativeCanTarget=canTarget,
            Scope="One explicit attempt per action per run, through the unchanged native queue; sequence-matched confirmation and effect readback are required separately. No HP, resource, cooldown, position or unlock override; no automatic replay."};
    }
}
