#nullable enable
using System;using System.Linq;using AnoMech.Core.Native.Interfaces;
namespace AnoMech.Core.Combat;
public interface ICombatBrotherhoodLifecycleTransport
{
    string ReadBrotherhoodLifetime(CombatActorToken source,string sequence,long revision,CombatActorToken? recipient=null);
}
public sealed partial class OwnedWorldCombatTransport:ICombatBrotherhoodLifecycleTransport
{
    public string ReadBrotherhoodLifetime(CombatActorToken source,string sequence,long revision,CombatActorToken? recipient=null)
    {
        var target=recipient??source;
        if(!Ready||!IsFrameworkThread||!TryRead(source,out var actor,out _)||actor is not{Alive:true,Hostile:false}||Get(source).Proxy.ClassJob!=20||
            !TryRead(target,out var receiver,out _)||receiver is not{Alive:true,Hostile:false}||Get(target).Proxy is not ICombatStatusReadback reader||reader.ReadCombatStatuses() is not{} native)return "unavailable";
        var match=partyEffectStates.Where(p=>p.Key.Grant.Source==source&&p.Key.Target==target&&p.Key.Grant.StatusId==1182&&p.Key.Grant.Sequence==sequence&&p.Key.Grant.Revision==revision).ToArray();
        if(match.Length==0)return "unobserved";
        if(match.Length!=1)return "ambiguous";
        var original=match[0].Value.Status;var current=Get(target).Actor.FindStatus(1182,Get(source).Actor.GameObjectId);
        var rows=native.Where(s=>s.StatusId==1182&&s.SourceEntityId==source.EntityId).ToArray();
        if(!original.IsActive&&current==null&&rows.Length==0)return "lost";
        if (original.IsActive && ReferenceEquals(original, current) && rows.Length == 1 &&
            rows[0].Param == 1 && float.IsFinite(rows[0].RemainingTime) && rows[0].RemainingTime > 0) return "active";
        DiagnosticLog.Info($"[BrotherhoodLifetime] source={source.EntityId:X} recipient={target.EntityId:X} revision={revision} active={original.IsActive} same={ReferenceEquals(original,current)} native={string.Join(",", rows.Select(row => $"{row.Param}/{row.RemainingTime:F3}"))}.");
        return "ambiguous";
    }
}
public sealed partial class CombatJobModelBridge
{
    private readonly System.Collections.Generic.Dictionary<long,(CombatJobConfirmedGrant Grant,double End)> retiredBrotherhoodProjections=[];
    private void AppendBrotherhoodProjections(System.Collections.Generic.List<CombatJobConfirmedGrant> grants)
    {
        var clock=snapshot.GetProperty("time").GetDouble();
        foreach(var retained in retiredBrotherhoodProjections.Values)
            if(retained.End>clock&&!grants.Any(g=>g.Revision==retained.Grant.Revision))grants.Add(retained.Grant with{Remaining=retained.End-clock});
    }
    private void ObserveBrotherhoodLifetime()
    {
        if(!MnkEarthEnabled||profile.Level<70||transport is not ICombatBrotherhoodLifecycleTransport native)return;
        if(!transport.TryRead(source,out var actor,out _)||actor is not{Alive:true})return;
        var grant=ConfirmedGrants().SingleOrDefault(g=>g.SourceKey=="MEDITATIVE_BROTHERHOOD");if(grant==null||retiredBrotherhoodProjections.ContainsKey(grant.Revision))return;
        var status=native.ReadBrotherhoodLifetime(source,grant.Sequence,grant.Revision);
        if(status=="lost")
        {
            var original=ConfirmedPartyResourceGrants().SingleOrDefault(g=>g.Revision==grant.Revision);
            if(original!=null)
            {
                if(retiredBrotherhoodProjections.Count>=4096)throw new InvalidOperationException("Retired Brotherhood grant retention reached.");
                retiredBrotherhoodProjections.TryAdd(original.Revision,(grant with{Recipients=grant.Recipients.ToArray()},original.End));
            }
            ReadState(dispatch(new{op="retireMnkBrotherhood",id,profile="cn-2026.10.06-owned-mnk-brotherhood-lifecycle-v1",sequence=grant.Sequence,revision=grant.Revision}).GetProperty("state"));
        }
        else if(status is "ambiguous" or "unavailable")throw new InvalidOperationException("Brotherhood capacity requires its exact current confirmed native status lifetime: "+status);
    }
}
