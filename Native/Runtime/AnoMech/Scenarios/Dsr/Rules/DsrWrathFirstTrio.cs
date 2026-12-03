using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Scenarios.Dsr.Rules;

public sealed record WrathStatusGain(int Slot,ushort Id,float ExpiresAt);

public enum WrathProfile { LegacyPractice, PinnedFirstTrio }

public sealed record WrathFirstTrioPlan(float SignalAt,float LightningAt,float DiveAt,float ChargeAt,float LeapAt,float BurstAt,
    float Bearing,Vec2 Dragon,Vec2 Ignasse,Vec2 Vellguine,Vec2 Paulecrain,int[] Tethered,int Defamation,int[] Lightning);

public sealed partial class DsrEncounter
{
    public WrathProfile WrathProfile { get; }
    public WrathFirstTrioPlan? PinnedWrathPlan { get; private set; }
    public bool WrathSignalsVisible { get; private set; }
    public IReadOnlyList<int> WrathLightningApplied=>wrathLightningApplied;
    private readonly List<int> wrathLightningApplied=new();
    private int[]? wrathBurstSources;

    private void ClearWrathFirstTrio(){PinnedWrathPlan=null;WrathSignalsVisible=false;wrathLightningApplied.Clear();wrathBurstSources=null;}
    private void PreparePinnedWrathPlan()
    {
        if(WrathProfile!=WrathProfile.PinnedFirstTrio||PinnedWrathPlan!=null)return;
        var signal=Timeline.FirstOrDefault(e=>e.Component=="P5WrathOfTheHeavensSkywardLeap");
        var charges=Timeline.FirstOrDefault(e=>e.Component=="P5WrathOfTheHeavensSpiralPierce");
        var lightning=Timeline.FirstOrDefault(e=>e.Component=="P5WrathOfTheHeavensChainLightning");
        var baits=Timeline.FirstOrDefault(e=>e.Component=="P5Cauterize1"&&e.Name=="Green marker bait");
        if(signal==null||charges==null||lightning==null||baits==null)return;
        var stream=random.Fork("DSR.P5.PinnedFirstTrio");var bearing=stream.Next(4)*MathF.PI/2;stream.NextBool();
        var order=stream.Shuffle(Enumerable.Range(0,8));var targets=stream.Shuffle(Enumerable.Range(0,8)).Take(2).ToArray();
        Vec2 At(float offset)=>new(MathF.Sin(bearing+offset)*23,-MathF.Cos(bearing+offset)*23);
        PinnedWrathPlan=new(signal.At,lightning.At,charges.At-.09f,charges.At,charges.At+.04f,baits.At+5.2f,
            bearing,At(0),At(MathF.PI/6),At(-MathF.PI/6),At(MathF.PI),order.Take(2).ToArray(),order[2],targets);
    }
    private void RevealPinnedWrathSignals()
    {
        if(PinnedWrathPlan is not{} p||WrathSignalsVisible)return;WrathSignalsVisible=true;
        var dive=H(Shape.Rect,27531,"首轮旋风冲",p.Dragon,p.DiveAt,facing:Vec2.Angle(new Vec2()-p.Dragon),length:60,width:5);
        dive.Evidence="Pinned author first-trio profile: original6s dive before original charges by0.09s; fixed existing charge clock rebased, not measured retail timing.";
        for(var i=0;i<2;i++)
        {
            var source=i==0?p.Ignasse:p.Vellguine;var h=H(Shape.Rect,27530,"螺旋枪诱导",source,p.ChargeAt,
                facing:Vec2.Angle(Party[p.Tethered[i]].Position-source),length:50,width:8,target:p.Tethered[i]);
            h.ActorKey=i==0?"SerIgnasse":"SerVellguine";h.FollowFacing=true;
        }
        Spread(29346,"苍穹之跃",p.LeapAt,24,new[]{p.Defamation});
    }
    private void ApplyPinnedWrathLightning()
    {
        if(PinnedWrathPlan is not{} p)return;
        foreach(var slot in p.Lightning.Where(slot=>Party[slot].Alive))
        {wrathLightningApplied.Add(slot);ObserveStatus(slot,2833,1,Math.Max(0,p.BurstAt-Time));}
        var cue=Emit(27535,"WrathLightning","Darkscale","雷光链：原始两目标",new Vec2(0,-28),-1);
        cue.SourceActorOID=0x3156;cue.ResolvedHitSlots=wrathLightningApplied.ToArray();cue.ReleaseAt=p.BurstAt;
    }
    private bool IsPinnedFirstHazard(Hazard h)=>WrathProfile==WrathProfile.PinnedFirstTrio&&PinnedWrathPlan is{} p&&
        (h.ActionId==27531&&Math.Abs(h.Resolve-p.DiveAt)<.001f||h.ActionId==27530&&Math.Abs(h.Resolve-p.ChargeAt)<.001f||
         h.ActionId==29346&&Math.Abs(h.Resolve-p.LeapAt)<.001f||h.ActionId==27536&&Math.Abs(h.Resolve-p.BurstAt)<.001f);
    private bool SuppressPinnedDeadTarget(Hazard h)
    {
        if(!IsPinnedFirstHazard(h)||h.TargetSlot<0)return false;
        if(h.ActionId==27536&&Time>=h.Resolve)
        {
            wrathBurstSources??=wrathLightningApplied.Where(slot=>Party[slot].Alive).ToArray();
            return !wrathBurstSources.Contains(h.TargetSlot);
        }
        return h.ActionId is 27530 or 29346 or 27536&&!Party[h.TargetSlot].Alive;
    }
    private bool ResolvePinnedWrath(Hazard h,PartyMember[] inside,Cue cue)
    {
        if(!IsPinnedFirstHazard(h))return false;
        var gains=new List<WrathStatusGain>();
        void Gain(PartyMember member,ushort id,float duration){ObserveStatus(member.Slot,id,1,duration);gains.Add(new(member.Slot,id,member.StatusExpires[id]));}
        if(h.ActionId==27530)
        {
            foreach(var member in inside)
                if(member.Slot!=h.TargetSlot)Fail(member.Slot,"螺旋枪：进入他人冲锋路径");
                else Gain(member,2941,11.96f);
            cue.WrathStatuses=gains.ToArray();return true;
        }
        if(h.ActionId==29346)
        {
            foreach(var member in inside)
            {
                if(member.Slot!=h.TargetSlot&&member.StatusStacks.ContainsKey(2941))Fail(member.Slot,"苍穹之跃：带魔法易伤重叠");
                if(member.Slot!=h.TargetSlot){Gain(member,2941,2.96f);Gain(member,2940,5.96f);}
            }
            cue.WrathStatuses=gains.ToArray();return true;
        }
        if(h.ActionId==27536)
        {
            foreach(var member in inside)
            {
                var overlaps=Hazards.Count(other=>other.ActionId==27536&&IsPinnedFirstHazard(other)&&other.TargetSlot>=0&&
                    (wrathBurstSources??[]).Contains(other.TargetSlot)&&Vec2.Distance(member.Position,Party[other.TargetSlot].Position)<=other.Radius);
                if(overlaps>1)Fail(member.Slot,"雷光链：重复承接两次爆发");
            }
            return true;
        }
        return false;
    }
}
