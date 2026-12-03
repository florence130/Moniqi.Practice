using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Scenarios.Dsr.Rules;

public enum SoulTetherProfile { LegacyPractice, PinnedSoulTether }
public sealed record SoulTetherPlan(float AppearsAt,float ResolvesAt,int QuietTower,int[] InitialTargets,Vec2 QuietOrigin);
public sealed class SoulTetherState(int index,int initial)
{
    public int Index{get;}=index;
    public int InitialTarget{get;}=initial;
    public int Target{get;internal set;}=initial;
    public bool Revealed{get;internal set;}
    public bool Locked{get;internal set;}
    public bool Cancelled{get;internal set;}
    public bool Resolved{get;internal set;}
    public Hazard? Hazard{get;internal set;}
}

public sealed partial class DsrEncounter
{
    public SoulTetherProfile SoulProfile{get;}
    public SoulTetherPlan? SoulPlan{get;private set;}
    public IReadOnlyList<SoulTetherState> SoulTethers=>soulTethers;
    private readonly List<SoulTetherState> soulTethers=[];
    private readonly Dictionary<int,(Vec2 Position,bool Alive)> soulSources=[];
    private (Vec2 Position,bool Alive)[]? soulResolution;

    private void ClearSoulTethers(){SoulPlan=null;soulTethers.Clear();soulSources.Clear();soulResolution=null;}
    public void ObserveSoulTetherSource(int index,Vec2 position,bool alive)
    {if(Phase==Phase.P3Nidhogg&&SoulProfile==SoulTetherProfile.PinnedSoulTether&&index is 0 or 1)soulSources[index]=(position,alive);}
    private void PrepareSoulPlan()
    {
        if(Phase!=Phase.P3Nidhogg||SoulProfile!=SoulTetherProfile.PinnedSoulTether||SoulPlan!=null)return;
        var clock=Timeline.FirstOrDefault(e=>e.Component=="P3SoulTether");if(clock==null)return;
        var stream=random.Fork("DSR.P3.PinnedSoulTether");var quiet=stream.Next(4);var targets=stream.Shuffle(Enumerable.Range(2,6)).Take(2).ToArray();
        SoulPlan=new(clock.At-7.14f,clock.At,quiet,targets,Ring((quiet+.5f)*MathF.PI/2,12));
        soulTethers.AddRange(targets.Select((slot,i)=>new SoulTetherState(i,slot)));
    }
    private Vec2 SoulSourcePosition(int index)=>soulSources.TryGetValue(index,out var source)?source.Position:
        index==0?FindActor("BossP3")?.Position??new Vec2():SoulPlan!.QuietOrigin;
    private bool SoulSourceAlive(int index)=>soulSources.TryGetValue(index,out var source)?source.Alive:index!=0||FindActor("BossP3")is{HP:>0};
    private void TickSoulTethers()
    {
        if(SoulPlan is not{} plan||Time<plan.AppearsAt)return;
        foreach(var state in soulTethers)
        {
            if(state.Cancelled||state.Resolved)continue;
            if(!SoulSourceAlive(state.Index)||!Party[state.Target].Alive)
            {state.Cancelled=true;if(state.Hazard!=null)state.Hazard.Resolved=true;continue;}
            if(!state.Revealed)
            {
                state.Revealed=true;
                var h=H(Shape.Circle,26396,"灵魂连线坦克",Party[state.Target].Position,plan.ResolvesAt,5,target:state.Target);
                h.ActorKey=state.Index==0?"BossP3":"SoulQuietDrake";h.FollowTarget=true;state.Hazard=h;
                h.Evidence="Pinned Asu physical tank interception:0.5m half-width/2m source clearance, one tank takeover. Current91.2hit/radius5/mitigation rehearsal retained; target and quiet-tower seed fork is not a measured server distribution.";
            }
            if(state.Locked)continue;
            var holder=Party[state.Target];var direction=SoulSourcePosition(state.Index)-holder.Position;var length=direction.Length-2;
            if(length<=0)continue;var forward=direction.Normalized;
            var taker=Party.Take(2).Where(tank=>tank.Alive&&tank.Slot!=state.Target&&!soulTethers.Any(other=>!other.Cancelled&&other.Target==tank.Slot))
                .Where(tank=>{var d=tank.Position-holder.Position;var along=Vec2.Dot(d,forward);var across=Math.Abs(d.X*forward.Y-d.Y*forward.X);
                    return along>=0&&along<=length&&across<=.5f&&d.Length>.5f;})
                .OrderBy(tank=>Vec2.Distance(tank.Position,holder.Position)).ThenBy(tank=>tank.Slot).FirstOrDefault();
            if(taker==null)continue;state.Target=taker.Slot;state.Locked=true;state.Hazard!.TargetSlot=taker.Slot;
        }
        if(Time>=plan.ResolvesAt&&soulResolution==null)soulResolution=Party.Select(p=>(p.Position,p.Alive)).ToArray();
    }
    private SoulTetherState? SoulState(Hazard h)=>soulTethers.FirstOrDefault(s=>ReferenceEquals(s.Hazard,h));
    private PartyMember[] SoulHits(Hazard h)
    {
        var snapshot=soulResolution!;
        return snapshot.Select((p,i)=>(p,i)).Where(x=>x.p.Alive&&
            Vec2.Distance(x.p.Position,snapshot[h.TargetSlot].Position)<=h.Radius).Select(x=>Party[x.i]).ToArray();
    }
    private bool ResolveSoulHazard(Hazard h,PartyMember[] hits,Cue cue)
    {
        if(SoulState(h)is not{} state)return false;
        state.Resolved=true;cue.SourceActorOID=state.Index==0?0x313Du:0x313Eu;
        foreach(var member in hits)
            if(member.Slot>1)Fail(member.Slot,"灵魂连线：必须由坦克承接");
            else if(member.MitigationUntil<Time&&!member.ObservedDamageReduction)Fail(member.Slot,"灵魂连线坦克：沿用练习减伤门槛");
        return true;
    }
}
