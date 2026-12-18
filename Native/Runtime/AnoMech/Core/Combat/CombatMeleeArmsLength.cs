#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public sealed record CombatMeleeArmsLengthRule(string Profile,string GameVersion,string SourceCommit,string[] Jobs,uint ActionId,
    ushort StatusId,int MinimumLevel,int MaximumLevel,int UnlockLevel,double Duration,double SourceDuration,double ApplicationDelay,
    int Cooldown,int SlowPercent,int SlowDuration);
public static class CombatMeleeArmsLengthRules
{
    public static readonly CombatMeleeArmsLengthRule Rule=Load();
    private static CombatMeleeArmsLengthRule Load()
    {
        using var stream=typeof(CombatMeleeArmsLengthRules).Assembly.GetManifestResourceStream("Moniqi.Combat.MeleeArmsLength.json")??throw new InvalidDataException("Missing melee Arm's Length profile.");
        var r=JsonSerializer.Deserialize<CombatMeleeArmsLengthRule>(stream)??throw new InvalidDataException("Invalid melee Arm's Length profile.");
        if(r.Profile!="cn-2026.10.06-owned-melee-arms-length-v1"||r.GameVersion!="2026.10.06.0000.0000"||r.SourceCommit!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7"||
            !r.Jobs.SequenceEqual(new[]{"MNK","DRG","NIN","SAM","RPR","VPR"})||r.ActionId!=7548||r.StatusId!=1209||r.MinimumLevel!=70||r.MaximumLevel!=100||r.UnlockLevel!=32||
            r.Duration!=6||r.SourceDuration!=6.5||r.ApplicationDelay!=.62||r.Cooldown!=120||r.SlowPercent!=20||r.SlowDuration!=15)
            throw new InvalidDataException("Unreviewed melee Arm's Length profile.");
        return r;
    }
}
public interface ICombatMeleeUtilityTransport
{
    void SynchronizeArmsLengthGrant(CombatActorToken provider,string job,CombatJobConfirmedGrant? grant);
}
public sealed partial class CombatJobModelBridge
{
    private bool MeleeUtilityEnabled=>transport is ICombatMeleeUtilityTransport&&CombatMeleeArmsLengthRules.Rule.Jobs.Contains(job)&&
        profile.Level>=CombatMeleeArmsLengthRules.Rule.MinimumLevel&&profile.Level<=CombatMeleeArmsLengthRules.Rule.MaximumLevel;
    private void PrepareMeleeUtility(CombatJobModelAction skill,IReadOnlyList<CombatActorToken> targets,bool healing)
    {
        if(MeleeUtilityEnabled&&skill.ActionId==CombatMeleeArmsLengthRules.Rule.ActionId&&(!healing||targets.Count!=1||targets[0]!=source))
            throw new InvalidOperationException("Arm's Length requires its single owned self input.");
    }
    private void SynchronizeMeleeUtilities()
    {
        if(!RoleResistanceEnabled&&MeleeUtilityEnabled&&transport is ICombatMeleeUtilityTransport utility)
            utility.SynchronizeArmsLengthGrant(source,job,ConfirmedGrants().SingleOrDefault(g=>g.SourceKey=="ARMS_LENGTH"));
    }
}
public sealed partial class OwnedWorldCombatTransport:ICombatMeleeUtilityTransport
{
    public int ArmsLengthRetaliations { get; private set; }
    public string? ArmsLengthRetaliationReason { get; private set; }
    private bool HasConfirmedArmsLength(CombatActorToken provider)
        => HasOwnedRoleArmsLength(provider) || HasOwnedArmsLength(provider);

    private void ApplyArmsLengthRetaliation(CombatConfirmedIncomingDamage receipt)
    {
        if(receipt.DamageType!=IncomingDamageType.Physical||receipt.Protected||receipt.HealthDamage==0&&receipt.ShieldAbsorbed==0||
            !HasConfirmedArmsLength(receipt.Target))return;
        if(!TryRead(receipt.Source,out var attacker,out _)||attacker is not{Alive:true,Hostile:true,LocalPlayer:false}||
            Get(receipt.Source).Actor is not SimEnemy enemy)return;
        var rule=CombatMeleeArmsLengthRules.Rule;
        if(enemy.ApplyOwnedSlow(Get(receipt.Target).Actor.GameObjectId,rule.SlowPercent,rule.SlowDuration,out var reason))ArmsLengthRetaliations++;
        ArmsLengthRetaliationReason=reason;
    }
    private sealed record ArmsLengthGrant(string Job,CombatJobConfirmedGrant Grant,SimStatus? Status,long Revision);
    private readonly Dictionary<CombatActorToken,ArmsLengthGrant> armsLengthGrants=[];
    public void SynchronizeArmsLengthGrant(CombatActorToken provider,string job,CombatJobConfirmedGrant? grant)
    {
        if(grant==null){ClearArmsLengthGrant(provider);return;}
        var r=CombatMeleeArmsLengthRules.Rule;
        if(!r.Jobs.Contains(job)||!TryRead(provider,out var actor,out _)||actor is not{Alive:true,Hostile:false}||Get(provider).Proxy.ClassJob!=CombatJobCatalog.Jobs.Single(j=>j.Key==job).JobId||
            grant.SourceLevel<r.MinimumLevel||grant.SourceLevel>r.MaximumLevel||grant.ActionId!=r.ActionId||grant.StatusId!=r.StatusId||grant.SourceKey!="ARMS_LENGTH"||grant.Scope!="self"||
            grant.Recipients.Count!=1||grant.Recipients[0]!=provider||grant.Stacks!=1||!double.IsFinite(grant.Remaining)||grant.Remaining<=0||grant.Remaining>r.Duration+.001||
            string.IsNullOrWhiteSpace(grant.Sequence)||grant.Revision<=0)
            throw new InvalidOperationException("Arm's Length requires its exact reviewed self grant and native job.");
        if(armsLengthGrants.TryGetValue(provider,out var prior)&&prior.Grant.Sequence==grant.Sequence&&prior.Grant.Revision==grant.Revision)
        {
            if(prior.Job!=job||prior.Grant.SourceLevel!=grant.SourceLevel)throw new InvalidOperationException("Arm's Length changed its original provider profile.");
            armsLengthGrants[provider]=prior with{Grant=grant};return;
        }
        var status=modelStatuses.TryGetValue((provider,provider,"ARMS_LENGTH"),out var tracked)?tracked.Status:null;
        armsLengthGrants[provider]=new(job,grant,status,status?.Revision??-1);
        Get(provider).Actor.RegisterKnockbackImmunity(this,()=>HasOwnedArmsLength(provider));
    }
    private bool HasOwnedArmsLength(CombatActorToken provider)
    {
        var r=CombatMeleeArmsLengthRules.Rule;
        if(!Ready||!IsFrameworkThread||!armsLengthGrants.TryGetValue(provider,out var record)||record.Status is not{} status||
            !TryRead(provider,out var actor,out _)||actor is not{Alive:true,Hostile:false}||Get(provider).Proxy.ClassJob!=CombatJobCatalog.Jobs.Single(j=>j.Key==record.Job).JobId||
            !status.IsActive||status.Revision!=record.Revision||status.Stacks!=1||!float.IsFinite(status.RemainingTime)||status.RemainingTime<=0||status.RemainingTime>r.Duration+.001||
            !ReferenceEquals(Get(provider).Actor.FindStatus(r.StatusId,Get(provider).Actor.GameObjectId),status)||
            !modelStatuses.TryGetValue((provider,provider,"ARMS_LENGTH"),out var tracked)||!ReferenceEquals(tracked.Status,status)||
            Get(provider).Proxy is not ICombatStatusReadback reader||reader.ReadCombatStatuses() is not{} native)return false;
        return native.Count(s=>s.StatusId==r.StatusId)==1&&native.Count(s=>s.StatusId==r.StatusId&&s.SourceEntityId==provider.EntityId&&s.Param==1&&
            float.IsFinite(s.RemainingTime)&&s.RemainingTime>0&&Math.Abs(s.RemainingTime-status.RemainingTime)<.2)==1;
    }
    private void ClearArmsLengthGrant(CombatActorToken provider)
    {
        armsLengthGrants.Remove(provider);
        if(bindings.TryGetValue(provider.InstanceId,out var binding)&&binding.Token==provider)binding.Actor.UnregisterKnockbackImmunity(this);
    }
}
