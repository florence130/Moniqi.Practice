#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Combat;

public interface ICombatDancePartnerTransport
{
    void SynchronizeDancePartner(CombatActorToken source,CombatActorToken? partner);
    void ClearDancePartner(CombatActorToken source);
    bool ConfirmedDancePartnerCurrent(CombatActorToken source,CombatActorToken partner)=>false;
}

public sealed partial class OwnedWorldCombatTransport:ICombatDancePartnerTransport
{
    private sealed record NativeDancePartner(CombatActorToken Partner,SimStatus Closed,SimStatus PartnerStatus);
    private readonly Dictionary<CombatActorToken,NativeDancePartner> dancePartners=[];
    public void SynchronizeDancePartner(CombatActorToken source,CombatActorToken? partner)
    {
        if(dancePartners.TryGetValue(source,out var prior)&&prior.Partner==partner&&prior.Closed.IsActive&&prior.PartnerStatus.IsActive&&
            TryRead(source,out _,out _)&&TryRead(partner!,out _,out _))return;
        if(partner==null){ClearDancePartner(source);return;}
        var caster=Get(source).Actor;var recipient=Get(partner).Actor;
        if(Get(source).Proxy.ClassJob!=38||caster is not ISimPartyMember||source==partner||recipient is not ISimPartyMember)
            throw new InvalidOperationException("The dance partner must be another owned party member of the confirmed Dancer.");
        ClearDancePartner(source);
        var closed=caster.AddStatus(1823,0,1,true,caster.GameObjectId,broadcastAddEvent:false);
        var linked=recipient.AddStatus(1824,0,1,true,caster.GameObjectId,broadcastAddEvent:false);
        if(closed==null||linked==null)
        {
            closed?.Despawn();linked?.Despawn();
            throw new InvalidOperationException("The native confirmed dance-partner statuses could not both be registered.");
        }
        dancePartners.Add(source,new(partner,closed,linked));
    }
    public bool ConfirmedDancePartnerCurrent(CombatActorToken source,CombatActorToken partner)
    {
        if(!dancePartners.TryGetValue(source,out var link)||link.Partner!=partner||!link.Closed.IsActive||!link.PartnerStatus.IsActive||!TryRead(source,out var caster,out _)||caster is not{Alive:true,PartyMember:true}||!TryRead(partner,out var recipient,out _)||recipient is not{Alive:true,PartyMember:true,Hostile:false})return false;
        bool Current(CombatActorToken token,SimStatus status){var b=Get(token);return ReferenceEquals(b.Actor.FindStatus(status.StatusId,Get(source).Actor.GameObjectId),status)&&b.Proxy is ICombatStatusReadback read&&read.ReadCombatStatuses() is{} rows&&rows.Count(r=>r.StatusId==status.StatusId&&r.SourceEntityId==source.EntityId)==1;}
        return Current(source,link.Closed)&&Current(partner,link.PartnerStatus);
    }
    public void ClearDancePartner(CombatActorToken source)
    {
        if(!dancePartners.Remove(source,out var prior))return;
        if(prior.Closed.IsActive)prior.Closed.Despawn();
        if(prior.PartnerStatus.IsActive)prior.PartnerStatus.Despawn();
    }
}
