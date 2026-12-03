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

internal sealed class DsrP5WrathScene
{
    private static readonly uint[] bodyOids=[0x3156,0x3157,0x313A];
    private readonly Dictionary<uint,SimEnemy> bodies=new();
    private readonly Dictionary<(int Action,int Index),SimEnemy?> pool=new();
    private readonly Dictionary<Hazard,SimEnemy?> sources=new();
    private readonly HashSet<uint> attempted=new(),appeared=new(),faded=new();
    private readonly HashSet<Hazard> castSubmitted=new(),unreadyResolves=new();
    private float? wrathAt,baitsAt,proteansAt,emptyAt,carrierAt,knightAppearAt,fadeAt;
    private bool carriersAttempted,emptyBarSubmitted;

    internal SimEnemy? OriginalBody(uint oid)=>bodies.GetValueOrDefault(oid);

    internal object Capture()=>new
    {
        WrathAt=wrathAt,BaitsAt=baitsAt,ProteansAt=proteansAt,EmptyDimensionAt=emptyAt,CarrierAt=carrierAt,FadeAt=fadeAt,
        EmptyBarSubmitted=emptyBarSubmitted,
        Actors=bodies.Select(p=>new{Oid=p.Key,p.Value.EntityId,Active=p.Value.IsActive,
            Position=new{p.Value.Position.X,p.Value.Position.Z},AppearanceSubmitted=appeared.Contains(p.Key),Faded=faded.Contains(p.Key)}).ToArray(),
        ReservedHelpers=pool.Select(p=>new{ActionId=p.Key.Action,p.Key.Index,EntityId=p.Value?.EntityId??0,Active=p.Value?.IsActive??false}).ToArray(),
        Sources=sources.Select(p=>new{p.Key.ActionId,p.Key.Resolve,EntityId=p.Value?.EntityId??0,CastSubmitted=castSubmitted.Contains(p.Key),
            UnreadyAtOriginalResolve=unreadyResolves.Contains(p.Key)}).ToArray()
    };

    internal void Update(DsrEncounter encounter,SimWorld world)
    {
        if(encounter.Phase!=Rules.Phase.P5Thordan){Clear();return;}
        wrathAt=encounter.Timeline.FirstOrDefault(e=>e.Kind=="CastStart"&&e.ActionId==27529)?.At;
        baitsAt=encounter.Timeline.FirstOrDefault(e=>e.Component=="P5Cauterize1"&&e.Name=="Green marker bait")?.At;
        proteansAt=encounter.Timeline.FirstOrDefault(e=>e.Component=="P5WrathOfTheHeavensAscalonsMercyRevealed")?.At;
        emptyAt=encounter.Timeline.FirstOrDefault(e=>e.Component=="P5WrathOfTheHeavensEmptyDimension"&&e.Name=="Trio 1 resolve")?.At;
        carrierAt=encounter.Timeline.FirstOrDefault(e=>e.Kind=="CastStart"&&e.ActionId==25546)?.At;
        knightAppearAt=encounter.Timeline.Where(e=>e.Component=="P5WrathOfTheHeavensEmptyDimension"&&e.Name!="Trio 1 resolve").OrderBy(e=>e.At).FirstOrDefault()?.At;
        if(wrathAt==null||baitsAt==null||proteansAt==null||emptyAt==null||carrierAt==null||knightAppearAt==null)return;
        fadeAt=wrathAt+33;
        var now=encounter.Time;
        foreach(var pair in sources)
            if(pair.Value is not{IsActive:true,Dead:false,Health:>0})CancelNative(pair.Value,pair.Key.ActionId);
        foreach(var oid in bodyOids)
        {
            var show=oid==0x313A?knightAppearAt.Value:wrathAt.Value+8.6f;
            var spawn=oid==0x313A?show-.5f:wrathAt.Value+8.3f;
            if(now>=fadeAt)
            {if(bodies.GetValueOrDefault(oid)is{IsActive:true} old&&faded.Add(oid))old.FadeOut();continue;}
            if(now<spawn)continue;
            if(attempted.Add(oid))
            {
                var position=oid==0x3156?new Vector3(0,0,-28):oid==0x3157?new Vector3(-28,0,10):new Vector3(0,0,-8);
                var actor=world.SpawnEnemy(new EnemySpawnConfig(oid,NameId:DsrActorSources.NameId(oid),Level:90,
                    Targetable:false,EnemyList:EnemyListMode.Never,Placement:new Placement(position,oid==0x3157?MathF.PI/2:0)));
                if(actor==null)world.Fail("DSR P5 Wrath original body allocation failed",true);else bodies.Add(oid,actor);
            }
            if(now>=show&&bodies.GetValueOrDefault(oid)is{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true,IsModelReady:true}} body&&appeared.Add(oid))
                body.PlayActionTimeline(oid==0x313A?(ushort)7747:(ushort)7748);
            if(oid==0x313A&&bodies.GetValueOrDefault(oid)is{Dead:true} dead)CancelNative(dead,25306);
        }
        if(!carriersAttempted&&now>=carrierAt&&now<fadeAt)
        {
            carriersAttempted=true;
            foreach(var (action,count,name) in new[]{(25547,8,3632u),(25573,4,3642u),(27536,2,3983u)})
                for(var i=0;i<count;i++)
                {
                    var actor=world.SpawnEnemy(new EnemySpawnConfig(0x233C,NameId:name,Level:90,Targetable:false,
                        Visibility:SpawnVisibility.InvisibleHelper,EnemyList:EnemyListMode.Never,Engaged:false,MaxHealth:1,InitialHealth:1));
                    pool.Add((action,i),actor);if(actor==null)world.Fail("DSR P5 Wrath carrier allocation failed",true);
                }
        }
        var emptySeconds=Natives.Data.Action(25306)?.CastSeconds??0;
        if(!emptyBarSubmitted&&emptySeconds>0&&now>=emptyAt-emptySeconds&&emptyAt-now>CastSpec.ActionEffectOffset&&
            bodies.GetValueOrDefault(0x313Au)is{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true,IsModelReady:true}} grinnaux&&
            appeared.Contains(0x313A)&&!faded.Contains(0x313A))
        {
            var bar=emptyAt.Value-now-CastSpec.ActionEffectOffset;
            grinnaux.Casting.NativeCast(25306,ActionType.Action,bar+1,bar,false,position:grinnaux.Position,targetId:grinnaux.GameObjectId);
            emptyBarSubmitted=true;
        }
        foreach(var h in encounter.Hazards)
        {
            if(!Scope(h))continue;
            Bind(h);
            if(h.ActionId==25306&&emptyBarSubmitted){castSubmitted.Add(h);continue;}
            if(sources.GetValueOrDefault(h)is not{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true}} actor||h.Resolved||
                h.ActionId is not(27533 or 27534 or 25306 or 25573)||h.Resolve-now<=CastSpec.ActionEffectOffset||castSubmitted.Contains(h))continue;
            if(now<h.Resolve-(Natives.Data.Action((uint)h.ActionId)?.CastSeconds??0))continue;
            if(bodyOids.Contains(actor.BNpcBaseId)&&(!appeared.Contains(actor.BNpcBaseId)||faded.Contains(actor.BNpcBaseId)))continue;
            var bar=h.Resolve-now-CastSpec.ActionEffectOffset;
            actor.Casting.NativeCast((uint)h.ActionId,ActionType.Action,h.ActionId==25306?bar+1:0,bar,false,
                rotation:h.Facing,position:Position(h.Origin),targetId:h.ActionId==25573?null:actor.GameObjectId);
            castSubmitted.Add(h);
        }
    }

    private bool Scope(Hazard h)=>h.ActionId switch
    {
        27533 or 27534=>baitsAt!=null&&Math.Abs(h.Resolve-baitsAt.Value-6)<.001f,
        25306=>emptyAt!=null&&Math.Abs(h.Resolve-emptyAt.Value)<.001f,
        25547=>proteansAt!=null&&Math.Abs(h.Resolve-proteansAt.Value)<.001f,
        // Deferred puddles preserve their actual creation frame, including its clock overshoot.
        25573=>baitsAt!=null&&emptyAt!=null&&h.Start>=baitsAt.Value&&h.Start<emptyAt.Value,
        27536=>baitsAt!=null&&Math.Abs(h.Resolve-baitsAt.Value-5.2f)<.001f,
        _=>false
    };
    private void Bind(Hazard h)
    {
        if(sources.ContainsKey(h))return;
        SimEnemy? actor;
        if(h.ActionId is 27533 or 27534 or 25306)actor=bodies.GetValueOrDefault(h.ActionId==27533?0x3156u:h.ActionId==27534?0x3157u:0x313Au);
        else
        {
            var index=h.ActionId==25547?h.TargetSlot:h.ActionId==25573?sources.Keys.Count(old=>old.ActionId==25573):sources.Keys.Count(old=>old.ActionId==27536);
            actor=pool.GetValueOrDefault((h.ActionId,index));
        }
        sources.Add(h,actor);actor?.SetPosition(new Placement(Position(h.Origin),h.Facing));
    }

    internal bool TrySource(Cue cue,out SimEnemy? actor)
    {
        actor=null;
        if(cue.Kind!="Resolve"||cue.AssociatedHazard is not{} h||h.ActionId!=cue.ActionId||!Scope(h))return false;
        Bind(h);
        if(sources.GetValueOrDefault(h)is{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true}} original&&
            (!bodyOids.Contains(original.BNpcBaseId)||appeared.Contains(original.BNpcBaseId)&&!faded.Contains(original.BNpcBaseId)))
        {actor=original;actor.SetPosition(new Placement(Position(cue.Position),cue.HasFacing?cue.Facing:h.Facing));}
        else unreadyResolves.Add(h);
        return true;
    }

    internal bool TryDestination(Cue cue,out Vector3 destination)
    {
        destination=default;
        if(cue.Kind!="Resolve"||cue.AssociatedHazard is not{} h||!sources.ContainsKey(h))return false;
        destination=Position(cue.Position);return true;
    }

    private static Vector3 Position(Vec2 p)=>new(p.X,0,p.Y);
    private static void CancelNative(SimEnemy? actor,int action)
    {if(actor?.Proxy is{Exists:true,IsCasting:true} native&&native.CastActionId==action)actor.Casting.Cancel(CastCancelReason.Silent);}
    internal void Clear()
    {
        foreach(var pair in sources)CancelNative(pair.Value,pair.Key.ActionId);
        CancelNative(bodies.GetValueOrDefault(0x313Au),25306);
        foreach(var actor in bodies.Values.Concat(pool.Values.OfType<SimEnemy>()).Distinct())actor.Despawn();
        bodies.Clear();pool.Clear();sources.Clear();attempted.Clear();appeared.Clear();faded.Clear();castSubmitted.Clear();unreadyResolves.Clear();
        wrathAt=baitsAt=proteansAt=emptyAt=carrierAt=knightAppearAt=fadeAt=null;carriersAttempted=emptyBarSubmitted=false;
    }
}
