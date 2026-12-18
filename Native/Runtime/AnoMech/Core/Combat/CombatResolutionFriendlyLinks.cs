#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Combat;

public interface ICombatFriendlyLinkTransport
{
    void ConfigureFriendlyLinkResources(IReadOnlyList<CombatFriendlyLinkRule> rules){}
    void SynchronizeFriendlyLink(CombatActorToken source,CombatFriendlyLinkRule rule,CombatActorToken target);
    void SynchronizeFriendlyLink(CombatActorToken source,CombatFriendlyLinkRule rule,CombatActorToken target,double? remaining)=>SynchronizeFriendlyLink(source,rule,target);
    bool FriendlyLinkSourcePresent(CombatActorToken source,CombatFriendlyLinkRule rule)=>false;
    void RetireFriendlyLinkRecipient(CombatActorToken source,string resource)=>ClearFriendlyLink(source,resource);
    bool FriendlyLinkPresent(CombatActorToken source,CombatFriendlyLinkRule rule,CombatActorToken target);
    void ClearFriendlyLink(CombatActorToken source,string resource);
}
public interface ICombatHostileStatusApplicationTransport
{
    bool HostileStatusApplied(CombatActorToken source,CombatActorToken target,string resource,ushort statusId);
}

public sealed partial class OwnedWorldCombatTransport:ICombatFriendlyLinkTransport,ICombatHostileStatusApplicationTransport
{
    private sealed record NativeFriendlyLink(CombatActorToken Target,CombatFriendlyLinkRule Rule,SimStatus SourceStatus,SimStatus RecipientStatus,SimStatus? StemTheFlow=null);
    private readonly Dictionary<(CombatActorToken Source,string Resource),NativeFriendlyLink> friendlyLinks=[];
    private readonly HashSet<(string Job,string Resource)> ownedFriendlyResources=[];
    public void ConfigureFriendlyLinkResources(IReadOnlyList<CombatFriendlyLinkRule> rules){foreach(var rule in rules){ownedFriendlyResources.Add((rule.Job,rule.Resource));ownedFriendlyResources.Add((rule.Job,rule.RecipientEffect));}}
    public void SynchronizeFriendlyLink(CombatActorToken source,CombatFriendlyLinkRule rule,CombatActorToken target)=>SynchronizeFriendlyLink(source,rule,target,null);
    public void SynchronizeFriendlyLink(CombatActorToken source,CombatFriendlyLinkRule rule,CombatActorToken target,double? remaining)
    {
        if(rule.TimedSourceResource&&(!double.IsFinite(remaining??0)||remaining is null or<=0))throw new InvalidOperationException("A timed link requires its original source resource remaining duration.");
        var duration=(float)(remaining??0);
        if(!IsFrameworkThread||!Ready||!TryRead(source,out var owner,out _)||owner is not{Alive:true,PartyMember:true,Hostile:false}||
            !TryRead(target,out var receiver,out _)||receiver is not{Alive:true,PartyMember:true,Hostile:false}||
            target==source&&!rule.AllowsSelf||!CombatJobCatalog.Jobs.Any(j=>j.Key==rule.Job&&j.JobId==Get(source).Proxy.ClassJob))
            throw new InvalidOperationException("A friendly link requires its live owned source job and selected party recipient.");
        if(FriendlyLinkPresent(source,rule,target))return;
        var key=(source,rule.Resource);friendlyLinks.TryGetValue(key,out var previous);
        var caster=Get(source).Actor;var selected=Get(target).Actor;
        var linked=selected.AddStatus(rule.RecipientStatusId,duration,1,true,caster.GameObjectId,broadcastAddEvent:false);
        var self=previous?.SourceStatus is{IsActive:true} existing?existing:caster.AddStatus(rule.SourceStatusId,duration,1,true,caster.GameObjectId,broadcastAddEvent:false);
        if(linked==null||self==null)
        {
            linked?.Despawn();if(self!=previous?.SourceStatus)self?.Despawn();
            throw new InvalidOperationException("Both confirmed friendly-link statuses could not be registered.");
        }
        friendlyLinks[key]=new(target,rule,self,linked);
        if(rule.TimedSourceResource){caster.FlushPendingStatuses();selected.FlushPendingStatuses();}
        if(previous!=null)
        {
            if(previous.StemTheFlow is {IsActive:true} priorFlow)priorFlow.Despawn();
            if(previous.RecipientStatus!=linked&&previous.RecipientStatus.IsActive)previous.RecipientStatus.Despawn();
            if(previous.SourceStatus!=self&&previous.SourceStatus.IsActive)previous.SourceStatus.Despawn();
        }
    }
    internal void ApplyNascentFlow(CombatActorToken source,CombatActorToken target)
    {
        var key=(source,"NASCENT_FLASH");
        if(!friendlyLinks.TryGetValue(key,out var link)||link.Target!=target||link.Rule.ActionId!=16464||
            link.StemTheFlow!=null||!FriendlyLinkPresent(source,link.Rule,target))return;
        // The first four seconds of the original eight-second link include an additional reduction.
        var duration=Math.Min(4f,link.RecipientStatus.RemainingTime-4f);
        if(!float.IsFinite(duration)||duration<=0)return;
        var recipient=Get(target).Actor;
        var flow=recipient.AddStatus(CombatDsrTankStatusRules.StemTheFlow,duration,1,true,Get(source).Actor.GameObjectId,broadcastAddEvent:false);
        if(flow==null)return;
        friendlyLinks[key]=link with {StemTheFlow=flow};
        recipient.FlushPendingStatuses();
    }
    private bool ConfirmedNascentStatus(CombatActorToken target,ushort sid,uint provider)
    {
        if(sid is not (1858 or CombatDsrTankStatusRules.StemTheFlow))return false;
        foreach(var (key,link) in friendlyLinks)
        {
            if(key.Source.EntityId!=provider||link.Target!=target||link.Rule.ActionId!=16464||!FriendlyLinkPresent(key.Source,link.Rule,target))continue;
            var status=sid==1858?link.RecipientStatus:link.StemTheFlow;
            return status is {IsActive:true}&&ReferenceEquals(status,Get(target).Actor.FindStatus(sid,Get(key.Source).Actor.GameObjectId))&&
                NativeFriendlyStatus(key.Source,target,sid);
        }
        return false;
    }
    public bool FriendlyLinkSourcePresent(CombatActorToken source,CombatFriendlyLinkRule rule)
        =>friendlyLinks.TryGetValue((source,rule.Resource),out var link)&&link.Rule==rule&&TryRead(source,out var owner,out _)&&owner is{Alive:true,PartyMember:true,Hostile:false}&&link.SourceStatus.IsActive&&NativeFriendlyStatus(source,source,rule.SourceStatusId)&&ReferenceEquals(Get(source).Actor.FindStatus(rule.SourceStatusId,Get(source).Actor.GameObjectId),link.SourceStatus);
    public void RetireFriendlyLinkRecipient(CombatActorToken source,string resource)
    {if(friendlyLinks.TryGetValue((source,resource),out var link)&&link.RecipientStatus.IsActive){if(link.StemTheFlow is {IsActive:true} flow)flow.Despawn();link.RecipientStatus.Despawn();if(Ready&&TryRead(link.Target,out _,out _))Get(link.Target).Actor.FlushPendingStatuses();}}
    public bool FriendlyLinkPresent(CombatActorToken source,CombatFriendlyLinkRule rule,CombatActorToken target)
    {
        return friendlyLinks.TryGetValue((source,rule.Resource),out var link)&&link.Rule==rule&&link.Target==target&&
            TryRead(source,out var owner,out _)&&owner is{Alive:true,PartyMember:true,Hostile:false}&&
            TryRead(target,out var receiver,out _)&&receiver is{Alive:true,PartyMember:true,Hostile:false}&&
            link.SourceStatus.IsActive&&link.RecipientStatus.IsActive&&
            (!rule.TimedSourceResource||NativeFriendlyStatus(source,source,rule.SourceStatusId)&&NativeFriendlyStatus(source,target,rule.RecipientStatusId))&&
            ReferenceEquals(Get(source).Actor.FindStatus(rule.SourceStatusId,Get(source).Actor.GameObjectId),link.SourceStatus)&&
            ReferenceEquals(Get(target).Actor.FindStatus(rule.RecipientStatusId,Get(source).Actor.GameObjectId),link.RecipientStatus);
    }
    private bool NativeFriendlyStatus(CombatActorToken source,CombatActorToken target,ushort status)=>Get(target).Proxy is ICombatStatusReadback read&&read.ReadCombatStatuses() is{} rows&&rows.Count(r=>r.StatusId==status)==1&&rows.Any(r=>r.StatusId==status&&r.SourceEntityId==source.EntityId);
    public void ClearFriendlyLink(CombatActorToken source,string resource)
    {
        if(!friendlyLinks.Remove((source,resource),out var link))return;
        if(link.StemTheFlow is {IsActive:true} flow)flow.Despawn();
        if(link.SourceStatus.IsActive)link.SourceStatus.Despawn();
        if(link.RecipientStatus.IsActive)link.RecipientStatus.Despawn();
    }
    public bool HostileStatusApplied(CombatActorToken source,CombatActorToken target,string resource,ushort statusId)
    {
        return TryRead(source,out var owner,out _)&&owner is{Alive:true}&&TryRead(target,out var actor,out _)&&actor is{Alive:true,Hostile:true}&&
            modelStatuses.TryGetValue((source,target,resource),out var status)&&status.Id==statusId&&status.Status.IsActive&&
            ReferenceEquals(Get(target).Actor.FindStatus(statusId,Get(source).Actor.GameObjectId),status.Status);
    }
}
