using System;
using System.Collections.Generic;
using System.Linq;
namespace AnoMech.Scenarios.Dsr.Rules;

public sealed record SourceBroadSwingPlan(Cue CastCue,float CastAt,int ActionId,Vec2 Origin,float Facing,Hazard[] Slashes);
public sealed partial class DsrEncounter
{
    private readonly List<SourceBroadSwingPlan> sourceBroadSwings=[];
    public IReadOnlyList<SourceBroadSwingPlan> SourceBroadSwings=>sourceBroadSwings;
    internal bool IsSourceBroadSwing(Hazard h)=>sourceBroadSwings.Any(p=>p.Slashes.Contains(h));
    private void PrepareBroadSwing(MechanicEvent e,Actor actor,int aid,Cue cue)
    {
        if(!SourcePureHeart||Phase!=Phase.P2Thordan)
        {
            for(int i=0;i<3;i++)H(Shape.Cone,25538,"宽剑挥击 "+(i+1),actor.Position,e.At+3+i*1.4f,40,
                facing:(aid==25536?1:-1)*(i==0?2.0944f:i==1?-2.0944f:0),angle:(float)Math.PI/3);
            return;
        }
        var facing=actor.Facing;var sign=aid==25537?1:-1;var slashes=new Hazard[3];
        for(int i=0;i<3;i++)slashes[i]=H(Shape.Cone,25538,"宽剑挥击 "+(i+1),actor.Position,e.At+3.8f+i,40,
            facing:facing+(i==0?sign*MathF.PI/3:i==1?-sign*MathF.PI/3:MathF.PI),angle:MathF.PI/3);
        cue.Facing=facing;cue.HasFacing=true;cue.TargetSlot=-1;cue.TargetKey="";
        sourceBroadSwings.Add(new(cue,e.At,aid,actor.Position,facing,slashes));
    }
}
