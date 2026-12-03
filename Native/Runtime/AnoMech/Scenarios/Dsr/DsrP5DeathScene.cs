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

internal sealed class DsrP5DeathScene
{
    private static readonly (uint Oid,int Action,Vector3 Position,float Facing)[] originals=
    [
        (0x315D,25557,new(0,0,16),MathF.PI),
        (0x3166,27531,new(0,0,-30),0),
        (0x3156,27533,new(-30,0,0),MathF.PI/2),
        (0x3130,27539,new(30,0,10),-MathF.PI/2)
    ];
    private readonly Dictionary<uint,SimEnemy> bodies=new();
    private readonly Dictionary<int,SimEnemy> lightning=new();
    private readonly Dictionary<Hazard,SimEnemy?> sources=new();
    private readonly HashSet<uint> appeared=new();
    private readonly HashSet<int> bars=new();
    private readonly HashSet<Hazard> unready=new();
    private SimEnemy? ringSource;
    private bool attempted,windupSubmitted,retired;
    private float? spawnAt,appearAt,firstRingAt,diveAt,lightningAt,retireAt,windupAt,windupReleaseAt;
    private MechanicEvent[] ringEvents=[];

    internal SimEnemy? OriginalBody(uint oid)=>bodies.GetValueOrDefault(oid);

    internal object Capture()=>new
    {
        SpawnAt=spawnAt,AppearAt=appearAt,FirstRingAt=firstRingAt,DiveAt=diveAt,LightningAt=lightningAt,RetireAt=retireAt,
        WindupAt=windupAt,WindupReleaseAt=windupReleaseAt,WindupSubmitted=windupSubmitted,Retired=retired,
        Actors=bodies.Select(p=>new{Oid=p.Key,p.Value.EntityId,Active=p.Value.IsActive,AppearanceSubmitted=appeared.Contains(p.Key),
            Position=new{p.Value.Position.X,p.Value.Position.Z}}).ToArray(),
        RingSource=new{EntityId=ringSource?.EntityId??0,Active=ringSource?.IsActive??false},
        LightningSources=lightning.Select(p=>new{Slot=p.Key,p.Value.EntityId,Active=p.Value.IsActive}).ToArray(),
        NativeBarActions=bars.Order().ToArray(),
        Sources=sources.Select(p=>new{p.Key.ActionId,p.Key.Resolve,EntityId=p.Value?.EntityId??0,UnreadyAtOriginalResolve=unready.Contains(p.Key)}).ToArray()
    };

    internal void Update(DsrEncounter encounter,SimWorld world)
    {
        if(encounter.Phase!=Rules.Phase.P5Thordan){Clear();return;}
        var death=encounter.Timeline.FirstOrDefault(e=>e.ActionId==27538&&e.Kind=="CastStart");
        var dive=encounter.Timeline.FirstOrDefault(e=>e.Component=="P5TwistingDive");
        var spread=encounter.Timeline.FirstOrDefault(e=>e.Component=="P5DeathOfTheHeavensLightningStorm");
        ringEvents=encounter.Timeline.Where(e=>e.Component=="P5DeathOfTheHeavensHeavyImpact").OrderBy(e=>e.At).Skip(1).ToArray();
        if(death==null||dive==null||spread==null||ringEvents.Length!=5)return;
        spawnAt=death.At+8.6f;appearAt=death.At+9.1f;retireAt=death.At+46;
        firstRingAt=ringEvents[0].At;diveAt=dive.At;lightningAt=spread.At;
        windupAt=firstRingAt-5.97f;windupReleaseAt=firstRingAt-1.69f;
        var now=encounter.Time;
        if(now>=retireAt){Retire();return;}
        if(!attempted&&now>=spawnAt)
        {
            attempted=true;
            foreach(var spec in originals)
            {
                var actor=world.SpawnEnemy(new EnemySpawnConfig(spec.Oid,NameId:DsrActorSources.NameId(spec.Oid),Level:90,
                    Targetable:false,EnemyList:EnemyListMode.Never,Placement:new Placement(spec.Position,spec.Facing)));
                if(actor==null)world.Fail("DSR P5 Death original body allocation failed",true);else bodies.Add(spec.Oid,actor);
            }
            ringSource=Helper(world,3641,new(0,0,16));
            for(var slot=0;slot<8;slot++)if(Helper(world,3632,Vector3.Zero)is{} carrier)lightning.Add(slot,carrier);
        }
        foreach(var spec in originals)
        {
            if(bodies.GetValueOrDefault(spec.Oid)is not{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true}} actor)
            {
                var lost=bodies.GetValueOrDefault(spec.Oid);CancelNative(lost,spec.Action);
                if(spec.Action==25557)lost?.CancelCast(CastCancelReason.Interrupted);
                continue;
            }
            if(now>=appearAt&&actor.Proxy!.IsModelReady&&appeared.Add(spec.Oid))
                actor.PlayActionTimeline(spec.Oid==0x3156?(ushort)7748:(ushort)7747);
            if(!appeared.Contains(spec.Oid))continue;
            if(spec.Action==25557)
            {
                if(!windupSubmitted&&now>=windupAt&&windupReleaseAt-now>CastSpec.ActionEffectOffset)
                {
                    actor.Cast(new EnemyAction(25557)
                    {
                        Cast=new(){FaceTarget=false,CastSecondsOverride=windupReleaseAt.Value-now-CastSpec.ActionEffectOffset},
                        Area=new(){AdjustTargets=(_,_)=>[actor]},Effects=[new DsrVisualHitEffect(()=>[actor])]
                    },actor);windupSubmitted=true;
                }
            }
            else StartBar(actor,spec.Action,diveAt.Value,now);
        }
        if(ringSource is{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true}} helper)StartBar(helper,25558,firstRingAt.Value,now);
        else CancelNative(ringSource,25558);
        foreach(var h in encounter.Hazards.Where(Scope))Bind(h);
    }

    private static SimEnemy? Helper(SimWorld world,uint name,Vector3 position)
    {
        var actor=world.SpawnEnemy(new EnemySpawnConfig(0x233C,NameId:name,Level:90,Targetable:false,
            Visibility:SpawnVisibility.InvisibleHelper,EnemyList:EnemyListMode.Never,Engaged:false,
            Placement:new Placement(position,0),MaxHealth:1,InitialHealth:1));
        if(actor==null)world.Fail("DSR P5 Death carrier allocation failed",true);
        return actor;
    }

    private void StartBar(SimEnemy actor,int action,float resolve,float now)
    {
        var seconds=Natives.Data.Action((uint)action)?.CastSeconds??0;
        if(bars.Contains(action)||seconds<=0||now<resolve-seconds||resolve-now<=CastSpec.ActionEffectOffset)return;
        actor.Casting.NativeCast((uint)action,ActionType.Action,0,resolve-now-CastSpec.ActionEffectOffset,false,
            rotation:actor.Rotation,position:actor.Position,targetId:actor.GameObjectId);
        bars.Add(action);
    }

    private bool Scope(Hazard h)
    {
        if(h.ActionId is 27531 or 27533 or 27539)return diveAt!=null&&Math.Abs(h.Resolve-diveAt.Value)<.001f;
        if(h.ActionId==25549)return lightningAt!=null&&Math.Abs(h.Resolve-lightningAt.Value)<.001f;
        var wave=h.ActionId-25558;
        return wave>=0&&wave<ringEvents.Length&&Math.Abs(h.Resolve-ringEvents[wave].At)<.001f;
    }

    private void Bind(Hazard h)
    {
        if(sources.ContainsKey(h))return;
        var actor=h.ActionId==25549?lightning.GetValueOrDefault(h.TargetSlot):h.ActionId is >=25558 and <=25562?ringSource:
            bodies.GetValueOrDefault(h.ActionId==27531?0x3166u:h.ActionId==27533?0x3156u:0x3130u);
        sources.Add(h,actor);
        actor?.SetPosition(new Placement(Position(h.Origin),h.Facing));
    }

    internal bool TrySource(Cue cue,out SimEnemy? actor)
    {
        actor=null;
        if(cue.Kind!="Resolve"||cue.AssociatedHazard is not{} h||h.ActionId!=cue.ActionId||!Scope(h))return false;
        Bind(h);
        if(!retired&&sources.GetValueOrDefault(h)is{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true}} source&&
            (source.BNpcBaseId==0x233C||appeared.Contains(source.BNpcBaseId)))
        {actor=source;actor.SetPosition(new Placement(Position(cue.Position),cue.HasFacing?cue.Facing:h.Facing));}
        else unready.Add(h);
        return true;
    }

    internal bool TryDestination(Cue cue,out Vector3 position)
    {
        position=default;
        if(cue.ActionId==25549||cue.AssociatedHazard is not{} h||!sources.ContainsKey(h))return false;
        position=Position(cue.Position);return true;
    }

    private static Vector3 Position(Vec2 p)=>new(p.X,0,p.Y);
    private static void CancelNative(SimEnemy? actor,int action)
    {if(actor?.Proxy is{Exists:true,IsCasting:true} native&&native.CastActionId==action)actor.Casting.Cancel(CastCancelReason.Silent);}
    private void Retire()
    {
        if(retired)return;
        foreach(var spec in originals){var actor=bodies.GetValueOrDefault(spec.Oid);CancelNative(actor,spec.Action);actor?.CancelCast(CastCancelReason.Silent);actor?.Despawn();}
        CancelNative(ringSource,25558);ringSource?.Despawn();foreach(var actor in lightning.Values)actor.Despawn();retired=true;
    }
    internal void Clear()
    {
        Retire();bodies.Clear();lightning.Clear();sources.Clear();appeared.Clear();bars.Clear();unready.Clear();ringSource=null;
        attempted=windupSubmitted=retired=false;spawnAt=appearAt=firstRingAt=diveAt=lightningAt=retireAt=windupAt=windupReleaseAt=null;ringEvents=[];
    }
}
