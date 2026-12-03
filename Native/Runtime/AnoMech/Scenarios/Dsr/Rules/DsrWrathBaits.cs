using System;
using System.Linq;

namespace AnoMech.Scenarios.Dsr.Rules;

public sealed partial class DsrEncounter
{
    private bool PrepareSourceWrathBaits(float at,int unusedLegacyDiveTarget)
    {
        if(!SourcePureHeart||WrathProfile!=WrathProfile.PinnedFirstTrio)return false;
        if(PinnedWrathPlan is not{} plan)return true;
        var stream=random.Fork("DSR.P5.SourceWrathBaits");
        var marked=plan.Tethered.Append(plan.Defamation).ToArray();
        var diveCandidates=Party.Where(p=>p.Alive&&!marked.Contains(p.Slot)).ToArray();
        var diveTarget=diveCandidates.Length==0?-1:diveCandidates[stream.Next(diveCandidates.Length)].Slot;
        int Pick(bool liquid)
        {
            var eligible=Party.Where(p=>p.Alive&&!wrathLightningApplied.Contains(p.Slot)&&!p.StatusStacks.ContainsKey(2833)&&
                (liquid?!marked.Contains(p.Slot)&&p.Slot!=diveTarget&&!p.StatusStacks.ContainsKey(2941):marked.Contains(p.Slot)||p.Slot==diveTarget)).ToArray();
            return eligible.Length==0?-1:eligible[stream.Next(eligible.Length)].Slot;
        }
        var liquidTarget=Pick(true);var altarTarget=Pick(false);
        var source=new Vec2(0,-28);
        if(diveTarget>=0)H(Shape.Rect,27533,"龙炎俯冲诱导",source,at+6,facing:Vec2.Angle(Party[diveTarget].Position-source),length:48,width:10,target:diveTarget);
        H(Shape.Rect,27534,"龙炎俯冲固定",new Vec2(-28,10),at+6,facing:(float)Math.PI/2,length:48,width:10);
        Spread(27536,"连环闪电",at+5.2f,5,wrathLightningApplied.Where(slot=>Party[slot].Alive));
        for(var i=0;i<5;i++)
        {
            var castAt=at+i*1.1f;
            Schedule(castAt,()=>
            {
                if(liquidTarget<0||!Party[liquidTarget].Alive)return;
                var h=H(Shape.Circle,27537,"液态天狱",Party[liquidTarget].Position,Time+1.1f,6);
                h.BaitedSlot=liquidTarget;h.PersistentFrom=h.Resolve+1.5f;h.PersistentUntil=h.Resolve+10.8f;
                h.Evidence="Source-profile original unmarked recipient excluding actual lightning/magic vulnerability and repeated same-target position snapshots; retained practice clocks/puddle window, not retail server or audiovisual timing.";
            });
        }
        for(var i=0;i<4;i++)
        {
            var castAt=at+i;
            Schedule(castAt,()=>
            {
                if(altarTarget<0||!Party[altarTarget].Alive)return;
                var h=H(Shape.Circle,25573,"祭坛火焰",Party[altarTarget].Position,Time+4,8);h.BaitedSlot=altarTarget;
                h.Evidence="Source-profile original tether/blue/divebomb recipient excluding actual lightning for four separately snapshotted ground casts; retained practice clocks, not retail timing.";
            });
        }
        return true;
    }
}
