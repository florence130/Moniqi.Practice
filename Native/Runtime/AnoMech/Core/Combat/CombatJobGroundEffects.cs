#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private sealed record GroundPlacement(CombatGroundEffectRule Rule,string Instance,string Origin,Vector3 Position,ImmutableArray<CombatActorToken> Recipients=default)
    {
        internal readonly HashSet<string> IncomingOrigins = [];
        internal int LastInsideMask = -1;
        internal int LastProjectedCount = -1;
    }
    private readonly Dictionary<string,GroundPlacement> pendingGroundPlacements=[];
    private readonly Dictionary<string,GroundPlacement> groundPlacements=[];
    public string? GroundEffectReason{get;private set;}
    public CombatJobActionMetadata? NativeMetadata(uint actionId)=>nativeData?.Action(actionId)??metadata(actionId);
    private string? PrepareGroundPlacement(CombatJobModelAction skill,string sequence,Vector3? position,CombatActorState caster)
    {
        var rule=CombatGroundEffectRules.Embedded.Placement(job,skill.ActionId,profile.Level);
        if(rule==null)return null;
        if(position is not{} point||!float.IsFinite(point.X)||!float.IsFinite(point.Y)||!float.IsFinite(point.Z)||
            Vector3.Distance(caster.Position,point)>rule.PlacementRange+caster.HitboxRadius)
            throw new InvalidOperationException("A ground action requires its actual finite, in-range accepted native position.");
        if(rule.Kind=="periodic"&&NativeMetadata(skill.ActionId) is not{HasTargetPermissions:true,CastType:7})throw new InvalidOperationException("A reviewed ground field requires its actual native area action.");
        var placement=new GroundPlacement(rule,Guid.NewGuid().ToString("N"),sequence,point,rule.Kind=="periodic"?friendlyParty:default);
        pendingGroundPlacements.Add(sequence,placement);return placement.Instance;
    }
    private Vector3 ReleasePosition(string sequence,Vector3 fallback)=>pendingGroundPlacements.TryGetValue(sequence,out var placement)?placement.Position:fallback;
    private void ConfirmGroundPlacement(string sequence)
    {
        if(!pendingGroundPlacements.Remove(sequence,out var placement))return;
        var result=dispatch(new{op="confirmGroundEffect",id,origin=sequence,instance=placement.Instance});
        if(!result.GetProperty("confirmed").GetBoolean())throw new InvalidOperationException("The ground instance was not confirmed by its source resource.");
        groundPlacements[placement.Rule.Resource]=placement;
        GroundEffectReason=placement.Rule.Kind=="periodic"?"Ground field confirmed; periodic HP follows original callbacks and actual field recipients.":"Ground position confirmed; healing uses the original source pet normalization.";
        SynchronizeGroundRecipients();
    }
    private ImmutableArray<CombatActorToken> GroundRecipients(GroundPlacement placement)=>friendlyParty.Where(token=>
        transport.TryRead(token,out var actor,out _)&&actor is{Alive:true,Hostile:false}&&(token==source||actor.PartyMember)&&
        Vector3.Distance(placement.Position,actor.Position)<=placement.Rule.HealingRadius+actor.HitboxRadius).ToImmutableArray();
    private void SynchronizeGroundRecipients()
    {
        SynchronizeFieldGeometry();
        if(groundPlacements.Count==0)return;
        var alive=transport.TryRead(source,out var caster,out _)&&caster is{Alive:true};
        foreach(var pair in groundPlacements.ToArray())
        {
            var placement=pair.Value;
            var retainedEvent=pendingEvents.Any(e=>e.GetProperty("args")[0].TryGetProperty("groundEffect",out var effect)&&effect.ValueKind==JsonValueKind.Object&&effect.GetProperty("instance").GetString()==placement.Instance);
            if(placement.Rule.Kind=="periodic")
            {if(!alive){RetireGroundField(placement);groundPlacements.Remove(pair.Key);}continue;}
            if(!alive||Resource(pair.Key)<=0&&!retainedEvent)
            {
                groundPlacements.Remove(pair.Key);
                dispatch(new{op="retireGroundEffect",id,resource=pair.Key,instance=placement.Instance});
                continue;
            }
            if(Resource(pair.Key)<=0)continue;
            var recipients=GroundRecipients(placement);
            SetFriendlySequence("ground:" + placement.Instance, recipients);
            if (placement.LastProjectedCount == recipients.Length) continue;
            dispatch(new{op="groundRecipients",id,resource=pair.Key,instance=placement.Instance,count=recipients.Length});
            placement.LastProjectedCount = recipients.Length;
        }
    }
    private string ContextOrigin(JsonElement emitted, string origin)
    {
        var payload = emitted.GetProperty("args")[0];
        if (emitted.GetProperty("kind").ValueEquals("healing") &&
            payload.TryGetProperty("groundEffect", out var ground) && ground.ValueKind == JsonValueKind.Object &&
            groundPlacements.TryGetValue(ground.GetProperty("resource").GetString()!, out var placement) &&
            ground.GetProperty("instance").ValueEquals(placement.Instance) &&
            (placement.IncomingOrigins.Contains(origin) || origin == "ground:" + placement.Instance))
            return placement.Origin;
        return origin;
    }

    private bool TryGroundEvent(JsonElement potency,out Vector3 position)
    {
        position=default;
        if(!potency.TryGetProperty("groundEffect",out var effect)||effect.ValueKind!=JsonValueKind.Object)return false;
        var resource=effect.GetProperty("resource").GetString()!;
        if(!groundPlacements.TryGetValue(resource,out var placement)||placement.Instance!=effect.GetProperty("instance").GetString())
            throw new InvalidOperationException("A ground healing event no longer owns its original confirmed placement.");
        position=placement.Position;return true;
    }
}
