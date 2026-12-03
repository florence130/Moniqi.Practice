#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private IPreparedPlayerActionResponse PreparePlayerAdloquium(PlayerAction action)
    {
        if(adloquiumResponses.TryGetValue(action.SourceSequence,out var retained))
            return retained.Target==action.TargetId?retained.Response:new RetainedPeriodic(PlayerActionResponseDisposition.Owned);
        IPreparedPlayerActionResponse Refuse(string reason)
        {
            Retain(new(Guid.NewGuid(),"unsupported",reason,ActionId:185,SourceEntityId:game.Player?.EntityId??0));
            var refused=new RejectedAdloquiumResponse();
            if(action.SourceSequence!=0&&adloquiumResponses.Count<CombatResolutionService.MaximumExecutions)
                adloquiumResponses.Add(action.SourceSequence,(action.TargetId,refused));
            return refused;
        }
        if(adloquium==null||transport==null||action.SourceSequence==0||adloquiumResponses.Count>=CombatResolutionService.MaximumExecutions||
            game.Player is not{Proxy:{ClassJob:28}} player||!TryPlayerNumericContext(player,out var numeric,out var selectedGlobals,out var job,out _)||job!=28||numeric==null)
            return Refuse("SCH90 confirmed numeric context and native input sequence are required for paired Adloquium.");
        var target=game.World.Party.AllMembers().OfType<SimPartyNpc>().FirstOrDefault(actor=>actor.GameObjectId.Id==action.TargetId);
        if(target==null||!KnownModifiers(player,target)||!transport.TryBind(player,out var source)||!transport.TryBind(target,out var recipient)||
            !Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().TryGetRow(185,out var row)||!row.IsPlayerAction||
            !row.ClassJobCategory.Value.SCH||row.ClassJobLevel>90||row.CastType!=1||row.EffectRange!=0)
            return Refuse("Adloquium currently requires an owned NPC recipient and reviewed unmodified SCH90 context.");
        var request=new CombatResolutionRequest(Guid.NewGuid(),source!,recipient!,185,numeric,selectedGlobals,
            CombatResolutionFormula.Level90DirectHealing,new(true,"Explicit ordinary noncritical SCH90; paired versioned Adloquium barrier"),
            new(185,0,0,0,0,"Installed CN Adloquium and actual resolved player SourceSequence"),
            new(row.CanTargetAlly,Range(row.RowId,row.Range),"Installed CN Action permissions and range"),
            SourceSequence:action.SourceSequence,ExclusiveResponseOwnership:true);
        var service=adloquium;var plan=service.Prepare(request,out var quoted);
        if(plan==null)return Refuse(quoted.Healing.Reason);
        var response=WithPlayerMana(action,new PreparedAdloquium(()=>
        {
            var result=service.Apply(plan);Retain(result.Healing);
            if(adloquiumResults.Count==64)adloquiumResults.Dequeue();
            adloquiumResults.Enqueue(new{action.SourceSequence,action.TargetId,Profile=CombatAdloquiumService.Profile,Result=result});
            return result.Applied?PlayerActionResponseDisposition.Owned:PlayerActionResponseDisposition.Uncertain;
        }),()=>
        {
            if(service.IsCurrent(plan,out var reason))return true;
            Retain(new(plan.Request.ExecutionId,"stale",reason,ActionId:185,SourceEntityId:source!.EntityId,TargetEntityId:recipient!.EntityId));
            return false;
        });
        adloquiumResponses.Add(action.SourceSequence,(action.TargetId,response));return response;
    }

    private sealed class PreparedAdloquium(Func<PlayerActionResponseDisposition> apply):IPreparedPlayerActionResponse
    {
        private PlayerActionResponseDisposition? result;
        public PlayerActionResponseDisposition Commit()
        {
            if(result is{} retained)return retained;
            result=PlayerActionResponseDisposition.Uncertain;
            return (result=apply()).Value;
        }
    }
    private sealed class RejectedAdloquiumResponse:IPreparedPlayerActionResponse
    {
        private bool acknowledged;
        public PlayerActionResponseDisposition Commit()
        {
            if(acknowledged)return PlayerActionResponseDisposition.Owned;
            acknowledged=true;return PlayerActionResponseDisposition.Fallback;
        }
    }
}
