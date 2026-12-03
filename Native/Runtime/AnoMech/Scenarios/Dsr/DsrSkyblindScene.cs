using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrSkyblindScene
{
    private sealed class Binding(SourceSkyblindMark mark,SimCharacter target,SimStatus token,SimEnemy source,SimEnemy? ground)
    {
        internal readonly SourceSkyblindMark Mark=mark;
        internal readonly SimCharacter Target=target;
        internal readonly uint TargetId=target.EntityId;
        internal readonly SimStatus Token=token;
        internal readonly long Revision=token.Revision;
        internal readonly SimEnemy Source=source;
        internal readonly uint SourceId=source.EntityId;
        internal readonly SimEnemy? Ground=ground;
        internal uint GroundId;
        internal bool BarAttempted,BarSubmitted;
        internal float? BarSubmittedAt;
    }
    private readonly Dictionary<(float At,int Rank),SimEnemy> wings=[];
    private readonly List<Binding> bindings=[];
    private readonly HashSet<Cue> attempted=[];
    private readonly List<object> deliveries=[];
    private bool spawned;
    private float lastTime;
    private static bool Ready(SimEnemy? actor)=>actor is{IsActive:true,Dead:false,Health:>0,BNpcBaseId:0x233C,Proxy:{Exists:true}};
    internal void Observe(DsrEncounter e)
    {
        if(e.Phase!=Rules.Phase.P1PureHeart||!e.SourcePureHeart||e.Time<lastTime){Clear();return;}
        foreach(var b in bindings)
        {
            // Once on the floor, the puddle no longer follows its former carrier's life/status.
            if(b.Mark.Puddle!=null)continue;
            var active=b.Token.IsActive&&b.Token.Revision==b.Revision;
            var expired=!b.Token.IsActive&&b.Token.LastLossReason==StatusLossReason.Expired&&b.Token.Revision==b.Revision+1;
            var valid=b.Target is{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true,Health:>0}}&&
                b.Target.EntityId==b.TargetId&&(active||expired);
            e.ObserveSourceSkyblind(b.Mark,valid,expired);
            if(!valid&&b.Token.IsActive&&b.Token.SourceObject.ObjectId==b.SourceId)b.Token.Despawn();
        }
    }
    internal void Update(DsrEncounter e,SimWorld world)
    {
        if(e.Phase!=Rules.Phase.P1PureHeart||!e.SourcePureHeart||e.Time<lastTime){Clear();return;}
        lastTime=e.Time;
        if(!spawned)
        {
            spawned=true;
            var origin=e.FindActor("SerCharibert")?.Position??new Vec2();
            foreach(var at in e.Timeline.Where(t=>t.Component=="PureOfHeartBrightwing").Select(t=>t.At))
                for(int rank=0;rank<2;rank++)
                    if(Spawn(world,origin)is{} source)wings.Add((at,rank),source);
        }
        foreach(var b in bindings)
        {
            if(b.Ground is not{} ground)continue;
            if(ground.Proxy is{Exists:true})b.GroundId=ground.EntityId;
            if(b.Mark.Cancelled||e.Time>=b.Mark.HitAt+1.5f)
            {ground.Casting.Despawn();ground.Despawn();continue;}
            if(b.Mark.Puddle is not{} h||b.BarAttempted)continue;
            b.BarAttempted=true;
            if(!Ready(ground)||e.Time>=h.Resolve)continue;
            ground.SetPosition(new Vector3(h.Origin.X,0,h.Origin.Y));
            ground.Casting.NativeCast(25370,ActionType.Action,0,2.5f,false,position:ground.Position);
            b.BarSubmitted=true;b.BarSubmittedAt=e.Time;h.NativeCastAlreadyPresented=true;
        }
    }
    internal bool Present(Cue cue,DsrEncounter e,SimWorld world,EnemyAction action)
    {
        if(e.Phase!=Rules.Phase.P1PureHeart||!e.SourcePureHeart||cue.Kind!="Resolve"||cue.AssociatedHazard is not{} h)return false;
        var wing=h.ActionId==25369;
        var binding=bindings.FirstOrDefault(b=>ReferenceEquals(b.Mark.Puddle,h));
        if(!wing&&binding==null)return false;
        if(!attempted.Add(cue))return true;
        var source=wing?wings.GetValueOrDefault((h.Resolve,h.NearestRank)):binding!.Ground;
        var hits=(cue.ResolvedHitSlots??[]).Select(world.Party.Get).OfType<SimCharacter>().ToArray();
        var ready=Ready(source);var entered=false;
        cue.SourceActorOID=0x233C;cue.MissingSourceActor=!ready;
        if(ready)
        {
            source!.SetPosition(new Vector3(h.Origin.X,0,h.Origin.Y));source.SetRotation(h.Facing);
            entered=source.TryResolveAndReleaseNow(action with{Cast=new(){FaceTarget=false},
                Area=new(){AdjustTargets=(_,_)=>hits},Effects=[new DsrVisualHitEffect(()=>hits)]},
                wing&&cue.TargetSlot>=0?world.Party.Get(cue.TargetSlot):source.Position);
        }
        if(wing)
            foreach(var mark in e.SourceSkyblindMarks.Where(m=>ReferenceEquals(m.Wing,h)))
            {
                var target=world.Party.Get(mark.Slot);
                var remaining=mark.ExpiresAt-e.Time;
                if(!ready||target is not{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true,Health:>0}}||remaining<=0)
                {e.ObserveSourceSkyblind(mark,false,false);continue;}
                // Asu applies the status independently after the original action request. It is not an AE acknowledgement.
                var token=target.AddStatus(2661,remaining,sourceObject:source!.GameObjectId);
                if(token==null){e.ObserveSourceSkyblind(mark,false,false);continue;}
                bindings.Add(new(mark,target,token,source,Spawn(world,new(target.Position.X,target.Position.Z))));
                e.ObserveSourceSkyblind(mark,true,false);
            }
        deliveries.Add(new{cue.Sequence,cue.ActionId,cue.At,h.Resolve,SourceEntityAtAttempt=source?.EntityId??0,
            HitEntityIds=hits.Select(p=>p.EntityId).ToArray(),HandlerEntered=entered,UnreadyAtOriginalCue=!ready,
            Scope="Attempt only; external handled/uncertain disposition is not an action-effect acknowledgement. Status is independent Asu rule application."});
        return true;
    }
    private static SimEnemy? Spawn(SimWorld world,Vec2 at)
    {
        var actor=world.SpawnEnemy(new EnemySpawnConfig(0x233C,Level:90,Targetable:false,EnemyList:EnemyListMode.Never,
            Visibility:SpawnVisibility.InvisibleHelper,Engaged:false,Placement:new Placement(new Vector3(at.X,0,at.Y),0)));
        if(actor==null)world.Fail("DSR Skyblind original helper allocation failed",true);
        return actor;
    }
    internal object Capture()=>new
    {
        Marks=bindings.Select(b=>new{b.Mark.Slot,b.Mark.AppliedAt,b.Mark.ExpiresAt,b.Mark.DropAt,b.Mark.HitAt,b.Mark.Cancelled,
            b.Mark.Expired,TargetEntityId=b.TargetId,SourceEntityId=b.SourceId,GroundEntityId=b.GroundId,
            TokenActive=b.Token.IsActive,OriginalRevision=b.Revision,CurrentRevision=b.Token.Revision,LossReason=b.Token.LastLossReason?.ToString(),
            b.BarAttempted,b.BarSubmitted,b.BarSubmittedAt,BarSubmissionDelay=b.BarSubmittedAt-b.Mark.DropAt,DropPosition=b.Mark.Puddle is{} h?new{h.Origin.X,Z=h.Origin.Y}:null}).ToArray(),Deliveries=deliveries.ToArray(),
        Scope="PinnedDevelopment: five-second exact owned Skyblind token, Expired-only drop after authored .48, original2.5s bar and once release. Status/incoming damage are non-atomic. Derived healing context remains explicitly unsupported; native consumption, visuals, audio and base damage unverified."
    };
    internal void Clear()
    {
        foreach(var b in bindings)
            if(b.Token.IsActive&&b.Token.SourceObject.ObjectId==b.SourceId)b.Token.Despawn();
        foreach(var source in wings.Values.Concat(bindings.Select(b=>b.Ground).OfType<SimEnemy>()).Distinct())
        {source.Casting.Despawn();source.Despawn();}
        bindings.Clear();wings.Clear();attempted.Clear();deliveries.Clear();spawned=false;lastTime=0;
    }
}
