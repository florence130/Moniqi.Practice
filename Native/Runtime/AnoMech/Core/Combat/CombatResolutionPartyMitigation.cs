#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Native.Interfaces;
namespace AnoMech.Core.Combat;
public sealed partial class OwnedWorldCombatTransport
{
    public bool TryReadReviewedMitigationStages(CombatActorToken target,out IReadOnlyList<IncomingDamageStage> stages,out string reason)
    {
        stages=Array.Empty<IncomingDamageStage>();reason="Reviewed mitigation requires owned native readback.";
        if(!Ready||!IsFrameworkThread||!TryRead(target,out var actor,out _)||actor is not{Alive:true,Hostile:false}||
            Get(target).Proxy is not ICombatStatusReadback reader||reader.ReadCombatStatuses() is not{} native)return false;
        var shields=exactShields.Snapshot(ShieldActor(target)).Select(s=>(ushort)s.Key.StatusId).ToHashSet();
        return ReadReviewedPartyMitigation(target,native,shields,out stages,out _,out reason);
    }
    private bool PartyMitigationRecipientAvailable(CombatActorToken source,CombatActorToken target,uint status)
    {
        if(CombatPartyMitigationRules.Embedded.ByStatus((ushort)status) is not{} rule)return true;
        if (JobSync.IsSynchronized()) Get(target).Actor.FlushPendingStatuses();
        if(Get(target).Proxy is not ICombatStatusReadback reader||reader.ReadCombatStatuses() is not{} native)
        {PartyEffectReason="Party mitigation recipient native status readback is unavailable: "+target.EntityId;return false;}
        var logicalConflict=Get(target).Actor.ActiveStatuses.Any(s=>s.IsActive&&CombatPartyMitigationRules.Embedded.ByStatus(s.StatusId) is{} existing&&
            existing.ConflictGroup==rule.ConflictGroup&&(s.StatusId!=status||s.SourceObject!=Get(source).Actor.GameObjectId));
        var nativeConflict=native.Any(s=>CombatPartyMitigationRules.Embedded.ByStatus(s.StatusId) is{} existing&&
            existing.ConflictGroup==rule.ConflictGroup&&(s.StatusId!=status||s.SourceEntityId!=source.EntityId));
        if(!logicalConflict&&!nativeConflict)return true;
        PartyEffectReason="Mutually exclusive party mitigation already exists on recipient "+target.EntityId+"; overwrite priority is unsupported.";return false;
    }
    private bool ReadReviewedPartyMitigation(CombatActorToken target,IReadOnlyList<CombatStatusReadback> native,IReadOnlySet<ushort> shields,
        out IReadOnlyList<IncomingDamageStage> stages,out string fingerprint,out string reason)
    {
        stages=Array.Empty<IncomingDamageStage>();fingerprint="";reason="";
        var logical=Get(target).Actor.ActiveStatuses.Where(s=>s.IsActive&&!shields.Contains(s.StatusId)).ToArray();
        var readback=native.Where(s=>!shields.Contains(s.StatusId)).ToArray();
        if(logical.Length!=readback.Length){reason="Reviewed mitigation native/logical status counts disagree.";return false;}
        var collected=new List<IncomingDamageStage>();var identities=new List<string>();var groups=new HashSet<string>();
        foreach(var status in logical)
        {
            if(status.StatusId==1858||status.StatusId==CombatDsrTankStatusRules.StemTheFlow&&status.SourceObject!=Get(target).Actor.GameObjectId)
            {
                var provider=(uint)status.SourceObject.Id;
                if(!ConfirmedNascentStatus(target,status.StatusId,provider)||status.Stacks!=1||
                    !float.IsFinite(status.RemainingTime)||status.RemainingTime<=0||
                    readback.Count(s=>s.StatusId==status.StatusId&&s.SourceEntityId==provider&&s.Param==1&&float.IsFinite(s.RemainingTime)&&s.RemainingTime>0)!=1)
                {reason="Nascent Flash requires the original Warrior and linked recipient.";return false;}
                collected.Add(new(IncomingDamageStageKind.Mitigation,9,10,"Confirmed WAR link "+status.StatusId));
                identities.Add(status.StatusId+":"+provider+":"+status.Revision);continue;
            }
            if(status.StatusId is 1209 or 84 or 735 or 2678 or CombatDsrTankStatusRules.StemTheFlow)
            {
                var sid=status.StatusId;
                var job=Get(target).Proxy.ClassJob;
                var confirmed=sid switch
                {
                    1209=>HasConfirmedArmsLength(target),
                    84=>CombatJobCatalog.Find(job)?.Role=="melee"&&HasSelfRecoveryModelStatus(target,sid,"BLOODBATH"),
                    735=>job==21&&HasSelfRecoveryModelStatus(target,sid,"RAW_INTUITION"),
                    2678=>job==21&&HasSelfRecoveryModelStatus(target,sid,"BLOODWHETTING"),
                    _=>job==21&&HasSelfRecoveryModelStatus(target,sid,"STEM_THE_FLOW")
                };
                if(!confirmed||status.SourceObject!=Get(target).Actor.GameObjectId||status.Stacks!=1||
                    !float.IsFinite(status.RemainingTime)||status.RemainingTime<=0||
                    readback.Count(s=>s.StatusId==sid&&s.SourceEntityId==target.EntityId&&s.Param==1&&float.IsFinite(s.RemainingTime)&&s.RemainingTime>0)!=1)
                {reason="Personal mitigation requires a confirmed self status and native provider: "+sid;return false;}
                if(sid is 735 or 2678 or CombatDsrTankStatusRules.StemTheFlow)
                    collected.Add(new(IncomingDamageStageKind.Mitigation,9,10,"Confirmed WAR status "+sid));
                identities.Add(sid+":"+target.EntityId+":"+status.Revision);continue;
            }
            if(status.StatusId==CombatMantraRules.Embedded.Rule.StatusId)
            {
                try
                {
                    var observed=ReadReceivedHealingEffects(target).SingleOrDefault(s=>s.StatusId==status.StatusId&&s.Source.EntityId==(uint)status.SourceObject.Id);
                    if(observed==null||status.Stacks!=1||status.RemainingTime>CombatMantraRules.Embedded.Rule.DurationSeconds+.001)
                    {reason="Mantra incoming-neutral context lacks its exact confirmed provider.";return false;}
                    identities.Add(status.StatusId+":"+observed.Source.EntityId+":"+status.Revision);continue;
                }
                catch(InvalidOperationException error){reason=error.Message;return false;}
            }
            if(mnkEarthSources.Contains(target)&&status.SourceObject==Get(target).Actor.GameObjectId&&status.StatusId is 1179 or 1180 or 3841)
            {
                var resource=status.StatusId switch{1179=>"RIDDLE_OF_EARTH",1180=>"EARTHS_RESOLVE",_=>"EARTHS_RUMINATION"};
                if(!HasOwnedMnkEarthStatus(target,resource,status.StatusId)){reason="MNK Earth native status lacks its exact confirmed owned identity: "+status.StatusId;return false;}
                if(status.StatusId==CombatMnkEarthRules.Rule.RiddleStatus)collected.Add(new(IncomingDamageStageKind.Mitigation,100-CombatMnkEarthRules.Rule.ReductionPercent,100,"Confirmed MNK Riddle of Earth"));
                identities.Add(status.StatusId+":"+target.EntityId+":"+status.Revision);continue;
            }
            var rule=CombatPartyMitigationRules.Embedded.ByStatus(status.StatusId);
            if(rule==null){reason="Unreviewed recipient status "+status.StatusId+" remains outside the party mitigation profile.";return false;}
            var matches=partyEffectStates.Where(p=>p.Key.Target==target&&ReferenceEquals(p.Value.Status,status)).ToArray();
            if(matches.Length!=1){reason="Recipient mitigation has no unique confirmed owned grant: "+status.StatusId;return false;}
            var entry=matches[0];var source=entry.Key.Grant.Source;
            if(!TryRead(source,out var owner,out _)||owner==null||owner.Hostile||!owner.PartyMember||Get(source).Proxy.ClassJob!=rule.JobId||
                entry.Value.SourceLevel!=90||status.RemainingTime<=0||status.Stacks!=1||
                readback.Count(s=>s.StatusId==status.StatusId&&s.SourceEntityId==source.EntityId&&s.Param==status.Stacks&&s.RemainingTime>0)!=1)
            {reason="Reviewed mitigation provider level90, identity, or native status readback is not current: "+status.StatusId;return false;}
            if(!groups.Add(rule.ConflictGroup)){reason="Mutually exclusive mitigation statuses cannot be multiplied.";return false;}
            collected.Add(CombatPartyMitigationRules.Embedded.Stage(rule,entry.Value.SourceLevel));
            identities.Add(status.StatusId+":"+source.EntityId+":"+entry.Key.Grant.Sequence+":"+entry.Key.Grant.Revision+":"+status.Revision);
        }
        if(collected.Count==0)collected.Add(new(IncomingDamageStageKind.Mitigation,1,1,"Explicit reviewed empty party-mitigation context"));
        stages=collected;fingerprint=string.Join("|",identities.Order());return true;
    }
}
