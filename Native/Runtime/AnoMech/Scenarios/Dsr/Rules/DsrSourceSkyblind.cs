using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Scenarios.Dsr.Rules;

public sealed class SourceSkyblindMark
{
    public int Slot { get; internal set; }
    public float AppliedAt { get; internal set; }
    public float ExpiresAt => AppliedAt+5;
    public float DropAt => AppliedAt+5.48f;
    public float HitAt => AppliedAt+7.98f;
    public bool NativeBound { get; internal set; }
    public bool Expired { get; internal set; }
    public bool Cancelled { get; internal set; }
    public Hazard? Puddle { get; internal set; }
    internal Hazard Wing=null!;
}

public sealed partial class DsrEncounter
{
    private readonly List<SourceSkyblindMark> sourceSkyblind=[];
    public IReadOnlyList<SourceSkyblindMark> SourceSkyblindMarks=>sourceSkyblind;
    internal bool IsSourceSkyblind(Hazard h)=>sourceSkyblind.Any(m=>ReferenceEquals(m.Puddle,h));
    private void MarkSourceSkyblind(Hazard h,int slot)
    {
        if(sourceSkyblind.Any(m=>m.Slot==slot&&Math.Abs(m.AppliedAt-h.Resolve)<.001f))return;
        sourceSkyblind.Add(new(){Slot=slot,AppliedAt=h.Resolve,Wing=h});
    }
    internal void ObserveSourceSkyblind(SourceSkyblindMark mark,bool valid,bool expired)
    {
        if(!sourceSkyblind.Contains(mark)||mark.Cancelled)return;
        if(!valid){mark.Cancelled=true;return;}
        mark.NativeBound=true;mark.Expired=expired;
    }
    private void TickSourceSkyblind()
    {
        foreach(var mark in sourceSkyblind)
        {
            if(mark.Cancelled||mark.Puddle!=null||Time<mark.DropAt)continue;
            if(!Party[mark.Slot].Alive){mark.Cancelled=true;continue;}
            if(!mark.NativeBound||!mark.Expired)
            {
                if(Time>=mark.HitAt)mark.Cancelled=true;
                continue;
            }
            var h=H(Shape.Circle,25370,"天之盲目到期落点",Party[mark.Slot].Position,mark.HitAt,3);
            h.Start=mark.DropAt;h.BaitedSlot=mark.Slot;mark.Puddle=h;
            h.Evidence="PinnedAsu: actual Brightwing hit -> Skyblind5s -> expired-owned-token+.48 -> current position -> 2.5s ground cast. Authored practice clock; audiovisual impact and base damage uncalibrated.";
        }
    }
}
