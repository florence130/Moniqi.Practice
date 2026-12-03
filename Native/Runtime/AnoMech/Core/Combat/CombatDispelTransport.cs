#nullable enable
using System;using System.Collections.Generic;using System.Linq;using AnoMech.Core.Native.Interfaces;using AnoMech.Core.SimObjects;
namespace AnoMech.Core.Combat;
public sealed record CombatDispelPlan(Guid ExecutionId,CombatActorToken Source,CombatActorToken Target,uint ActionId,ushort StatusId,ulong ProviderGameObjectId,long Revision);
public sealed record CombatConfirmedDispel(Guid ExecutionId,CombatActorToken Source,CombatActorToken Target,uint ActionId,ushort StatusId,ulong ProviderGameObjectId,long OriginalRevision,uint GlobalSequence);
public interface ICombatDispelTransport
{
    CombatDispelPlan? PrepareDispel(CombatActorToken source,CombatActorToken target,uint actionId,CombatDispelRules rules,out string reason);
    CombatConfirmedDispel CommitDispel(CombatDispelPlan plan,uint globalSequence);
    void AbandonDispel(CombatDispelPlan plan);
    event Action<CombatConfirmedDispel>? DispelConfirmed;
}
public sealed partial class OwnedWorldCombatTransport:ICombatDispelTransport
{
    private sealed record PendingDispel(CombatDispelPlan Plan,SimStatus Status,IReadOnlyList<CombatStatusReadback> Before,uint Health,uint Mana,byte? Shield);
    private readonly Dictionary<Guid,PendingDispel> pendingDispels=[];
    public event Action<CombatConfirmedDispel>? DispelConfirmed;
    public void AbandonDispel(CombatDispelPlan plan)=>pendingDispels.Remove(plan.ExecutionId);
    public CombatDispelPlan? PrepareDispel(CombatActorToken source,CombatActorToken target,uint actionId,CombatDispelRules rules,out string reason)
    {
        reason="Dispel native status readback or owned recipient is unavailable.";
        if(!rules.Rules.Any(r=>r.ActionId==actionId)||!IsFrameworkThread||!Ready||!TryRead(source,out var caster,out _)||caster is not{Alive:true}||!TryRead(target,out var actor,out _)||actor is not{Alive:true}||caster.Hostile!=actor.Hostile)return null;
        var binding=Get(target);if(binding.Proxy is not ICombatStatusReadback read||read.ReadCombatStatuses() is not{} rows)return null;
        if(rows.Any(s=>!rules.Known(s.StatusId))){reason="Unknown native status eligibility is preserved.";return null;}
        var native=rows.Where(s=>rules.Eligible(s.StatusId)).ToArray();var logical=binding.Actor.ActiveStatuses.Where(s=>!s.Hidden&&rules.Eligible(s.StatusId)).ToArray();
        if(native.Length==0&&logical.Length==0){reason="No reviewed removable detrimental effect is present.";return null;}
        if(native.Length>1||logical.Length>1){reason="Multiple removable effects are preserved: native selection priority is unreviewed.";return null;}
        if(native.Length!=1||logical.Length!=1){reason="Logical/native removable status identity is not confirmed.";return null;}
        var selected=logical[0];var provider=(selected.ShownSource??selected.SourceObject).ObjectId;
        if(native[0].StatusId!=selected.StatusId||native[0].SourceEntityId!=provider||native[0].Param!=selected.Stacks||!float.IsFinite(native[0].RemainingTime)||!float.IsFinite(selected.RemainingTime))
        {reason="Removable status provider, parameter or timer observation differs between logical and native state.";return null;}
        var plan=new CombatDispelPlan(Guid.NewGuid(),source,target,actionId,selected.StatusId,selected.SourceObject.Id,selected.Revision);
        pendingDispels.Add(plan.ExecutionId,new(plan,selected,rows.ToArray(),binding.Proxy.Health,binding.Proxy.Mana,(binding.Proxy as ICombatShieldReadback)?.ReadCombatShieldPercent()));
        reason="One exact source-qualified removable effect is prepared.";return plan;
    }
    private static bool SameDispelStatuses(IEnumerable<CombatStatusReadback> a,IEnumerable<CombatStatusReadback> b)=>a.Select(s=>(s.StatusId,s.Param,s.SourceEntityId)).OrderBy(s=>s).SequenceEqual(b.Select(s=>(s.StatusId,s.Param,s.SourceEntityId)).OrderBy(s=>s));
    public CombatConfirmedDispel CommitDispel(CombatDispelPlan plan,uint globalSequence)
    {
        if(!pendingDispels.Remove(plan.ExecutionId,out var pending)||!ReferenceEquals(plan,pending.Plan)||globalSequence==0)throw new InvalidOperationException("Dispel confirmation is unknown, changed or replayed.");
        var binding=Get(plan.Target);var status=pending.Status;
        if(!IsFrameworkThread||!Ready||!TryRead(plan.Source,out var source,out _)||source is not{Alive:true}||!TryRead(plan.Target,out var target,out _)||target is not{Alive:true}||
            !status.IsActive||status.Revision!=plan.Revision||!ReferenceEquals(binding.Actor.FindStatus(plan.StatusId,status.SourceObject),status)||binding.Proxy is not ICombatStatusReadback read||read.ReadCombatStatuses() is not{} before||
            !SameDispelStatuses(before,pending.Before)||binding.Proxy.Health!=pending.Health||binding.Proxy.Mana!=pending.Mana)
            throw new InvalidOperationException("Prepared dispel identity changed before status removal; no replay.");
        binding.Actor.RemoveStatus(status.StatusId,status.SourceObject);binding.Actor.FlushPendingStatuses();
        var provider=(status.ShownSource??status.SourceObject).ObjectId;
        var expected=pending.Before.Where(s=>s.StatusId!=plan.StatusId||s.SourceEntityId!=provider).ToArray();
        if(status.IsActive||status.LastLossReason!=Core.Game.StatusLossReason.Removed||read.ReadCombatStatuses() is not{} after||!SameDispelStatuses(after,expected)||binding.Proxy.Health!=pending.Health||binding.Proxy.Mana!=pending.Mana||
            (binding.Proxy as ICombatShieldReadback)?.ReadCombatShieldPercent()!=pending.Shield)
            throw new InvalidOperationException("Dispel status/HP/MP/shield readback failed after removal; no replay.");
        Confirm(plan.Target,globalSequence,0,pending.Health);
        if(binding.Proxy.Health!=pending.Health||binding.Proxy.Mana!=pending.Mana||read.ReadCombatStatuses() is not{} confirmed||!SameDispelStatuses(confirmed,expected))
            throw new InvalidOperationException("Final native dispel confirmation was not readable; no replay.");
        var receipt=new CombatConfirmedDispel(plan.ExecutionId,plan.Source,plan.Target,plan.ActionId,plan.StatusId,plan.ProviderGameObjectId,plan.Revision,globalSequence);
        DispelConfirmed?.Invoke(receipt);return receipt;
    }
}
