#nullable disable
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Scenarios.Dsr.Rules;

public enum WrothFlameProfile { LegacyPractice, PinnedWrothFlames }

public sealed partial class DsrEncounter
{
    public WrothFlameProfile WrothProfile { get; }
    private readonly Dictionary<Hazard,int> wrothAssignments=new();
    private readonly Dictionary<Hazard,PartyMember[]> wrothHits=new();
    private readonly HashSet<Hazard> wrothDeadTargets=new();
    private int wrothSpreadMask;
    public int WrothNavigationMask(Hazard hazard)=>wrothAssignments.TryGetValue(hazard,out var mask)?mask:hazard.AllowedMask;
    internal bool IsSourceWroth(Hazard hazard)=>wrothAssignments.ContainsKey(hazard);
    private void ClearSourceWroth(){wrothAssignments.Clear();wrothHits.Clear();wrothDeadTargets.Clear();wrothSpreadMask=0;}
    private void PrepareSourceWroth(float resolve)
    {
        if(WrothProfile!=WrothFlameProfile.PinnedWrothFlames)return;
        var flames=Hazards.Where(h=>h.ActionId is 29739 or 29740&&System.Math.Abs(h.Resolve-resolve)<.001f).ToArray();
        wrothSpreadMask=flames.Where(h=>h.ActionId==29739).Aggregate(0,(mask,h)=>mask|(1<<h.TargetSlot));
        foreach(var h in flames)
        {
            wrothAssignments.Add(h,h.AllowedMask);
            if(h.ActionId==29740)h.AllowedMask=255&~wrothSpreadMask;
        }
    }
    private void SnapshotSourceWroth()
    {
        foreach(var h in wrothAssignments.Keys.Where(h=>!h.Resolved&&Time>=h.Resolve&&!wrothHits.ContainsKey(h)))
        {
            if(!Party[h.TargetSlot].Alive){wrothDeadTargets.Add(h);wrothHits.Add(h,System.Array.Empty<PartyMember>());continue;}
            h.Origin=Party[h.TargetSlot].Position;
            wrothHits.Add(h,Party.Where(p=>p.Alive&&h.Contains(p.Position)).ToArray());
        }
    }
    private bool ResolveSourceWroth(Hazard h,PartyMember[] inside)
    {
        if(!IsSourceWroth(h))return false;
        if(h.ActionId==29739)
        {foreach(var p in inside.Where(p=>p.Slot!=h.TargetSlot))Fail(p.Slot,h.Label+"：分散重叠");return true;}
        if(inside.Length<h.RequiredCount||inside.Length>h.MaxCount)Fail(-1,h.Label+"：人数错误（"+inside.Length+"/"+h.RequiredCount+"）");
        foreach(var p in inside)
        {
            if((wrothSpreadMask&(1<<p.Slot))!=0)Fail(p.Slot,h.Label+"：散开状态不允许承接");
            if(wrothHits.Count(pair=>pair.Key.ActionId==29740&&!wrothDeadTargets.Contains(pair.Key)&&pair.Value.Any(member=>member.Slot==p.Slot))>1)
                Fail(p.Slot,h.Label+"：同时承接两个分摊");
        }
        return true;
    }
}
