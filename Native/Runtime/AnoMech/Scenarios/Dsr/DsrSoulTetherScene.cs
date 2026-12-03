using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrSoulTetherScene
{
    private readonly SimEnemy?[] sources=new SimEnemy?[2];
    private readonly SimTether?[] tethers=new SimTether?[2];
    private readonly List<object> deliveries=[];
    private readonly HashSet<Cue> attempted=[];
    private readonly uint[] identities=new uint[2];
    public void Observe(DsrEncounter encounter)
    {
        if(encounter.Phase!=Rules.Phase.P3Nidhogg||encounter.SoulProfile!=SoulTetherProfile.PinnedSoulTether)return;
        for(var i=0;i<2;i++)if(sources[i]is{} source)
            encounter.ObserveSoulTetherSource(i,new(source.Position.X,source.Position.Z),source.IsActive&&!source.Dead&&source.Proxy is not{Exists:true,Health:0});
    }
    public void Update(DsrEncounter encounter,SimWorld world,IReadOnlyDictionary<string,SimEnemy> actors,DsrHazardActors hazards)
    {
        if(encounter.Phase!=Rules.Phase.P3Nidhogg||encounter.SoulProfile!=SoulTetherProfile.PinnedSoulTether){Clear();return;}
        if(encounter.SoulPlan is not{} plan)return;
        sources[0]??=actors.GetValueOrDefault("BossP3");
        if(sources[1]==null)
        {
            var tower=encounter.Hazards.FirstOrDefault(h=>h.Shape==Shape.Tower&&h.ActionId is >=26391 and <=26394&&
                Math.Abs(h.Resolve-(plan.ResolvesAt-7.1f))<.001f&&Vec2.Distance(h.Origin,plan.QuietOrigin)<.001f);
            if(tower!=null)sources[1]=hazards.RetainSource(tower,plan.ResolvesAt+3);
        }
        for(var i=0;i<2;i++)
        {
            var source=sources[i];if(source is{IsActive:true,Proxy:{Exists:true}})identities[i]=source.EntityId;
            var state=encounter.SoulTethers.ElementAtOrDefault(i);
            var holder=state==null?null:world.Party.Get(state.Target);
            if(state is not{Revealed:true,Cancelled:false,Resolved:false}||encounter.Time>=plan.ResolvesAt||
                source is not{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true,IsModelReady:true}}||
                holder is not{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true}})
            {tethers[i]?.Despawn();tethers[i]=null;continue;}
            if(tethers[i]is{IsActive:true} tether&&ReferenceEquals(tether.B,holder))continue;
            tethers[i]?.Despawn();tethers[i]=world.Tether(source,holder,84);
        }
        Observe(encounter);
    }
    public bool Present(Cue cue,DsrEncounter encounter,SimWorld world,EnemyAction action)
    {
        if(cue.Kind!="Resolve"||cue.ActionId!=26396||cue.AssociatedHazard is not{} hazard||
            encounter.SoulTethers.FirstOrDefault(s=>ReferenceEquals(s.Hazard,hazard))is not{} state)return false;
        if(!attempted.Add(cue))return true;
        var source=sources[state.Index];var target=world.Party.Get(cue.TargetSlot);
        var hits=(cue.ResolvedHitSlots??[]).Select(world.Party.Get).OfType<SimCharacter>().ToArray();
        var ready=!state.Cancelled&&source is{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true,IsModelReady:true}}&&
            source.BNpcBaseId==(state.Index==0?0x313Du:0x313Eu)&&target is{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true}};
        if(ready)source!.Cast(action with{Cast=new(){FaceTarget=false},Area=new(){AdjustTargets=(_,_)=>hits},Effects=[new DsrVisualHitEffect(()=>hits)]},target);
        deliveries.Add(new{cue.Sequence,cue.At,Index=state.Index,cue.TargetSlot,SourceEntityAtAttempt=source?.EntityId??0,
            TargetEntityAtAttempt=target?.EntityId??0,HitEntityIds=hits.Select(h=>h.EntityId).ToArray(),Submitted=ready,UnreadyAtOriginalCue=!ready});
        return true;
    }
    public object Capture(DsrEncounter encounter)=>new
    {
        Profile=encounter.SoulProfile.ToString(),Plan=encounter.SoulPlan is{} p?new{p.AppearsAt,p.ResolvesAt,p.QuietTower,p.InitialTargets,QuietOrigin=new{p.QuietOrigin.X,Z=p.QuietOrigin.Y}}:null,
        Tethers=encounter.SoulTethers.Select(s=>new{s.Index,s.InitialTarget,s.Target,s.Revealed,s.Locked,s.Cancelled,s.Resolved,
            SourceOid=s.Index==0?0x313Du:0x313Eu,SourceEntityId=identities[s.Index],Active=tethers[s.Index]?.IsActive??false,
            TargetEntityId=tethers[s.Index]?.B?.EntityId??0,SourceActive=sources[s.Index]?.IsActive??false,
            NativeTetherId=sources[s.Index]?.Proxy is{Exists:true} proxy?(ushort?)proxy.GetTetherId(0):null}).ToArray(),
        Deliveries=deliveries.ToArray(),Scope="Pinned author beam geometry and seed fork; actual source/body reuse and targets. Native request acceptance is not pixels or calibrated retail damage."
    };
    public void Clear()
    {
        foreach(var tether in tethers)tether?.Despawn();sources[1]?.CancelCast(CastCancelReason.Silent);sources[1]?.Despawn();
        Array.Clear(tethers);Array.Clear(sources);Array.Clear(identities);deliveries.Clear();attempted.Clear();
    }
}
