using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;
using FFXIVClientStructs.FFXIV.Client.Game;
namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrBroadSwingScene
{
    private sealed class Slash(SourceBroadSwingPlan plan,Hazard hazard)
    {internal readonly SourceBroadSwingPlan Plan=plan;internal readonly Hazard Hazard=hazard;internal SimEnemy? Source;internal uint Identity;}
    private readonly Dictionary<Hazard,Slash> slashes=[];
    private readonly HashSet<Cue> attempted=[];
    private readonly List<object> deliveries=[];
    private SimEnemy? boss;
    private float lastTime;
    internal void Update(DsrEncounter e,SimWorld world,IReadOnlyDictionary<string,SimEnemy> actors)
    {
        if(e.Phase!=Rules.Phase.P2Thordan||!e.SourcePureHeart||e.Time<lastTime){Clear();return;}
        lastTime=e.Time;boss=actors.GetValueOrDefault("BossP2");
        if(boss is{Dead:true}&&boss.Casting.ActionId is 25536 or 25537)boss.Casting.Despawn();
        foreach(var plan in e.SourceBroadSwings)
            foreach(var h in plan.Slashes)
                if(!slashes.ContainsKey(h))
                {
                    var row=new Slash(plan,h);slashes.Add(h,row);
                    if(e.Time<h.Resolve)row.Source=world.SpawnEnemy(new EnemySpawnConfig(0x233C,NameId:DsrActorSources.NameId(0x233C),Level:90,
                        Targetable:false,Visibility:SpawnVisibility.InvisibleHelper,EnemyList:EnemyListMode.Never,Engaged:false,
                        Placement:new Placement(new Vector3(h.Origin.X,0,h.Origin.Y),h.Facing)));
                }
        foreach(var row in slashes.Values)if(row.Source is{IsActive:true,Proxy:{Exists:true}})row.Identity=row.Source.EntityId;
    }
    internal bool Present(Cue cue,DsrEncounter e,SimWorld world,EnemyAction action)
    {
        if(e.Phase!=Rules.Phase.P2Thordan||!e.SourcePureHeart)return false;
        if(cue.Kind is "CastStart" or "CastEnd"&&cue.ActionId is 25536 or 25537)
        {
            var plan=e.SourceBroadSwings.FirstOrDefault(p=>p.CastCue.CastInstanceId==cue.CastInstanceId);
            if(plan==null)return false;if(!attempted.Add(cue))return true;
            var ready=boss is{IsActive:true,Dead:false,Health:>0,BNpcBaseId:0x313C,Proxy:{Exists:true,IsModelReady:true}};var entered=false;
            if(ready)
            {
                boss!.TurnTo(plan.Facing);
                if(cue.Kind=="CastStart")
                {boss.Casting.NativeCast((uint)cue.ActionId,ActionType.Action,0,3,false,rotation:plan.Facing,targetId:boss.GameObjectId);entered=true;}
                else entered=boss.TryResolveAndReleaseNow(action with{Cast=new(){FaceTarget=false},Area=new(){AdjustTargets=(_,_)=>[boss]},Effects=[new DsrVisualHitEffect(()=>[boss])]},boss);
            }
            deliveries.Add(new{cue.Sequence,cue.Kind,cue.ActionId,cue.At,PlannedAt=cue.Kind=="CastStart"?plan.CastAt:plan.CastAt+3,
                SourceEntityAtAttempt=boss?.EntityId??0,OwnerModelReady=boss?.Proxy?.IsModelReady,BarRequested=cue.Kind=="CastStart"&&entered,HandlerEntered=cue.Kind=="CastEnd"&&entered,UnreadyAtOriginalCue=!ready});return true;
        }
        if(cue.Kind!="Resolve"||cue.AssociatedHazard is not{} hazard||!slashes.TryGetValue(hazard,out var slash))return false;
        if(!attempted.Add(cue))return true;
        var source=slash.Source;var hits=(cue.ResolvedHitSlots??[]).Select(world.Party.Get).OfType<SimCharacter>().ToArray();cue.SourceActorOID=0x233C;
        var bound=source is{IsActive:true,Dead:false,Health:>0,BNpcBaseId:0x233C,Proxy:{Exists:true}};
        var ownerAlive=boss is{IsActive:true,Dead:false,Health:>0,BNpcBaseId:0x313C,Proxy:{Exists:true}};
        var submitted=bound&&ownerAlive&&source!.TryResolveAndReleaseNow(action with{Cast=new(){FaceTarget=false},Area=new(){AdjustTargets=(_,_)=>hits},Effects=[new DsrVisualHitEffect(()=>hits)]},source);
        deliveries.Add(new{cue.Sequence,cue.Kind,cue.ActionId,cue.At,PlannedAt=hazard.Resolve,SourceEntityAtAttempt=source?.EntityId??0,
            OwnerEntityAtAttempt=boss?.EntityId??0,OwnerAlive=ownerAlive,OwnerModelReady=boss?.Proxy?.IsModelReady,HelperModelReady=source?.Proxy?.IsModelReady,
            HitEntityIds=hits.Select(h=>h.EntityId).ToArray(),HandlerEntered=submitted,UnreadyAtOriginalCue=!bound||!ownerAlive});return true;
    }
    internal object Capture()=>new
    {
        Sources=slashes.Values.Select(s=>new{CastAt=s.Plan.CastAt,s.Plan.ActionId,Resolve=s.Hazard.Resolve,s.Hazard.Facing,
            EntityId=s.Identity,Active=s.Source?.IsActive??false,Bound=s.Source?.Proxy?.Exists??false,ModelReady=s.Source?.Proxy?.IsModelReady}).ToArray(),
        Deliveries=deliveries.ToArray(),Scope="PinnedDevelopment source BroadSwing: fixed cast facing and original233C self releases. Meshless helpers require bound identity, not model-ready or visibility. Owner model/bar submission is independent. No late replay; no numeric, native-consumption or audiovisual acceptance."
    };
    internal void Clear()
    {
        foreach(var row in slashes.Values){row.Source?.Casting.Despawn();row.Source?.Despawn();}
        if(boss?.Casting.ActionId is 25536 or 25537)boss.Casting.Despawn();
        slashes.Clear();attempted.Clear();deliveries.Clear();boss=null;lastTime=0;
    }
}
