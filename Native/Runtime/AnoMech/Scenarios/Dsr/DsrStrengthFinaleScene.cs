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

internal sealed class DsrStrengthFinaleScene
{
    private static readonly uint[] guideOids=[0x3139,0x3158,0x313A,0x315C];
    private readonly Dictionary<uint,SimEnemy> guides=new();
    private readonly HashSet<uint> returned=new(),faded=new(),windups=new();
    private readonly Dictionary<(int Action,int Index),SimEnemy> helpers=new();
    private readonly HashSet<(int Action,int Index)> allocated=new(),castSubmitted=new();
    private readonly Dictionary<Hazard,SimEnemy?> sources=new();
    private readonly SimTether?[] tethers=new SimTether?[2];
    private readonly bool[] tetherAttempted=new bool[2];
    private readonly HashSet<Hazard> landings=new();
    private readonly HashSet<Hazard> bladePrepared=new();
    private readonly HashSet<uint> bladeWindups=new();
    private float? spreadAt,towerAt,appearAt,fadeAt;
    private int generation;

    internal object Capture()=>new
    {
        SpreadAt=spreadAt,TowerAt=towerAt,AppearAt=appearAt,FadeAt=fadeAt,
        Actors=guides.Select(p=>new{Oid=p.Key,p.Value.EntityId,Active=p.Value.IsActive,
            ReturnSubmitted=returned.Contains(p.Key),FadeSubmitted=faded.Contains(p.Key),WindupSubmitted=windups.Contains(p.Key),BladedanceWindupSubmitted=bladeWindups.Contains(p.Key)}).ToArray(),
        Helpers=helpers.Select(p=>new{p.Key.Action,p.Key.Index,p.Value.EntityId,Active=p.Value.IsActive,CastSubmitted=castSubmitted.Contains(p.Key)}).ToArray(),
        Tethers=tethers.Select(t=>new{Active=t?.IsActive??false,Source=t?.A?.EntityId??0,Target=t?.B?.EntityId??0}).ToArray()
    };

    internal void Update(DsrEncounter encounter,SimWorld world,DsrWardScene ward,IReadOnlyDictionary<string,SimEnemy> actors)
    {
        if(encounter.Phase!=Rules.Phase.P2Thordan){Clear();return;}
        var spread=encounter.Timeline.FirstOrDefault(e=>e.Component=="P2StrengthOfTheWard2SpreadStack");
        var tower=encounter.Timeline.FirstOrDefault(e=>e.Component=="P2StrengthOfTheWard2Towers");
        if(spread==null||tower==null)return;
        var s=spread.At;var t=tower.At;var now=encounter.Time;
        spreadAt=s;towerAt=t;appearAt=s-14.46f;fadeAt=t+2.3f;
        foreach(var oid in guideOids)
        {
            if(!guides.TryGetValue(oid,out var actor)&&ward.IntroductionActor(oid) is {} original)guides.Add(oid,actor=original);
            if(actor is not{IsActive:true,Dead:false,Health:>0})continue;
            var fade=oid==0x313A?s+2.07f:fadeAt.Value;
            if(now>=fade)
            {
                if(faded.Add(oid)){actor.CancelCast(CastCancelReason.Interrupted);actor.FadeOut();}
                continue;
            }
            if(now>=appearAt&&now<s&&actor.Proxy is{Exists:true,IsModelReady:true}&&returned.Add(oid))
            {
                var p=GuidePosition(oid);
                actor.SetPosition(new Placement(p,MathF.Atan2(-p.X,-p.Z)));
                actor.PlayActionTimeline(0x1E43);
            }
        }
        PrepareGround(world,now,25564,3,s-9.36f,s-8.99f,s,12,3639);
        PrepareGround(world,now,25567,8,t-11.32f,t-10.98f,t,15,3640);
        Windup(now,guides.GetValueOrDefault(0x313Au),0x313A,25563,s-8.99f,s-1.01f);
        Windup(now,guides.GetValueOrDefault(0x315Cu),0x315C,25566,t-10.98f,t-2.79f);
        Windup(now,actors.GetValueOrDefault("BossP2"),0x313C,25550,s-6.1f,s-1.43f);
        for(var i=0;i<2;i++)
        {
            if(now>=fadeAt){tethers[i]?.Despawn();continue;}
            if(now<s-5||now>=s||tetherAttempted[i])continue;
            var oid=guideOids[i];var target=world.Party.Get(i);
            if(guides.GetValueOrDefault(oid) is not{IsActive:true,Dead:false,Health:>0} source||!returned.Contains(oid))continue;
            tetherAttempted[i]=true;
            if(target is{IsActive:true,Dead:false,Health:>0})tethers[i]=world.Tether(source,target,84);
        }
        foreach(var h in encounter.Hazards)
        {
            if(sources.ContainsKey(h))continue;
            if(h.ActionId==25297&&Math.Abs(h.Resolve-s)<.001f)
            {
                for(var i=0;i<2;i++)if(Vec2.Distance(h.Origin,new Vec2(i==0?-20:20,14))<.01f)
                    sources.Add(h,guides.GetValueOrDefault(guideOids[i]));
            }
            else if(h.ActionId==25564&&Math.Abs(h.Resolve-s)<.001f)BindGround(h,3,12);
            else if(h.ActionId==25567&&Math.Abs(h.Resolve-t)<.001f)BindGround(h,8,15);
        }
        PrepareBladedance(encounter,world,s);
    }

    internal void ObserveStrengthSources(DsrEncounter encounter)
    {
        foreach(var oid in guideOids.Take(2))
        {
            var actor=guides.GetValueOrDefault(oid);
            var position=actor?.Position??Vector3.Zero;
            encounter.ObserveStrengthSource(oid,new(position.X,position.Z),
                returned.Contains(oid)&&actor is{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true}});
        }
    }

    private void PrepareBladedance(DsrEncounter encounter,SimWorld world,float bashAt)
    {
        for(var i=0;i<2;i++)
        {
            var oid=guideOids[i];var body=guides.GetValueOrDefault(oid);
            if(encounter.Time>=bashAt+2.1f&&encounter.Time<bashAt+3.05f&&!bladeWindups.Contains(oid)&&returned.Contains(oid)&&
                body is{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true,IsModelReady:true}}&&world.Party.Get(i) is{IsActive:true,Dead:false,Health:>0})
            {
                body.PlayAction(25298);bladeWindups.Add(oid);
                var key=(25299,i);
                if(allocated.Add(key))
                {
                    var source=world.SpawnEnemy(new EnemySpawnConfig(0x233C,NameId:DsrActorSources.NameId(oid),Level:90,Targetable:false,
                        Visibility:SpawnVisibility.InvisibleHelper,EnemyList:EnemyListMode.Never,Engaged:false,
                        Placement:new Placement(body.Position,body.Rotation),MaxHealth:1,InitialHealth:1));
                    if(source==null)world.Fail("DSR original Holy Bladedance helper allocation failed",true);
                    else helpers.Add(key,source);
                }
            }
            foreach(var h in encounter.StrengthBladedanceHazards.Where(h=>h.FollowStrengthSource==oid))
            {
                sources.TryAdd(h,null);
                if(!h.Resolved||!encounter.Cues.Any(c=>ReferenceEquals(c.AssociatedHazard,h))||!bladePrepared.Add(h))continue;
                if(body is not{IsActive:true,Dead:false,Health:>0}||!returned.Contains(oid)||
                    world.Party.Get(i) is not{IsActive:true,Dead:false,Health:>0})continue;
                var key=(25299,i);
                if(helpers.GetValueOrDefault(key) is{IsActive:true,Dead:false,Health:>0} helper)
                {
                    helper.SetPosition(new Placement(new Vector3(h.Origin.X,0,h.Origin.Y),h.Facing));
                    sources[h]=helper;
                }
            }
        }
    }

    private static Vector3 GuidePosition(uint oid)=>oid switch
    {0x3139=>new(-20,0,14),0x3158=>new(20,0,14),0x313A=>new(0,0,15),_=>new(0,0,23)};

    private void PrepareGround(SimWorld world,float now,int action,int count,float spawn,float cast,float hit,float radius,uint name)
    {
        if(now<spawn)return;
        for(var i=0;i<count;i++)
        {
            var key=(action,i);
            if(allocated.Add(key)&&now<hit)
            {
                var p=Vec2.Direction(action==25564?i*2.0944f:i*MathF.PI/4)*radius;
                var source=world.SpawnEnemy(new EnemySpawnConfig(0x233C,NameId:name,Level:90,Targetable:false,
                    Visibility:SpawnVisibility.InvisibleHelper,EnemyList:EnemyListMode.Never,Engaged:false,
                    Placement:new Placement(new Vector3(p.X,0,p.Y),0),MaxHealth:1,InitialHealth:1));
                if(source==null)world.Fail($"DSR Strength ground source allocation failed: {action}/{i}",true);
                else helpers.Add(key,source);
            }
            if(!helpers.TryGetValue(key,out var actor))continue;
            if(actor is not{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true}})
            {
                if(actor.Proxy is{Exists:true,IsCasting:true})actor.Casting.Cancel(CastCancelReason.Interrupted);
                continue;
            }
            if(now>=cast&&hit-now>CastSpec.ActionEffectOffset&&castSubmitted.Add(key))
                actor.Casting.NativeCast((uint)action,ActionType.Action,0,hit-now-CastSpec.ActionEffectOffset,false,
                    position:actor.Position);
        }
    }

    private void Windup(float now,SimEnemy? actor,uint oid,uint action,float cast,float release)
    {
        if(now<cast||release-now<=CastSpec.ActionEffectOffset||actor is not{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true,IsModelReady:true}}||
            oid!=0x313C&&!returned.Contains(oid)||!windups.Add(oid))return;
        actor.Cast(new EnemyAction(action)
        {
            Cast=new(){FaceTarget=false,CastSecondsOverride=release-now-CastSpec.ActionEffectOffset},
            Area=new(){AdjustTargets=(_,_)=>[actor]},Effects=[new DsrVisualHitEffect(()=>[actor])]
        },actor);
    }

    private void BindGround(Hazard h,int count,float radius)
    {
        for(var i=0;i<count;i++)
        {
            var p=Vec2.Direction(h.ActionId==25564?i*2.0944f:i*MathF.PI/4)*radius;
            if(Vec2.Distance(h.Origin,p)<.01f){sources.Add(h,helpers.GetValueOrDefault((h.ActionId,i)));return;}
        }
    }

    internal bool TrySource(Cue cue,SimWorld world,out SimEnemy? actor)
    {
        actor=null;
        if(cue.Kind!="Resolve"||cue.AssociatedHazard is not{} h||h.ActionId!=cue.ActionId||!sources.TryGetValue(h,out var owner))return false;
        var bladeBody=h.FollowStrengthSource==0?null:guides.GetValueOrDefault(h.FollowStrengthSource);
        if(owner is{IsActive:true,Dead:false,Health:>0}&&
            (h.ActionId!=25297||returned.Contains(owner.BNpcBaseId)&&world.Party.Get(h.TargetSlot) is{IsActive:true,Dead:false,Health:>0})&&
            (h.ActionId!=25299||bladeBody is{IsActive:true,Dead:false,Health:>0}&&world.Party.Get(h.TargetSlot) is{IsActive:true,Dead:false,Health:>0}))actor=owner;
        return true;
    }

    internal void OnPresented(Cue cue,SimEnemy actor,SimWorld world)
    {
        if(cue.AssociatedHazard is not{ActionId:25297} h||!sources.TryGetValue(h,out var owner)||!ReferenceEquals(owner,actor)||!landings.Add(h)||
            world.Party.Get(h.TargetSlot) is not{IsActive:true,Dead:false,Health:>0} target)return;
        var delta=target.Position-actor.Position;delta.Y=0;
        var landing=target.Position-(delta.LengthSquared()>0?Vector3.Normalize(delta)*5:Vector3.Zero);
        var token=generation;
        world.Events.Add(CastSpec.ActionEffectOffset,()=>
        {
            if(token==generation&&actor is{IsActive:true,Dead:false,Health:>0})actor.SetPosition(landing);
        });
    }

    internal void Clear()
    {
        generation++;
        foreach(var tether in tethers)tether?.Despawn();
        Array.Clear(tethers);Array.Clear(tetherAttempted);
        foreach(var helper in helpers.Values)helper.Despawn();
        guides.Clear();returned.Clear();faded.Clear();windups.Clear();helpers.Clear();allocated.Clear();castSubmitted.Clear();sources.Clear();landings.Clear();
        bladePrepared.Clear();bladeWindups.Clear();
        spreadAt=towerAt=appearAt=fadeAt=null;
    }
}


