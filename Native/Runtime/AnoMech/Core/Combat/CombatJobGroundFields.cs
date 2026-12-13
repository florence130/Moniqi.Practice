#nullable enable
using System;using System.Collections.Generic;using System.Linq;using System.Numerics;using System.Text.Json;
namespace AnoMech.Core.Combat;
public sealed partial class CombatJobModelBridge
{
    private readonly Dictionary<(string Instance,CombatActorToken Target,ushort Status),double> fieldStatuses=[];
    private object[]? FieldTargets(string sequence)
    {
        if(!pendingGroundPlacements.TryGetValue(sequence,out var p)||p.Rule.Kind!="periodic")return null;
        return p.Recipients.Select(t=>(object)new{token=t.InstanceId.ToString("N"),inside=InField(p,t)}).ToArray();
    }
    private bool InField(GroundPlacement p,CombatActorToken target)=>transport.TryRead(target,out var actor,out _)&&actor is{Alive:true,PartyMember:true,Hostile:false}&&Vector3.Distance(p.Position,actor.Position)<=p.Rule.HealingRadius+actor.HitboxRadius;
    private void SynchronizeFieldGeometry()
    {
        if (pendingGroundPlacements.Count == 0 && groundPlacements.Count == 0) return;
        foreach (var placement in pendingGroundPlacements.Values.Concat(groundPlacements.Values))
        {
            if (placement.Rule.Kind != "periodic") continue;
            int mask = 0;
            for (int i = 0; i < placement.Recipients.Length; i++)
                if (InField(placement, placement.Recipients[i])) mask |= 1 << i;
            if (mask == placement.LastInsideMask) continue;
            var inside = Enumerable.Range(1, placement.Recipients.Length).Where(index => (mask & (1 << (index - 1))) != 0).ToArray();
            var result = dispatch(new { op = "fieldGeometry", id, instance = placement.Instance, inside });
            if (result.GetProperty("updated").GetBoolean()) placement.LastInsideMask = mask;
        }
    }
    private bool ApplyFieldApplication(JsonElement emitted)
    {
        var potency=emitted.GetProperty("args")[0];var origin=Origin(emitted)!;
        if(!pendingGroundPlacements.TryGetValue(origin,out var p)||p.Rule.Kind!="periodic")return false;
        var field=potency.GetProperty("groundField");
        if(field.GetProperty("instance").GetString()!=p.Instance||field.GetProperty("resource").GetString()!=p.Rule.Resource||potency.GetProperty("actionId").GetUInt32()!=p.Rule.PlacementAction)throw new InvalidOperationException("Ground field application lost its original placement identity.");
        return ReleaseStatusInput(origin,p.Rule.PlacementAction,source);
    }
    private void RetireGroundField(GroundPlacement p)
    {
        dispatch(new{op="retireField",id,instance=p.Instance});
        if(transport is ICombatGroundFieldTransport statuses)foreach(var key in fieldStatuses.Keys.Where(k=>k.Instance==p.Instance).ToArray()){statuses.RemoveGroundFieldStatus(source,key.Target,key.Status);fieldStatuses.Remove(key);}
    }
    private void SynchronizeFieldStatuses()
    {
        if(transport is not ICombatGroundFieldTransport statuses||!snapshot.TryGetProperty("groundFields",out var fields))return;
        var wanted=new HashSet<(string Instance,CombatActorToken Target,ushort Status)>();var now=snapshot.GetProperty("time").GetDouble();
        foreach(var p in groundPlacements.Values.Where(p=>p.Rule.Kind=="periodic").ToArray())
        {
            var state=fields.EnumerateArray().SingleOrDefault(f=>f.GetProperty("instance").GetString()==p.Instance);
            if(state.ValueKind!=JsonValueKind.Object||state.GetProperty("retired").GetBoolean())continue;
            foreach(var row in state.GetProperty("recipients").EnumerateArray())
            {
                var index=row.GetProperty("index").GetInt32()-1;if(index<0||index>=p.Recipients.Length||row.GetProperty("token").GetString()!=p.Recipients[index].InstanceId.ToString("N"))throw new InvalidOperationException("Ground field status recipient changed its frozen identity.");
                var target=p.Recipients[index];var remaining=row.GetProperty("remaining").GetDouble();
                if(profile.Level<p.Rule.StatusMinimumLevel||row.GetProperty("value").GetDecimal()<=0||remaining<=0||!transport.TryRead(target,out var receiver,out _)||receiver is not{Alive:true})continue;
                var key=(p.Instance,target,p.Rule.RecipientStatus);wanted.Add(key);var end=now+remaining;
                if(fieldStatuses.TryGetValue(key,out var previous)&&Math.Abs(previous-end)<=.2&&statuses.PeriodicStatusState(source,target,key.Item3)==CombatPeriodicStatusState.Active)continue;
                if(!statuses.CanAttachGroundFieldStatus(source,target,key.Item3,out var reason)){GroundEffectReason=reason;continue;}
                if(!statuses.AddGroundFieldStatus(source,target,key.Item3,(float)remaining))throw new InvalidOperationException("Ground field recipient status failed its ownership check.");fieldStatuses[key]=end;
            }
            if(state.GetProperty("remaining").GetDouble()<=0&&!state.GetProperty("recipients").EnumerateArray().Any(t=>t.GetProperty("value").GetDecimal()>0))
            {RetireGroundField(p);groundPlacements.Remove(p.Rule.Resource);}
        }
        foreach(var key in fieldStatuses.Keys.Where(k=>!wanted.Contains(k)).ToArray()){statuses.RemoveGroundFieldStatus(source,key.Target,key.Status);fieldStatuses.Remove(key);}
    }
    private void ClearGroundFields()
    {foreach(var p in pendingGroundPlacements.Values.Concat(groundPlacements.Values).Where(p=>p.Rule.Kind=="periodic").DistinctBy(p=>p.Instance).ToArray())RetireGroundField(p);}
}
