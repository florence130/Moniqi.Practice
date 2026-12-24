#nullable enable
using System;using System.Linq;using System.Collections.Generic;using System.Text.Json;using AnoMech.Core.Native.Interfaces;using AnoMech.Core.SimObjects;
namespace AnoMech.Core.Combat;
public sealed record CombatVitalTransition(uint BeforeHealth,uint BeforeMaximum,uint Health,uint Maximum,uint NominalRecovery,uint ActualRecovery,uint ClampedHealth);
internal sealed record CombatRoomVitalRequest(Guid Execution, CombatActorToken Source, CombatActorToken Target,
    CombatMaxHealthRule Rule, double Remaining);
// Only a rejection before attaching a status or writing HP can leave the rest of the job running.
internal sealed class CombatVitalPreflightRejected(string reason) : InvalidOperationException(reason);
public interface ICombatVitalTransport
{
    CombatVitalTransition ApplyVital(CombatActorToken source,CombatActorToken target,CombatMaxHealthRule rule,string instance,double remaining,int sourceLevel,uint globalSequence,Func<object,JsonElement> calculator,Action retired);
    void RetireVital(CombatActorToken source,string instance);
    bool VitalCurrent(CombatActorToken source,CombatActorToken target,string instance,out string reason);
}
public sealed partial class OwnedWorldCombatTransport:ICombatVitalTransport
{
    internal Func<CombatRoomVitalRequest, bool>? ForwardRoomVital { get; set; }
    private sealed record VitalEffect(CombatActorToken Source,CombatMaxHealthRule Rule,string Instance,uint Global,Func<object,JsonElement> Calculator,Action Retired,SimStatus Status,int SourceLevel);
    private sealed record VitalPenalty(CombatVitalCap Cap, SimStatus Status, byte Job, byte Level);
    private sealed class VitalTarget(CombatActorToken token,uint baseline)
    {
        public CombatActorToken Token=token;
        public uint Baseline=baseline;
        public Guid Lease=Guid.NewGuid();
        public uint ExpectedMaximum=baseline;
        public uint UncappedMaximum=baseline;
        public Dictionary<ushort,VitalEffect> Effects=[];
        public VitalPenalty? Penalty;
    }
    private readonly Dictionary<CombatActorToken,VitalTarget> vitalTargets=[];
    internal CombatVitalTransition ApplyRoomVital(CombatRoomVitalRequest request, uint global, Func<object, JsonElement> calculator)
    {
        var instance = request.Execution.ToString("N");
        var result = ApplyVital(request.Source, request.Target, request.Rule, instance, request.Remaining,
            UsesLevel100Rules ? 100 : 90, global, calculator, () => { });
        var effect = vitalTargets[request.Target].Effects[request.Rule.StatusId];
        // A remote source has no host job clock. Its confirmed recipient's own
        // expiry closes the lease. Replacement and run teardown already retire it.
        effect.Status.Ended += status =>
        {
            if (status.LastLossReason == AnoMech.Core.Game.StatusLossReason.Expired)
                RetireVital(request.Source, instance);
        };
        return result;
    }

    internal void RetireRoomVitals()
    {
        foreach (var target in vitalTargets.Keys.ToArray()) RetireVitalTarget(target);
    }
    private Binding VitalBinding(CombatActorToken token,bool retiring)
    {
        if(!retiring)return Get(token);
        if(!IsFrameworkThread||!world.Map.IsInInstance||token.WorldId!=worldId||token.Generation!=generation()||!bindings.TryGetValue(token.InstanceId,out var b)||b.Token!=token||!Contains(b.Actor)||!ReferenceEquals(b.Proxy,b.Actor.Proxy)||!b.Proxy.Exists||b.Proxy.EntityId!=token.EntityId||b.Proxy.GameObjectId.Id!=token.GameObjectId)
            throw new InvalidOperationException("Vital retirement lost its original contained actor identity.");return b;
    }
    private static uint Provider(uint source)=>source is 0 or 0xE0000000?0:source;
    private static bool VitalCensus(Binding b,out string reason)
    {
        reason="Vital transition requires matching complete logical/native status identity.";
        if(b.Proxy is not ICombatStatusReadback read||read.ReadCombatStatuses() is not{} rows)return false;
        var expected=b.Actor.ActiveStatuses.Where(s=>s.Slot>=0&&!s.Hidden).Select(s=>(s.StatusId,s.Stacks,Source:Provider((s.ShownSource??s.SourceObject).ObjectId) )).OrderBy(s=>s).ToArray();
        var actual=rows.Select(s=>(s.StatusId,s.Param,Source:Provider(s.SourceEntityId))).OrderBy(s=>s).ToArray();
        if(!expected.SequenceEqual(actual)){reason+=" logical=["+string.Join(',',expected)+"] native=["+string.Join(',',actual)+"]";return false;}
        reason="";return true;
    }
    private static CombatVitalTransition PlanVital(VitalTarget state,IBattleCharaProxy proxy,IEnumerable<ushort> after,VitalEffect computer,ushort? application)
    {
        var p=computer.Calculator(new{op="vitalPlan",baseMaximum=state.Baseline,health=proxy.Health,maximum=state.UncappedMaximum,before=state.Effects.Keys.ToArray(),after=after.ToArray(),applicationStatus=application});
        if(p.GetProperty("profile").GetString()!=CombatMaxHealthRules.Profile||p.GetProperty("healthBefore").GetUInt32()!=proxy.Health||p.GetProperty("maximumBefore").GetUInt32()!=state.UncappedMaximum||proxy.MaxHealth!=state.ExpectedMaximum)
            throw new InvalidOperationException("Source vital plan differs from the exact registered receiver state.");
        return new(proxy.Health,proxy.MaxHealth,p.GetProperty("healthAfter").GetUInt32(),p.GetProperty("maximumAfter").GetUInt32(),p.GetProperty("nominalRecovery").GetUInt32(),p.GetProperty("actualRecovery").GetUInt32(),p.GetProperty("clampedHealth").GetUInt32());
    }
    private CombatVitalTransition WriteVital(VitalTarget state,Binding target,VitalEffect proof,CombatVitalTransition plan,bool release,bool retiring)
    {
        var job=CombatJobCatalog.Jobs.Single(j=>j.Key==proof.Rule.Job).JobId;
        var uncapped=plan.Maximum;
        if(state.Penalty is { } penalty)
        {
            var maximum=penalty.Cap.Limit(uncapped);
            var health=Math.Min(maximum,plan.Health);
            plan=plan with {Maximum=maximum,Health=health,ActualRecovery=health>plan.BeforeHealth?health-plan.BeforeHealth:0,
                ClampedHealth=health<plan.BeforeHealth?plan.BeforeHealth-health:0};
        }
        CommitVitals(state,target,plan,uncapped,proof.Source.EntityId,proof.Source.GameObjectId,
            checked((byte)job),proof.SourceLevel,proof.Global,proof.Rule.StatusId,release,retiring,state.Penalty?.Cap);
        return plan;
    }
    private void CommitVitals(VitalTarget state, Binding target, CombatVitalTransition plan, uint uncapped,
        uint source, ulong gameObject, byte job, int level, uint sequence, ushort status,
        bool release, bool retiring, CombatVitalCap? cap)
    {
        var mana=target.Proxy.Mana;
        string reason="";
        var write=new CombatVitalWrite(Guid.NewGuid(),new(worldId,generation(),state.Token.InstanceId,state.Lease,state.Token.EntityId,state.Token.GameObjectId),state.Baseline,plan.BeforeMaximum,plan.BeforeHealth,plan.Maximum,plan.Health,source,gameObject,job,level,sequence,release,retiring)
            {StatusId=status,Cap=cap,UncappedMaximum=uncapped};
        target.Actor.ApplyVitalWrite(write);
        if(target.Proxy.Health!=plan.Health||target.Proxy.MaxHealth!=plan.Maximum||target.Proxy.Mana!=mana||!VitalCensus(target,out reason))throw new InvalidOperationException("Final vital native HP/MP/status readback failed: "+reason);
        state.ExpectedMaximum=plan.Maximum;
        state.UncappedMaximum=uncapped;
    }
    public CombatVitalTransition ApplyVital(CombatActorToken source,CombatActorToken target,CombatMaxHealthRule rule,string instance,double remaining,int sourceLevel,uint globalSequence,Func<object,JsonElement> calculator,Action retired)
    {
        if(!TryRead(source,out var from,out _)||from is not{Alive:true,PartyMember:true,Hostile:false}||!TryRead(target,out var to,out _)||to is not{Alive:true,PartyMember:true,Hostile:false}||globalSequence==0||!double.IsFinite(remaining)||remaining is<=0 or>60||rule.SelfOnly&&source!=target)throw new InvalidOperationException("Vital application requires its actual confirmed source and selected living party recipient.");
        // Another source's status added this frame is still unsent (Aquaveil 14ms before Protraction faulted the
        // SCH model for the whole fight, game run 2026-11-14 11:04:00): send the pending list, then take the exact census.
        var b=Get(target);b.Actor.FlushPendingStatuses();string reason="";if(b.Proxy is not ICombatVitalState||!VitalCensus(b,out reason))throw new CombatVitalPreflightRejected("Vital native receiver is unresolved: "+reason);
        shieldOwners.TryGetValue(target,out var knownShields);if(!Census(target,knownShields,out reason))throw new CombatVitalPreflightRejected("Unknown exact shield context before maximum HP transition: "+reason);
        var state=vitalTargets.GetValueOrDefault(target)??new(target,to.MaxHealth);var prior=state.Effects.GetValueOrDefault(rule.StatusId);
        if(b.Actor.ActiveStatuses.Any(s=>s.StatusId==rule.StatusId&&!ReferenceEquals(prior?.Status,s)))throw new CombatVitalPreflightRejected("An unowned maximum HP status is preserved.");
        var provisional=new VitalEffect(source,rule,instance,globalSequence,calculator,retired,null!,sourceLevel);var after=state.Effects.Keys.Append(rule.StatusId).Distinct().ToArray();var plan=PlanVital(state,b.Proxy,after,provisional,rule.StatusId);
        if(prior!=null)prior.Status.Despawn();
        var status=b.Actor.AddStatus(rule.StatusId,(float)remaining,1,true,Get(source).Actor.GameObjectId,broadcastAddEvent:false)??throw new InvalidOperationException("Vital source status could not attach.");
        var effect=provisional with{Status=status};
        plan=WriteVital(state,b,effect,plan,false,false);vitalTargets[target]=state;state.Effects[rule.StatusId]=effect;b.Actor.SetVitalOwner(this,()=>RetireVitalTarget(target));prior?.Retired();return plan;
    }
    public bool VitalCurrent(CombatActorToken source,CombatActorToken target,string instance,out string reason)
    {
        reason="Vital receiver instance has retired.";
        if(!vitalTargets.TryGetValue(target,out var state)||!state.Effects.Values.Any(e=>e.Source==source&&e.Instance==instance))return false;
        var b=Get(target);if(b.Proxy.MaxHealth!=state.ExpectedMaximum)throw new InvalidOperationException("Vital receiver context changed: native maximum "+b.Proxy.MaxHealth+" differs from "+state.ExpectedMaximum+".");
        // A read-only query: the native status rows can trail a status another source added this frame
        // (Excogitation beside Protraction, game run 2026-11-13 21:46, faulted the SCH model for the rest
        // of the fight). Writes (ApplyVital/WriteVital) keep the exact census.
        var effect=state.Effects.Values.Single(e=>e.Source==source&&e.Instance==instance);
        return effect.Status.IsActive;
    }
    public void RetireVital(CombatActorToken source,string instance)
    {
        foreach(var state in vitalTargets.Values.ToArray())
        {
            var effect=state.Effects.Values.SingleOrDefault(e=>e.Source==source&&e.Instance==instance);if(effect==null)continue;
            var b=VitalBinding(state.Token,true);if(b.Proxy.MaxHealth!=state.ExpectedMaximum)throw new InvalidOperationException("Vital retirement found an unknown native maximum; no correction attempted.");
            var plan=PlanVital(state,b.Proxy,state.Effects.Keys.Where(k=>k!=effect.Rule.StatusId),effect,null);if(effect.Status.IsActive)effect.Status.Despawn();WriteVital(state,b,effect,plan,state.Effects.Count==1&&state.Penalty==null,true);state.Effects.Remove(effect.Rule.StatusId);effect.Retired();
            if(state.Effects.Count==0&&state.Penalty==null){b.Actor.ClearVitalOwner(this);vitalTargets.Remove(state.Token);}
        }
    }
    private bool OwnedVitalStatus(CombatActorToken source,CombatActorToken target,SimStatus status)
        =>vitalTargets.TryGetValue(target,out var state)&&state.Effects.TryGetValue(status.StatusId,out var effect)&&effect.Source==source&&ReferenceEquals(effect.Status,status);
    private bool OwnedVitalHealingStatus(CombatActorToken source,CombatActorToken target,SimStatus status)
        =>vitalTargets.TryGetValue(target,out var state)&&state.Effects.TryGetValue(status.StatusId,out var effect)&&effect.Source==source&&ReferenceEquals(effect.Status,status)&&effect.SourceLevel>=effect.Rule.ReceivedHealingMinimumLevel&&effect.Rule.ReceivedHealingModifier!=null;
    private void RetireVitalTarget(CombatActorToken target)
    {
        if(!vitalTargets.TryGetValue(target,out var state))return;var b=VitalBinding(target,true);if(b.Proxy.MaxHealth!=state.ExpectedMaximum)throw new InvalidOperationException("Vital actor retirement found an unknown native maximum.");
        if (state.Penalty is { } penalty)
        {
            foreach (var effect in state.Effects.Values) if (effect.Status.IsActive) effect.Status.Despawn();
            EndHealthCap(state, penalty, true);
            foreach (var effect in state.Effects.Values) effect.Retired();
            return;
        }
        var proof=state.Effects.Values.First();var plan=PlanVital(state,b.Proxy,[],proof,null);foreach(var effect in state.Effects.Values)if(effect.Status.IsActive)effect.Status.Despawn();WriteVital(state,b,proof,plan,true,true);
        vitalTargets.Remove(target);b.Actor.ClearVitalOwner(this);foreach(var effect in state.Effects.Values)effect.Retired();
    }
}
