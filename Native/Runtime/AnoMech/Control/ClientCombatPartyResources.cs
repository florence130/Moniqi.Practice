#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private CombatPartyResourceRouter partyResources=new();
    internal CombatPartyResourceRouter RoomResources => partyResources;
    private readonly HashSet<CombatJobModelBridge> partyResourceModels=[];
    private string? partyResourceFailure;
    private int partyResourceObserved;
    private void SubscribePartyResourceModel(CombatJobModelBridge model)
    {
        if(partyResourceModels.Add(model))model.ActionConfirmed+=QueuePartyAction;
    }
    private void QueuePartyAction(CombatJobConfirmedAction action)
    {
        try
        {
            ObservePlayerNativeConfirmation(action);
            partyResources.Enqueue(action,game.World.Events.Elapsed);
            if (RoomCombatHost || RoomCombatPeer) Plugin.Multiplayer?.ReportPartyAction(action);
        }
        catch(Exception error){partyResourceFailure=error.Message;}
    }
    private void TickPartyResources(double now)
    {
        if(transport is not{Ready:true})return;
        var models=liveJobModels.Where(p=>!p.Key.Dead&&!p.Value.Faulted).Select(p=>p.Value).ToList();
        if(playerModel is{Faulted:false}&&playerModelActor is{Dead:false})models.Add(playerModel);
        foreach(var model in models)SubscribePartyResourceModel(model);
        try
        {
            partyResources.Deliver(now, models, transport, (_, action) => ModelActionMetadata(action), model =>
            {
                partyResourceObserved++;
                if (ReferenceEquals(model, playerModel)) SynchronizePlayerModel();
            });
        }
        catch(Exception error){partyResourceFailure=error.Message;}
    }
    private void ClearPartyResources()
    {
        foreach(var model in partyResourceModels)model.ActionConfirmed-=QueuePartyAction;
        partyResourceModels.Clear();partyResources=new();partyResourceFailure=null;partyResourceObserved=0;
    }
}
