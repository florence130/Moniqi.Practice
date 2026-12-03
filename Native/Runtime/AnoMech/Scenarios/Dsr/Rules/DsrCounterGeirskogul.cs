using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Scenarios.Dsr.Rules;

public sealed class CounterGeirskogul(int tower,Vec2 origin,float cast,float resolve)
{
    public int Tower{get;}=tower;
    public Vec2 Origin{get;internal set;}=origin;
    public float CastAt{get;}=cast;
    public float ResolveAt{get;}=resolve;
    public bool Cancelled{get;internal set;}
    public int BaitedSlot{get;internal set;}=-1;
    public Hazard? Hazard{get;internal set;}
}

public sealed partial class DsrEncounter
{
    public IReadOnlyList<CounterGeirskogul> CounterGeirskoguls=>counterGeirskoguls;
    private readonly List<CounterGeirskogul> counterGeirskoguls=[];
    private readonly Dictionary<int,(Vec2 Position,bool Alive)> counterSources=[];
    private (Vec2 Position,bool Alive)[]? counterResolution;
    private void ClearCounterGeirskoguls(){counterGeirskoguls.Clear();counterSources.Clear();counterResolution=null;}
    public void ObserveCounterGeirskogulSource(int tower,Vec2 position,bool alive)
    {if(Phase==Phase.P3Nidhogg&&SoulProfile==SoulTetherProfile.PinnedSoulTether&&tower is >=0 and <4)counterSources[tower]=(position,alive);}
    private void TickCounterGeirskoguls()
    {
        if(SoulPlan is not{} plan)return;
        if(counterGeirskoguls.Count==0)
            for(var tower=0;tower<4;tower++)if(tower!=plan.QuietTower)
                counterGeirskoguls.Add(new(tower,Ring((tower+.5f)*MathF.PI/2,12),plan.ResolvesAt-4.42f,plan.ResolvesAt+.04f));
        foreach(var line in counterGeirskoguls)
        {
            if(line.Cancelled)continue;
            if(counterSources.TryGetValue(line.Tower,out var observed))
            {
                if(!observed.Alive){line.Cancelled=true;if(line.Hazard!=null)line.Hazard.Resolved=true;continue;}
                if(line.Hazard==null)line.Origin=observed.Position;
            }
            if(Time<line.CastAt||line.Hazard!=null)continue;
            var target=Party.Where(p=>p.Alive).OrderBy(p=>Vec2.Distance(p.Position,line.Origin)).ThenBy(p=>p.Slot).FirstOrDefault();
            if(target==null){line.Cancelled=true;continue;}
            line.BaitedSlot=target.Slot;
            var h=H(Shape.Rect,26378,"人头塔后武神枪",line.Origin,line.ResolveAt,facing:Vec2.Angle(target.Position-line.Origin),length:62,width:4,target:target.Slot);
            h.ActorKey="CounterGeirskogul:"+line.Tower;h.BaitedSlot=target.Slot;
            h.Evidence="Pinned original non-quiet counter-tower drake: closest living target at cast start, locked orientation,62m/fullwidth8. Source86.68/91.14 mapped relative to unchanged Soul91.2; no change to Legacy.";
            line.Hazard=h;
        }
        if(counterResolution==null&&counterGeirskoguls.Any(line=>Time>=line.ResolveAt))counterResolution=Party.Select(p=>(p.Position,p.Alive)).ToArray();
    }
    public bool IsCounterGeirskogul(Hazard h)=>counterGeirskoguls.Any(line=>ReferenceEquals(line.Hazard,h));
    private PartyMember[] CounterGeirskogulHits(Hazard h)=>counterResolution!.Select((p,i)=>(p,i))
        .Where(x=>x.p.Alive&&h.Contains(x.p.Position)).Select(x=>Party[x.i]).ToArray();
    private bool ResolveCounterGeirskogul(Hazard h,PartyMember[] hits,Cue cue)
    {
        if(!IsCounterGeirskogul(h))return false;cue.SourceActorOID=0x313E;
        foreach(var hit in hits)Fail(hit.Slot,"人头塔后武神枪：命中");
        return true;
    }
}
