#nullable enable
using System;using System.Linq;using System.Collections.Generic;using System.Text.Json;using System.IO;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
namespace AnoMech.Core.Combat;
public sealed record CombatMnkFeintRule(string Profile,string GameVersion,string SourceCommit,uint ActionId,ushort StatusId,int UnlockLevel,int MinimumOwnedLevel,int MaximumOwnedLevel,int Duration,int EnhancedUnlockLevel,int EnhancedDuration,int PhysicalNumerator,int MagicalNumerator,int Denominator);
public static class CombatMnkFeintRules
{
    public static readonly CombatMnkFeintRule Rule=Load();
    private static CombatMnkFeintRule Load()
    {
        using var stream=typeof(CombatMnkFeintRules).Assembly.GetManifestResourceStream("Moniqi.Combat.MnkFeint.json")??throw new InvalidDataException("Missing MNK Feint profile.");
        var rule=JsonSerializer.Deserialize<CombatMnkFeintRule>(stream)??throw new InvalidDataException("Invalid MNK Feint profile.");
        if(rule.Profile!="cn-2026.10.06-owned-mnk-feint-v1"||rule.GameVersion!="2026.10.06.0000.0000"||rule.SourceCommit!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7"||rule.ActionId!=7549||rule.StatusId!=1195||rule.UnlockLevel!=22||rule.MinimumOwnedLevel!=70||rule.MaximumOwnedLevel!=90||rule.Duration!=10||rule.EnhancedUnlockLevel!=98||rule.EnhancedDuration!=15||rule.PhysicalNumerator!=90||rule.MagicalNumerator!=95||rule.Denominator!=100)throw new InvalidDataException("Unreviewed MNK Feint profile.");
        return rule;
    }
}
public interface ICombatMnkFeintTransport
{
    void SynchronizeMnkFeintGrant(CombatActorToken provider,CombatActorToken? target,CombatJobConfirmedGrant? grant);
}
public sealed record CombatOutgoingDamageStageQuote(IReadOnlyList<IncomingDamageStage> Stages,Func<bool> IsCurrent);
public sealed partial class CombatJobModelBridge
{
    private CombatActorToken? feintTarget;
    private readonly HashSet<long> retiredFeintTargets=[];
    private void PrepareMnkFeintInput(CombatJobModelAction skill,IReadOnlyList<CombatActorToken> targets,bool healing)
    {
        if(!MnkEarthEnabled||skill.ActionId!=CombatMnkFeintRules.Rule.ActionId)return;
        if(healing||targets.Count!=1||targets[0]==source||!transport.TryRead(targets[0],out var enemy,out _)||enemy is not{Alive:true,Hostile:true,Targetable:true})throw new InvalidOperationException("Owned Feint requires one current hostile target.");
        feintTarget=targets[0];friendlyEffects["FEINT"]=targets.ToArray();
    }
    private void SynchronizeMnkFeintGrant()
    {
        if(!MnkEarthEnabled||transport is not ICombatMnkFeintTransport native)return;
        var grant=ConfirmedGrants().SingleOrDefault(g=>g.SourceKey=="FEINT");
        if(grant!=null&&(retiredFeintTargets.Contains(grant.Revision)||feintTarget!=null&&(!transport.TryRead(feintTarget,out var target,out _)||target is not{Alive:true,Hostile:true})))
        {
            retiredFeintTargets.Add(grant.Revision);friendlyEffects["FEINT"]=Array.Empty<CombatActorToken>();native.SynchronizeMnkFeintGrant(source,null,null);return;
        }
        native.SynchronizeMnkFeintGrant(source,feintTarget,grant);
    }
}
public sealed partial class OwnedWorldCombatTransport:ICombatMnkFeintTransport
{
    private sealed record FeintGrant(CombatActorToken Target,CombatJobConfirmedGrant Grant,SimStatus? OriginalStatus,long OriginalRevision);
    private readonly Dictionary<CombatActorToken,FeintGrant> feintGrants=[];
    public void SynchronizeMnkFeintGrant(CombatActorToken provider,CombatActorToken? target,CombatJobConfirmedGrant? grant)
    {
        if(grant==null){feintGrants.Remove(provider);return;}
        var rule=CombatMnkFeintRules.Rule;
        if(!mnkEarthSources.Contains(provider)||!TryRead(provider,out var owner,out _)||owner is not{Alive:true,Hostile:false}||Get(provider).Proxy.ClassJob!=20||target==null||
            !TryRead(target,out var enemy,out _)||enemy is not{Alive:true,Hostile:true}||grant.SourceKey!="FEINT"||grant.Scope!="self"||grant.Recipients.Count!=1||grant.Recipients[0]!=provider||grant.ActionId!=rule.ActionId||grant.StatusId!=rule.StatusId||grant.Stacks!=1||grant.SourceLevel<rule.MinimumOwnedLevel||(grant.SourceLevel>rule.MaximumOwnedLevel&&grant.SourceLevel!=100)||!double.IsFinite(grant.Remaining)||(grant.Remaining<=0||grant.Remaining>(grant.SourceLevel>=rule.EnhancedUnlockLevel?rule.EnhancedDuration:rule.Duration))||string.IsNullOrWhiteSpace(grant.Sequence)||grant.Revision<=0)
            throw new InvalidOperationException("Feint grant requires its reviewed owned provider, level and hostile input.");
        if(feintGrants.TryGetValue(provider,out var prior)&&prior.Grant.Sequence==grant.Sequence&&prior.Grant.Revision==grant.Revision)
        {
            if(prior.Target!=target||prior.Grant.ActionId!=grant.ActionId||prior.Grant.StatusId!=grant.StatusId||prior.Grant.SourceLevel!=grant.SourceLevel)throw new InvalidOperationException("A confirmed Feint grant changed its frozen source input.");
            feintGrants[provider]=prior with{Grant=prior.Grant with{Remaining=grant.Remaining}};return;
        }
        var original=modelStatuses.TryGetValue((provider,target,"FEINT"),out var tracked)?tracked.Status:null;
        feintGrants[provider]=new(target,grant with{Recipients=grant.Recipients.ToArray()},original,original?.Revision??-1);
    }
    public bool TryReadReviewedOutgoingDamageStages(CombatActorToken attacker,IncomingDamageType damageType,out CombatOutgoingDamageStageQuote? quote,out string reason)
    {
        quote=null;
        if(!ReadOutgoing(attacker,damageType,out var stages,out var fingerprint,out reason))return false;
        quote=new(stages,()=>ReadOutgoing(attacker,damageType,out _,out var current,out _)&&current==fingerprint);return true;
    }
    private bool ReadOutgoing(CombatActorToken attacker,IncomingDamageType damageType,out IReadOnlyList<IncomingDamageStage> stages,out string fingerprint,out string reason)
    {
        stages=Array.Empty<IncomingDamageStage>();fingerprint="";reason="Outgoing damage requires an exact current owned hostile source and complete native statuses.";
        if(!Enum.IsDefined(damageType)||!Ready||!IsFrameworkThread||!TryRead(attacker,out var actor,out _)||actor is not{Alive:true,Hostile:true}||Get(attacker).Proxy is not ICombatStatusReadback reader||reader.ReadCombatStatuses() is not{} native)return false;
        var logical=Get(attacker).Actor.ActiveStatuses.Where(s=>s.IsActive).ToArray();
        if(logical.Length!=native.Count||logical.Any(s=>s.StatusId!=1195)||native.Any(s=>s.StatusId!=1195)||logical.Length>1){reason="Unreviewed or conflicting hostile source status context.";return false;}
        if(logical.Length==0){stages=new[]{new IncomingDamageStage(IncomingDamageStageKind.Mitigation,1,1,"Explicit empty outgoing source context")};return true;}
        var status=logical[0];var matches=feintGrants.Where(p=>p.Value.Target==attacker&&ReferenceEquals(p.Value.OriginalStatus,status)&&p.Value.OriginalRevision==status.Revision&&modelStatuses.TryGetValue((p.Key,attacker,"FEINT"),out var tracked)&&ReferenceEquals(tracked.Status,status)).ToArray();
        if(matches.Length!=1){reason="Feint has no exact original confirmed provider grant.";return false;}
        var entry=matches[0];var provider=entry.Key;var grant=entry.Value.Grant;
        if(!mnkEarthSources.Contains(provider)||!TryRead(provider,out var owner,out _)||owner is not{Alive:true,Hostile:false}||Get(provider).Proxy.ClassJob!=20||status.SourceObject!=Get(provider).Actor.GameObjectId||status.Stacks!=1||(status.RemainingTime<=0||status.RemainingTime>(grant.SourceLevel>=98?15.001f:10.001f))||
            !ReferenceEquals(Get(attacker).Actor.FindStatus(1195,Get(provider).Actor.GameObjectId),status)||native.Count(s=>s.SourceEntityId==provider.EntityId&&s.Param==1&&float.IsFinite(s.RemainingTime)&&s.RemainingTime>0&&Math.Abs(s.RemainingTime-status.RemainingTime)<.2)!=1)
        {reason="Feint native provider, original instance or lifetime disagrees.";return false;}
        var rule=CombatMnkFeintRules.Rule;
        stages=new[]{new IncomingDamageStage(IncomingDamageStageKind.Mitigation,damageType==IncomingDamageType.Physical?rule.PhysicalNumerator:rule.MagicalNumerator,rule.Denominator,rule.Profile)};
        fingerprint=provider.InstanceId+":"+attacker.InstanceId+":"+grant.Sequence+":"+grant.Revision+":"+status.Revision;reason="Explicit source mitigation stage only; recipient defense and remaining incoming context remain caller-owned.";return true;
    }
}
