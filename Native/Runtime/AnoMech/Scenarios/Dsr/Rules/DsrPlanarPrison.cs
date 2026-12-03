using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Scenarios.Dsr.Rules;

public sealed record PlanarPrisonPlan
{
    public Vec2 Centre=>new(-11,0);
    public Vec2 Charibert=>new(-11,5);
    public Vec2 Zephirin=>new(22,0);
    public Vec2 Haurchefant=>new(2,0);
    public const float UnverifiedRadius=9;
    public const float ReturnAt=1.34f,CaptureAt=3.57f,CircleAt=3.88f,ImprisonAt=3.97f,EmpowerAt=4.37f,
        ActiveAt=5.52f,EnableCircleAt=6.54f,HaurchefantAt=12.65f,SpearReleaseAt=13.54f,
        HaurchefantRetireAt=28.08f,ReleaseAt=36.58f,DisableCircleAt=38.9f,RetireCircleAt=39.4f;
}

public sealed partial class DsrEncounter
{
    public PlanarPrisonPlan? PlanarPrison { get; private set; }
    private readonly HashSet<string> prisonEvents=[];
    private readonly HashSet<int> escapedPrison=[];
    private readonly HashSet<Cue> prisonCues=[];
    internal bool IsPrisonCue(Cue cue)=>prisonCues.Contains(cue);
    private void InitializePrison()
    {
        prisonEvents.Clear();escapedPrison.Clear();prisonCues.Clear();
        PlanarPrison=SourcePureHeart&&Phase==Phase.P1PureHeart?new():null;
        if(PlanarPrison is{} plan&&FindActor("SerCharibert")is{} actor)actor.Position=plan.Charibert;
    }
    private void TickPrison()
    {
        if(PlanarPrison is not{} plan)return;
        Event("PrisonCapture",25313,"PrisonGrinnaux",0x313A,plan.Centre,PlanarPrisonPlan.CaptureAt,
            ()=>Party.Where(p=>p.Alive&&Vec2.Distance(p.Position,plan.Centre)<=70).Select(p=>p.Slot).ToArray());
        Event("PrisonSpearCast",25314,"PrisonZephirin",0x3130,plan.Zephirin,PlanarPrisonPlan.CaptureAt,()=>[]);
        Event("PrisonImprison",0,"PrisonGrinnaux",0x313A,plan.Centre,PlanarPrisonPlan.ImprisonAt,()=>Party.Where(p=>p.Alive).Select(p=>p.Slot).ToArray());
        Event("PrisonEmpower",0,"SerCharibert",0x313B,plan.Charibert,PlanarPrisonPlan.EmpowerAt,()=>[]);
        Event("PrisonSpearRelease",25314,"PrisonZephirin",0x3130,plan.Zephirin,PlanarPrisonPlan.SpearReleaseAt,
            ()=>Party.Where(p=>p.Alive&&p.Position.X>=0&&p.Position.X<=22&&Math.Abs(p.Position.Y)<=5).Select(p=>p.Slot).ToArray());
        Event("PrisonRelease",0,"PrisonGrinnaux",0x313A,plan.Centre,PlanarPrisonPlan.ReleaseAt,()=>[]);
        if(Time<PlanarPrisonPlan.ActiveAt||Time>=PlanarPrisonPlan.ReleaseAt)return;
        foreach(var member in Party.Where(p=>p.Alive))
        {
            if(Vec2.Distance(member.Position,plan.Centre)>PlanarPrisonPlan.UnverifiedRadius)
            {
                if(escapedPrison.Add(member.Slot))Fail(member.Slot,"牢狱边界：越出原作者9m练习范围（未校准）");
            }
            else escapedPrison.Remove(member.Slot);
        }
        void Event(string kind,int action,string key,uint oid,Vec2 origin,float at,Func<int[]> hits)
        {
            if(Time<at||!prisonEvents.Add(kind))return;
            var cue=Emit(action,kind,key,kind,origin,-1);cue.SourceActorOID=oid;cue.ReleaseAt=at;cue.ResolvedHitSlots=hits();
            prisonCues.Add(cue);
        }
    }
}
