#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Scenarios.Dsr.Rules;

public sealed record PureHeartSpearPlan(Vec2 Position,float BornAt,float FirstPulse,float Interval,int Count,float RetireAt);

public sealed partial class DsrEncounter
{
    public bool SourcePureHeart { get; }
    public PureHeartSpearPlan PureHeartSpear { get; private set; }
    private readonly HashSet<Cue> pureHeartSpearCues=new();
    private int pureHeartPulseCount;
    private Vec2 pureHeartSpearPosition;
    private float? pureHeartSpearRadius;
    internal bool IsPureHeartSpearCue(Cue cue)=>pureHeartSpearCues.Contains(cue);
    private void ClearPureHeartSpear()
    {PureHeartSpear=null;pureHeartSpearCues.Clear();pureHeartPulseCount=0;pureHeartSpearRadius=null;pureHeartSpearPosition=new Vec2();}
    private void InitializePureHeartSpear()
    {
        if(!SourcePureHeart||Phase!=Phase.P1PureHeart)return;
        var cast=Timeline.FirstOrDefault(e=>e.Kind=="CastStart"&&e.ActionId==25316);
        var end=Timeline.FirstOrDefault(e=>e.Kind=="Untargetable"&&e.Name=="Disappear");
        if(cast==null||end==null)return;
        PureHeartSpear=new(new Vec2(3,0),cast.At+(122.30f-112.84f),cast.At+(124.11f-112.84f),1.07f,7,end.At);
        pureHeartSpearPosition=PureHeartSpear.Position;
    }
    public void ObservePureHeartSpear(Vec2 position,float? radius)
    {
        if(PureHeartSpear==null||!float.IsFinite(position.X)||!float.IsFinite(position.Y))return;
        pureHeartSpearPosition=position;
        pureHeartSpearRadius=radius is >0&&float.IsFinite(radius.Value)?radius:null;
    }
    private void TickPureHeartSpear()
    {
        if(PureHeartSpear is not{} plan)return;
        while(pureHeartPulseCount<plan.Count&&Time>=plan.FirstPulse+pureHeartPulseCount*plan.Interval)
        {
            float at=plan.FirstPulse+pureHeartPulseCount++*plan.Interval;
            var cue=Emit(25315,"Raidwide","PureHeartSpear","纯洁心灵·战女神之枪冲击波",pureHeartSpearPosition,-1);
            cue.ReleaseAt=at;cue.SourceActorOID=0x2E22;
            cue.ResolvedHitSlots=pureHeartSpearRadius is{} radius?Party.Where(p=>p.Alive&&Vec2.Distance(p.Position,pureHeartSpearPosition)<=radius).Select(p=>p.Slot).ToArray():Array.Empty<int>();
            pureHeartSpearCues.Add(cue);
        }
    }
}
