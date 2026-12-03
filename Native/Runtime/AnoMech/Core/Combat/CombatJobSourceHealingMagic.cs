#nullable enable
using System;using System.Linq;
namespace AnoMech.Core.Combat;
public sealed partial class CombatJobModelBridge
{
    private CombatPartyBuffCoordinator? healingMagicWindows;
    private long healingMagicRevision=-1;
    private CombatPartyBuffCoordinator? receivedHealingWindows;
    private long receivedHealingRevision=-1;
    private readonly System.Collections.Generic.HashSet<CombatActorToken> receivedHealingTargets=[];
    private void ObserveReceivedHealing(double observedAt)
    {
        if(transport is not ICombatSourceHealingMagic reader)return;
        var statuses=CombatGroundEffectRules.Embedded.Rules.Where(r=>r.ReceivedHealingModifier!=null).Select(r=>(uint)r.RecipientStatus).Concat(CombatMaxHealthRules.Embedded.Rules.Where(r=>r.ReceivedHealingModifier!=null).Select(r=>(uint)r.StatusId)).Append((uint)CombatMantraRules.Embedded.Rule.StatusId).ToHashSet();
        statuses.UnionWith(CombatDsrRescueRules.Embedded.ReceivedHealing.Select(r => (uint)r.StatusId));
        receivedHealingWindows??=new(source.WorldId,source.Generation,statuses,new System.Collections.Generic.HashSet<uint>());
        foreach(var target in friendlyParty.Concat(friendlySequences.Values.SelectMany(r=>r)))receivedHealingTargets.Add(target);
        var current=receivedHealingTargets.Where(t=>transport.TryRead(t,out var alive,out _)&&alive is{Alive:true,Hostile:false}).ToArray();
        receivedHealingWindows.Observe(observedAt,current.SelectMany(reader.ReadReceivedHealingEffects).ToArray());
        if(receivedHealingRevision==receivedHealingWindows.Revision)return;
        dispatch(new{op="receivedHealing",id,windows=receivedHealingTargets.SelectMany(t=>receivedHealingWindows.ForRecipient(t,observedAt).Select(w=>new{statusId=w.StatusId,start=w.Start,end=w.End,target=t.InstanceId.ToString("N")})).ToArray()});
        receivedHealingRevision=receivedHealingWindows.Revision;
    }
    private void ObserveSourceHealingMagic(double observedAt)
    {
        if(transport is not ICombatSourceHealingMagic reader)return;
        var statuses=CombatPetCommandRules.Embedded.Rules.SelectMany(r=>r.Statuses??[]).Where(s=>s.HealingMagicModifier!=null).Select(s=>(uint)s.StatusId).ToHashSet();
        healingMagicWindows??=new(source.WorldId,source.Generation,statuses,new System.Collections.Generic.HashSet<uint>());
        var effects=transport.TryRead(source,out var alive,out _)&&alive is{Alive:true}?reader.ReadSourceHealingMagicEffects(source):[];
        healingMagicWindows.Observe(observedAt,effects);
        if(healingMagicRevision==healingMagicWindows.Revision)return;
        dispatch(new{op="sourceHealingMagic",id,windows=healingMagicWindows.ForRecipient(source,observedAt).Select(w=>new{statusId=w.StatusId,start=w.Start,end=w.End}).ToArray()});
        healingMagicRevision=healingMagicWindows.Revision;
    }
}
