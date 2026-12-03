#nullable enable
using System;
using System.Linq;
using System.Collections.Generic;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Combat;

public sealed record CombatEncounterIncomingReferenceQuote(IncomingDamageInput Input,Func<bool> IsCurrent);
public sealed partial class OwnedWorldCombatTransport
{
    public bool TryBuildControlledEncounterIncoming(CombatActorToken attacker,CombatActorToken recipient,uint action,
        out CombatEncounterIncomingReferenceQuote? quote,out string reason)
        =>TryBuildEncounterIncoming(attacker,recipient,action,false,out quote,out reason);
    public bool TryBuildReviewedEncounterIncoming(CombatActorToken attacker,CombatActorToken recipient,uint action,
        out CombatEncounterIncomingReferenceQuote? quote,out string reason)
        =>TryBuildEncounterIncoming(attacker,recipient,action,true,out quote,out reason);
    private bool TryBuildEncounterIncoming(CombatActorToken attacker,CombatActorToken recipient,uint action,bool reviewedPartyMitigation,
        out CombatEncounterIncomingReferenceQuote? quote,out string reason)
    {
        quote=null;reason="The explicit controlled reference requires ready hostile ownership and a neutral owned full-health WAR.";
        if(!ShieldReady(out reason))return false;
        if(!TryRead(attacker,out var enemy,out _)||enemy is not{Alive:true,Hostile:true,LocalPlayer:false}||
            !TryRead(recipient,out var target,out _)||target==null||Get(recipient).Proxy.ClassJob!=21||
            !NpcDefensiveProfiles.TryGet(21,90,out var profile,out _)||profile==null)
        {reason="Controlled reference source or actual owned WAR identity/profile is unavailable.";return false;}
        var from=Get(attacker);var to=Get(recipient);shieldOwners.TryGetValue(recipient,out var tracked);
        if(!Census(recipient,tracked,out reason))return false;
        if(from.Proxy is not ICombatStatusReadback sourceRead||to.Proxy is not ICombatStatusReadback targetRead||
            sourceRead.ReadCombatStatuses() is not{} sourceNative||targetRead.ReadCombatStatuses() is not{} targetNative)
        {reason="Controlled incoming requires complete native source and recipient status readback.";return false;}
        var shieldStatuses=(tracked??[]).Select(s=>(ushort)s.Key.StatusId).ToHashSet();
        var sourceForeign=sourceNative.Select(s=>s.StatusId).Concat(from.Actor.ActiveStatuses.Where(s=>s.IsActive).Select(s=>s.StatusId)).Distinct().Order().ToArray();
        var targetForeign=targetNative.Select(s=>s.StatusId).Concat(to.Actor.ActiveStatuses.Where(s=>s.IsActive).Select(s=>s.StatusId)).Where(id=>!shieldStatuses.Contains(id)).Distinct().Order().ToArray();
        IReadOnlyList<IncomingDamageStage> mitigation=Array.Empty<IncomingDamageStage>();var mitigationFingerprint="";
        if(sourceForeign.Length>0||!reviewedPartyMitigation&&targetForeign.Length>0)
        {reason=$"Controlled reference has unreviewed source [{string.Join(',',sourceForeign)}] or recipient [{string.Join(',',targetForeign)}] modifiers.";return false;}
        if(reviewedPartyMitigation&&!ReadReviewedPartyMitigation(recipient,targetNative,shieldStatuses,out mitigation,out mitigationFingerprint,out reason))return false;
        if(!CombatHealingProbeDefinition.TryBuild(action,recipient,target,21,profile,IncomingDamageType.Magical,true,out var template,out _,out reason))return false;
        var hp=exactShields.Snapshot(ShieldActor(recipient)).Aggregate(0u,(sum,s)=>checked(sum+s.RemainingHp));
        var input=template! with{ShieldAmount=hp,ShieldSource="Current exact owned ledger, source-aware status census and native HUD; no percentage inference"};
        if(reviewedPartyMitigation)input=input with{OrderedStages=input.OrderedStages!.SelectMany(s=>s.Kind==IncomingDamageStageKind.Mitigation?mitigation:new[]{s}).ToArray(),
            OrderSource=input.OrderSource+"; reviewed party mitigation replaces identity at the existing mitigation stage (reference order)"};
        bool MitigationCurrent()=>targetRead.ReadCombatStatuses() is{} statuses&&ReadReviewedPartyMitigation(recipient,statuses,shieldStatuses,out _,out var fingerprint,out _)&&fingerprint==mitigationFingerprint;
        bool Current()=>TryRead(attacker,out var e,out _)&&e is{Alive:true,Hostile:true,LocalPlayer:false}&&
            TryRead(recipient,out var t,out _)&&t is{Alive:true,Hostile:false,LocalPlayer:false,PartyMember:true}&&
            t.Token==target.Token&&t.Health==target.Health&&t.MaxHealth==target.MaxHealth&&t.PracticeProtected==target.PracticeProtected&&
            Get(recipient).Proxy.ClassJob==21&&ShieldReady(out _)&&
            Census(recipient,tracked,out _)&&sourceRead.ReadCombatStatuses() is{Count:0}&&
            !from.Actor.ActiveStatuses.Any(s=>s.IsActive)&&(reviewedPartyMitigation?MitigationCurrent():
                targetRead.ReadCombatStatuses() is{} n&&n.All(s=>shieldStatuses.Contains(s.StatusId))&&to.Actor.ActiveStatuses.Where(s=>s.IsActive).All(s=>shieldStatuses.Contains(s.StatusId)))&&
            exactShields.Snapshot(ShieldActor(recipient)).Aggregate(0u,(sum,s)=>checked(sum+s.RemainingHp))==hp;
        quote=new(input,Current);reason="Explicit one-cue controlled reference; synthetic100000 pre-defense and benchmark WAR equipment, not retail DSR damage.";return true;
    }
}
