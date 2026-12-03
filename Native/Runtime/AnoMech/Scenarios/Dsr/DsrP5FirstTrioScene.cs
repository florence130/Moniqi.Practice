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

internal sealed class DsrP5FirstTrioScene
{
    private readonly Dictionary<uint,SimEnemy> bodies=new();
    private readonly HashSet<uint> appeared=new(),faded=new();
    private readonly Dictionary<Hazard,SimEnemy?> sources=new();
    private readonly HashSet<Hazard> consumed=new(),unready=new();
    private readonly List<SimTether> tethers=new();
    private readonly HashSet<uint> tetheredSources=new();
    private bool markerSubmitted;
    private readonly HashSet<SimStatus> statuses=new();
    private bool attempted,signals,bar,lightningAttempted,lightningSubmitted;
    private float? spawnAt,appearAt,fadeAt;
    private long generation;
    private WrathFirstTrioPlan? lastPlan;

    internal object Capture()=>new
    {
        SpawnAt=spawnAt,AppearAt=appearAt,FadeAt=fadeAt,
        Plan=lastPlan==null?null:new{lastPlan.SignalAt,lastPlan.LightningAt,lastPlan.DiveAt,lastPlan.ChargeAt,lastPlan.LeapAt,lastPlan.BurstAt,lastPlan.Bearing,lastPlan.Tethered,lastPlan.Defamation,lastPlan.Lightning},
        SignalsSubmitted=signals,DiveBarSubmitted=bar,
        LightningAttempted=lightningAttempted,LightningSubmitted=lightningSubmitted,
        Actors=bodies.Select(p=>new{Oid=p.Key,p.Value.EntityId,Active=p.Value.IsActive,AppearanceSubmitted=appeared.Contains(p.Key),Faded=faded.Contains(p.Key)}).ToArray(),
        Sources=sources.Select(p=>new{p.Key.ActionId,p.Key.Resolve,EntityId=p.Value?.EntityId??0,UnreadyAtOriginalResolve=unready.Contains(p.Key)}).ToArray()
    };
    internal void Update(DsrEncounter encounter,SimWorld world)
    {
        if(encounter.Phase!=Rules.Phase.P5Thordan||encounter.WrathProfile!=WrathProfile.PinnedFirstTrio){Clear();return;}
        if(encounter.PinnedWrathPlan is not{} plan)return;lastPlan=plan;
        var wrath=encounter.Timeline.First(e=>e.Kind=="CastStart"&&e.ActionId==27529);
        spawnAt=wrath.At+8.3f;appearAt=wrath.At+8.6f;fadeAt=wrath.At+18.5f;
        var now=encounter.Time;
        if(!attempted&&now>=spawnAt&&now<fadeAt)
        {
            attempted=true;
            foreach(var (oid,point) in new[]{(0x3166u,plan.Dragon),(0x315Bu,plan.Ignasse),(0x3159u,plan.Vellguine),(0x315Au,plan.Paulecrain)})
            {
                var actor=world.SpawnEnemy(new EnemySpawnConfig(oid,NameId:DsrActorSources.NameId(oid),Level:90,Targetable:false,
                    EnemyList:EnemyListMode.Never,Placement:new Placement(Position(point),Vec2.Angle(new Vec2()-point))));
                if(actor==null)world.Fail("DSR P5 first trio original body allocation failed",true);else bodies.Add(oid,actor);
            }
        }
        foreach(var pair in bodies)
        {
            if(!Ready(pair.Value)){if(pair.Key==0x3166)CancelBar(pair.Value);continue;}
            if(now>=fadeAt){if(faded.Add(pair.Key))pair.Value.FadeOut();continue;}
            if(now>=appearAt&&appeared.Add(pair.Key))pair.Value.PlayActionTimeline(7747);
        }
        if(now>=plan.SignalAt&&now<plan.ChargeAt)
        {
            foreach(var (oid,index) in new[]{(0x315Bu,0),(0x3159u,1)})
                if(!tetheredSources.Contains(oid)&&bodies.GetValueOrDefault(oid)is{} source&&Ready(source)&&world.Party.Get(plan.Tethered[index])is{IsActive:true,Dead:false} target)
                    {tethers.Add(world.Tether(source,target,5,duration:plan.ChargeAt-now));tetheredSources.Add(oid);}
            if(!markerSubmitted&&world.Party.Get(plan.Defamation)is{IsActive:true,Dead:false} marked){marked.AttachLockonVfx(14);markerSubmitted=true;}
            signals=tetheredSources.Count==2&&markerSubmitted;
        }
        if(now>=plan.ChargeAt)foreach(var tether in tethers)tether.Despawn();
        if(!bar&&now>=plan.DiveAt-6&&plan.DiveAt-now>CastSpec.ActionEffectOffset&&bodies.GetValueOrDefault(0x3166u)is{} dragon&&Ready(dragon)&&appeared.Contains(0x3166))
        {
            dragon.Casting.NativeCast(27531,ActionType.Action,0,plan.DiveAt-now-CastSpec.ActionEffectOffset,false,
                rotation:dragon.Rotation,position:dragon.Position,targetId:dragon.GameObjectId);bar=true;
        }
        foreach(var h in encounter.Hazards.Where(h=>Scope(encounter,h)))Bind(h);
    }
    private static bool Scope(DsrEncounter encounter,Hazard h)=>encounter.WrathProfile==WrathProfile.PinnedFirstTrio&&encounter.PinnedWrathPlan is{} p&&
        (h.ActionId==27531&&Math.Abs(h.Resolve-p.DiveAt)<.001f||h.ActionId==27530&&Math.Abs(h.Resolve-p.ChargeAt)<.001f||h.ActionId==29346&&Math.Abs(h.Resolve-p.LeapAt)<.001f);
    private void Bind(Hazard h)
    {
        if(sources.ContainsKey(h))return;
        sources.Add(h,bodies.GetValueOrDefault(h.ActionId==27531?0x3166u:h.ActionId==29346?0x315Au:h.ActorKey=="SerIgnasse"?0x315Bu:0x3159u));
    }
    internal bool PresentLightning(Cue cue,DsrEncounter encounter,SimWorld world,DsrP5WrathScene wrath)
    {
        if(cue.Kind!="WrathLightning"||cue.ActionId!=27535)return false;
        if(lightningAttempted)return true;lightningAttempted=true;
        var source=wrath.OriginalBody(0x3156);
        if(!Ready(source))return true;
        var hits=(cue.ResolvedHitSlots??[]).Select(world.Party.Get).OfType<SimCharacter>().Where(a=>a.IsActive&&!a.Dead&&a.Health>0).ToArray();
        var duration=Math.Max(0,cue.ReleaseAt-encounter.Time);if(duration<=0)return true;
        source!.Cast(new EnemyAction(27535){Cast=new(){FaceTarget=false},Area=new(){AdjustTargets=(_,_)=>hits},
            Effects=[new DsrVisualHitEffect(()=>hits),EnemyActionEffects.ApplyStatus(2833,duration)]},source);
        foreach(var target in hits)if(target.FindStatus(2833)is{} status)statuses.Add(status);
        lightningSubmitted=true;return true;
    }
    internal bool TrySource(Cue cue,DsrEncounter encounter,SimWorld world,out SimEnemy? actor)
    {
        actor=null;if(cue.Kind!="Resolve"||cue.AssociatedHazard is not{} h||!Scope(encounter,h))return false;
        Bind(h);if(!consumed.Add(h))return true;
        if(sources.GetValueOrDefault(h)is not{} source||!Ready(source)||!appeared.Contains(source.BNpcBaseId)){unready.Add(h);return true;}
        actor=source;
        if(h.ActionId!=29346)actor.SetPosition(new Placement(Position(h.Origin),h.Facing));
        if(h.ActionId is 27530 or 29346&&world.Party.Get(h.TargetSlot)is{} target)
        {
            var destination=target.Position;var epoch=generation;var facing=h.ActionId==29346?MathF.Atan2(-destination.X,-destination.Z):h.Facing;
            world.Events.Add(CastSpec.ActionEffectOffset+.35f,()=>{if(epoch==generation&&Ready(source))source.SetPosition(new Placement(destination,facing));});
        }
        return true;
    }
    internal bool TryDestination(Cue cue,out Vector3 destination)
    {destination=default;if(cue.ActionId!=27531||cue.AssociatedHazard is not{} h||!sources.ContainsKey(h))return false;destination=Position(cue.Position);return true;}
    internal void AfterPresented(Cue cue,DsrEncounter encounter,SimWorld world)
    {
        if(cue.AssociatedHazard is not{} h||!Scope(encounter,h)||h.ActionId is not(27530 or 29346)||sources.GetValueOrDefault(h)is not{} source||!Ready(source))return;
        foreach(var gain in cue.WrathStatuses??[])
        {
            if(world.Party.Get(gain.Slot)is not{IsActive:true,Dead:false} actor)continue;
            var duration=gain.ExpiresAt-encounter.Time;
            if(duration<=0)continue;
            if(actor.AddStatus(gain.Id,duration,overrideStacks:true)is{} status){status.ShownAsFrom(source);statuses.Add(status);}
        }
    }
    private static Vector3 Position(Vec2 point)=>new(point.X,0,point.Y);
    private static bool Ready(SimEnemy? actor)=>actor is{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true,IsModelReady:true}};
    private static void CancelBar(SimEnemy actor){if(actor.Proxy is{IsCasting:true,CastActionId:27531})actor.Casting.Cancel(CastCancelReason.Silent);}
    internal void Clear()
    {
        generation++;foreach(var tether in tethers)tether.Despawn();foreach(var status in statuses)status.Despawn();
        foreach(var actor in bodies.Values){CancelBar(actor);actor.CancelCast(CastCancelReason.Silent);actor.Despawn();}
        bodies.Clear();appeared.Clear();faded.Clear();sources.Clear();consumed.Clear();unready.Clear();tethers.Clear();tetheredSources.Clear();statuses.Clear();
        attempted=markerSubmitted=signals=bar=lightningAttempted=lightningSubmitted=false;spawnAt=appearAt=fadeAt=null;lastPlan=null;
    }
}
