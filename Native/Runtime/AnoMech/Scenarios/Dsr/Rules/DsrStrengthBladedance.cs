using System;
using System.Collections.Generic;

namespace AnoMech.Scenarios.Dsr.Rules;

public sealed partial class DsrEncounter
{
    private sealed record StrengthSource(Vec2 Position,bool Alive);
    private readonly Dictionary<uint,StrengthSource> strengthSources=new();
    private readonly List<Hazard> strengthBladedance=new();
    private bool strengthSourcesObserved;
    public IReadOnlyList<Hazard> StrengthBladedanceHazards=>strengthBladedance;

    public void ObserveStrengthSource(uint oid,Vec2 position,bool alive)
    {
        if(Phase!=Phase.P2Thordan||oid is not(0x3139 or 0x3158))return;
        strengthSourcesObserved=true;
        strengthSources[oid]=new(position,alive);
    }

    private void ClearStrengthBladedance()
    {strengthSources.Clear();strengthBladedance.Clear();strengthSourcesObserved=false;}

    private void PrepareStrengthBladedance(float bashAt)
    {
        float[] offsets=[3.05f,3.51f,3.96f,4.40f,4.86f,5.30f];
        for(var i=0;i<2;i++)
        {
            uint oid=i==0?0x3139u:0x3158u;
            var origin=new Vec2(i==0?-20:20,14);
            if(!strengthSourcesObserved)strengthSources[oid]=new(origin,true);
            for(var hit=0;hit<offsets.Length;hit++)
            {
                var h=H(Shape.Cone,25299,$"圣光剑舞坦克（第{hit+1}击）",origin,bashAt+offsets[hit],16,
                    facing:Vec2.Angle(Party[i].Position-origin),angle:(float)Math.PI/4,target:i);
                h.FollowFacing=true;h.FollowStrengthSource=oid;
                h.Evidence="Original 16m/90-degree full cone; six observed relative hit anchors rebased onto the unchanged fixed P2 bash profile. Numeric damage and short-tether threshold remain uncalibrated.";
                strengthBladedance.Add(h);
            }
        }
    }

    private bool TrackStrengthSource(Hazard h)
    {
        if(h.FollowStrengthSource==0)return true;
        if(!strengthSources.TryGetValue(h.FollowStrengthSource,out var source)||!source.Alive||
            h.TargetSlot<0||!Party[h.TargetSlot].Alive)
        {
            if(Time>=h.Resolve)h.Resolved=true;
            return false;
        }
        h.Origin=source.Position;
        return true;
    }

    private void ResolveStrengthBash(Hazard h,int[] livingHits)
    {
        if(Phase!=Phase.P2Thordan||h.ActionId!=25297||h.TargetSlot is <0 or >1)return;
        foreach(var slot in livingHits)ObserveStatus(slot,3165,1,5.96f);
        if(Party[h.TargetSlot].Alive)ObserveStatus(h.TargetSlot,3165,1,5.96f);
        if(strengthSourcesObserved)return;
        var delta=Party[h.TargetSlot].Position-h.Origin;
        var landing=Party[h.TargetSlot].Position-(delta.Length>0?delta.Normalized*5:new Vec2());
        strengthSources[h.TargetSlot==0?0x3139u:0x3158u]=new(landing,true);
    }
}
