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

internal sealed class DsrSanctityGroundScene
{
    private static readonly uint[] bodyOids=[0x313B,0x315C,0x315E,0x315F,0x313A];
    private readonly Dictionary<uint,SimEnemy> bodies=new();
    private readonly HashSet<uint> returned=new(),faded=new();
    private readonly HashSet<int> windups=new();
    private readonly Dictionary<Hazard,SimEnemy?> sources=new();
    private readonly HashSet<Hazard> castSubmitted=new();
    private float? stormAt,firstTowerAt,secondTowerAt,knockAt;

    internal object Capture()=>new
    {
        StormAt=stormAt,FirstTowerAt=firstTowerAt,SecondTowerAt=secondTowerAt,KnockbackAt=knockAt,
        Actors=bodies.Select(p=>new{Oid=p.Key,p.Value.EntityId,Active=p.Value.IsActive,Returned=returned.Contains(p.Key),Faded=faded.Contains(p.Key)}).ToArray(),
        Windups=windups.ToArray(),
        Helpers=sources.Where(p=>p.Key.ActionId!=25308).Select(p=>new{p.Key.ActionId,p.Key.Resolve,EntityId=p.Value?.EntityId??0,
            Active=p.Value?.IsActive??false,CastSubmitted=castSubmitted.Contains(p.Key)}).ToArray()
    };

    internal void Update(DsrEncounter encounter,SimWorld world,DsrSanctityIntroScene intro)
    {
        if(encounter.Phase!=Rules.Phase.P2Thordan){Clear();return;}
        var storm=encounter.Timeline.FirstOrDefault(e=>e.Component=="P2SanctityOfTheWard2HiemalStorm");
        var first=encounter.Timeline.FirstOrDefault(e=>e.Component=="P2SanctityOfTheWard2Towers1");
        var second=encounter.Timeline.FirstOrDefault(e=>e.Component=="P2SanctityOfTheWard2Towers2");
        var knock=encounter.Timeline.FirstOrDefault(e=>e.Component=="P2SanctityOfTheWard2Knockback");
        if(storm==null||first==null||second==null||knock==null)return;
        stormAt=storm.At;firstTowerAt=first.At;secondTowerAt=second.At;knockAt=knock.At;
        var now=encounter.Time;
        foreach(var pair in sources)
            if(pair.Value is not{IsActive:true,Dead:false,Health:>0})CancelNative(pair.Value,pair.Key.ActionId,CastCancelReason.Interrupted);
        foreach(var oid in bodyOids)
        {
            if(!bodies.TryGetValue(oid,out var actor)&&intro.IntroductionActor(oid) is{} original)bodies.Add(oid,actor=original);
            if(actor is not{IsActive:true,Dead:false,Health:>0})
            {if(oid==0x313A)CancelNative(actor,25308,CastCancelReason.Interrupted);continue;}
            var show=oid==0x313A?knock.At-13.2f:storm.At-12;
            var fade=oid switch{0x313B=>storm.At+1.56f,0x315E=>storm.At+1.52f,0x315F=>first.At+2.14f,0x313A=>knock.At+2.19f,_=>second.At+3.3f};
            if(now>=fade){if(faded.Add(oid))actor.FadeOut();continue;}
            if(now>=show&&actor.Proxy is{Exists:true,IsModelReady:true}&&returned.Add(oid))
            {
                var p=oid switch{0x313B=>new Vector3(0,0,-6),0x315C=>new Vector3(0,0,6),0x315E=>new Vector3(-6,0,0),0x315F=>new Vector3(6,0,0),_=>Vector3.Zero};
                actor.SetPosition(new Placement(p,MathF.Atan2(-p.X,-p.Z)));actor.PlayActionTimeline(7747);
            }
        }
        Windup(now,0x313B,28590,storm.At-7.63f,storm.At-.67f);
        Windup(now,0x315E,25574,storm.At-7.58f,storm.At-.62f);
        Windup(now,0x315C,29563,first.At-11.96f,first.At-2.81f);
        Windup(now,0x315F,25576,first.At-11.91f,first.At+.04f);
        Windup(now,0x315C,28650,second.At-10.92f,second.At-2.78f);
        if(now>=knock.At-3.97f&&knock.At-now>CastSpec.ActionEffectOffset&&Body(0x313A)is{} grinnaux&&windups.Add(25308))
            grinnaux.Casting.NativeCast(25308,ActionType.Action,0,knock.At-now-CastSpec.ActionEffectOffset,false,targetId:grinnaux.GameObjectId);
        foreach(var h in encounter.Hazards)
        {
            if(h.ActionId==25308&&Math.Abs(h.Resolve-knock.At)<.001f){sources.TryAdd(h,bodies.GetValueOrDefault(0x313Au));continue;}
            var scope=h.ActionId switch
            {
                25575 or 28591 or 28592=>Math.Abs(h.Resolve-storm.At)<.001f,
                29564=>Math.Abs(h.Resolve-first.At)<.001f,
                28651=>Math.Abs(h.Resolve-second.At)<.001f,
                _=>false
            };
            if(!scope)continue;
            if(!sources.TryGetValue(h,out var helper))
            {
                var oid=h.ActionId==25575?0x315Eu:h.ActionId is 28591 or 28592?0x313Bu:0x315Cu;
                helper=world.SpawnEnemy(new EnemySpawnConfig(0x233C,NameId:DsrActorSources.NameId(oid),Level:90,
                    Targetable:false,Visibility:SpawnVisibility.InvisibleHelper,EnemyList:EnemyListMode.Never,Engaged:false,
                    Placement:new Placement(Position(h.Origin),h.Facing),MaxHealth:1,InitialHealth:1));
                sources.Add(h,helper);
                if(helper==null)world.Fail("DSR Sanctity native ground helper allocation failed",true);
            }
            var remaining=h.Resolve-now;
            if(h.ActionId==25575||h.Resolved||remaining<=CastSpec.ActionEffectOffset||helper is not{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true}}||!castSubmitted.Add(h))continue;
            helper.Casting.NativeCast((uint)h.ActionId,ActionType.Action,0,remaining-CastSpec.ActionEffectOffset,false,
                position:helper.Position,targetId:helper.GameObjectId);
        }
    }

    private SimEnemy? Body(uint oid)=>bodies.GetValueOrDefault(oid) is{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true,IsModelReady:true}} actor&&
        returned.Contains(oid)&&!faded.Contains(oid)?actor:null;

    private void Windup(float now,uint oid,int action,float start,float release)
    {
        if(now<start||release-now<=CastSpec.ActionEffectOffset||Body(oid)is not{} actor||!windups.Add(action))return;
        actor.Cast(new EnemyAction((uint)action)
        {
            Cast=new(){FaceTarget=false,CastSecondsOverride=release-now-CastSpec.ActionEffectOffset},
            Area=new(){AdjustTargets=(_,_)=>[actor]},Effects=[new DsrVisualHitEffect(()=>[actor])]
        },actor);
    }

    internal bool TrySource(Cue cue,out SimEnemy? actor)
    {
        actor=null;
        if(cue.Kind!="Resolve"||cue.AssociatedHazard is not{} h||h.ActionId!=cue.ActionId||!sources.TryGetValue(h,out var original))return false;
        if(original is{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true}}&&
            (h.ActionId!=25308||returned.Contains(0x313A)&&!faded.Contains(0x313A)))
        {
            actor=original;actor.SetPosition(new Placement(Position(h.Origin),h.Facing));
        }
        return true;
    }

    private static Vector3 Position(Vec2 p)=>new(p.X,0,p.Y);
    private static void CancelNative(SimEnemy? actor,int action,CastCancelReason reason)
    {
        if(actor?.Proxy is{Exists:true,IsCasting:true} native&&native.CastActionId==action)actor.Casting.Cancel(reason);
    }
    internal void Clear()
    {
        foreach(var pair in sources)CancelNative(pair.Value,pair.Key.ActionId,CastCancelReason.Silent);
        CancelNative(bodies.GetValueOrDefault(0x313Au),25308,CastCancelReason.Silent);
        foreach(var actor in sources.Where(p=>p.Key.ActionId!=25308).Select(p=>p.Value).OfType<SimEnemy>().Distinct())actor.Despawn();
        bodies.Clear();returned.Clear();faded.Clear();sources.Clear();windups.Clear();castSubmitted.Clear();
        stormAt=firstTowerAt=secondTowerAt=knockAt=null;
    }
}
