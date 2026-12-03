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

internal sealed class DsrP5FinaleScene
{
    private readonly Dictionary<uint,SimEnemy> bodies=new();
    private readonly Dictionary<(int Action,int Slot),SimEnemy> carriers=new();
    private readonly Dictionary<int,SimEnemy> chainCarriers=new();
    private readonly HashSet<Cue> chainAttempts=new();
    private readonly List<object> chainDeliveries=new();
    private readonly Dictionary<Hazard,SimEnemy?> sources=new();
    private readonly HashSet<uint> appeared=new();
    private readonly HashSet<int> bars=new();
    private readonly HashSet<Hazard> unready=new();
    private bool attempted,meteorScheduled,retired;
    private float? spawnAt,appearAt,gazeCastAt,gazeAt,knockbackAt,fireAt,meteorAt,retireAt;

    internal object Capture()=>new
    {
        SpawnAt=spawnAt,AppearAt=appearAt,GazeCastAt=gazeCastAt,GazeAt=gazeAt,KnockbackAt=knockbackAt,HeavensflameAt=fireAt,MeteorAt=meteorAt,RetireAt=retireAt,
        Retired=retired,MeteorScheduled=meteorScheduled,NativeBarActions=bars.Order().ToArray(),
        Actors=bodies.Select(p=>new{Oid=p.Key,p.Value.EntityId,Active=p.Value.IsActive,AppearanceSubmitted=appeared.Contains(p.Key),
            Position=new{p.Value.Position.X,p.Value.Position.Z}}).ToArray(),
        Carriers=carriers.Select(p=>new{ActionId=p.Key.Action,Slot=p.Key.Slot,p.Value.EntityId,Active=p.Value.IsActive}).ToArray(),
        HolyChainCarriers=chainCarriers.Select(p=>new{Slot=p.Key,p.Value.EntityId,Active=p.Value.IsActive}).ToArray(),
        HolyChainAttempts=chainDeliveries.ToArray(),
        Sources=sources.Select(p=>new{p.Key.ActionId,p.Key.Resolve,EntityId=p.Value?.EntityId??0,UnreadyAtOriginalResolve=unready.Contains(p.Key)}).ToArray()
    };

    internal void Update(DsrEncounter encounter,SimWorld world)
    {
        if(encounter.Phase!=Rules.Phase.P5Thordan){Clear();return;}
        var death=encounter.Timeline.FirstOrDefault(e=>e.ActionId==27538&&e.Kind=="CastStart");
        gazeCastAt=encounter.Timeline.FirstOrDefault(e=>e.ActionId==25552&&e.Kind=="CastStart")?.At;
        gazeAt=encounter.Timeline.FirstOrDefault(e=>e.Component=="P5DeathOfTheHeavensGaze"&&e.Name=="Gaze")?.At;
        knockbackAt=encounter.Timeline.FirstOrDefault(e=>e.Component=="P5DeathOfTheHeavensHeavensflame"&&e.Name=="Knockback")?.At;
        fireAt=encounter.Timeline.FirstOrDefault(e=>e.Component=="P5DeathOfTheHeavensHeavensflame"&&e.Name=="Playstation resolve")?.At;
        meteorAt=encounter.Timeline.FirstOrDefault(e=>e.Component=="P5DeathOfTheHeavensMeteorCircle")?.At;
        if(death==null||gazeCastAt==null||gazeAt==null||knockbackAt==null||fireAt==null||meteorAt==null)return;
        spawnAt=death.At+27.5f;appearAt=spawnAt+.1f;retireAt=death.At+46;
        var now=encounter.Time;
        if(now>=retireAt){Retire();return;}
        if(!attempted&&now>=spawnAt)
        {
            attempted=true;
            var ringOrigin=new Vector3(0,0,16);
            var warriorBearing=MathF.Atan2(ringOrigin.X,-ringOrigin.Z);
            foreach(var (oid,offset) in new[]{(0x313Bu,MathF.PI/2),(0x315Fu,MathF.PI),(0x313Au,0f)})
            {
                var angle=warriorBearing+offset;
                var point=oid==0x313A?Vector3.Zero:new Vector3(9*MathF.Sin(angle),0,-9*MathF.Cos(angle));
                var facing=point==Vector3.Zero?0:MathF.Atan2(-point.X,-point.Z);
                var actor=world.SpawnEnemy(new EnemySpawnConfig(oid,NameId:DsrActorSources.NameId(oid),Level:90,Targetable:false,
                    EnemyList:EnemyListMode.Never,Placement:new Placement(point,facing)));
                if(actor==null)world.Fail("DSR P5 final knight allocation failed",true);else bodies.Add(oid,actor);
            }
            for(var slot=0;slot<8;slot++)SpawnCarrier(world,25311,slot,3642,Vector3.Zero);
            SpawnCarrier(world,25553,-1,3632,Vector3.Zero);
            SpawnCarrier(world,25554,-1,3632,Position(encounter.GazeEyePosition));
            for(var slot=0;slot<8;slot++)
            {
                var actor=world.SpawnEnemy(new EnemySpawnConfig(0x233C,NameId:3632,Level:90,Targetable:false,
                    Visibility:SpawnVisibility.InvisibleHelper,EnemyList:EnemyListMode.Never,Engaged:false,
                    Placement:new Placement(Vector3.Zero,0),MaxHealth:1,InitialHealth:1));
                if(actor==null)world.Fail("DSR P5 Holy Chain carrier allocation failed",true);else chainCarriers.Add(slot,actor);
            }
        }
        foreach(var pair in bodies)
        {
            if(pair.Value is not{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true}} actor)
            {
                CancelNative(pair.Value,pair.Key==0x313B?25310:pair.Key==0x315F?27543:25308);
                if(pair.Key==0x315F)pair.Value.CancelCast(CastCancelReason.Interrupted);
                continue;
            }
            if(now>=appearAt&&actor.Proxy!.IsModelReady&&appeared.Add(pair.Key))actor.PlayActionTimeline(7747);
            if(!appeared.Contains(pair.Key))continue;
            if(pair.Key==0x313A)StartBar(actor,25308,knockbackAt.Value,now);
            if(pair.Key==0x313B)
            {
                var seconds=Natives.Data.Action(25310)?.CastSeconds??0;
                var remaining=gazeCastAt.Value+seconds-now-CastSpec.ActionEffectOffset;
                if(!bars.Contains(25310)&&seconds>0&&now>=gazeCastAt&&remaining>0)
                {
                    actor.Casting.NativeCast(25310,ActionType.Action,0,remaining,false,position:actor.Position,targetId:actor.GameObjectId);bars.Add(25310);
                }
                if(now>=fireAt)CancelNative(actor,25310);
            }
            if(pair.Key==0x315F)
            {
                var seconds=Natives.Data.Action(27543)?.CastSeconds??0;var remaining=meteorAt.Value-now-CastSpec.ActionEffectOffset;
                if(!meteorScheduled&&seconds>0&&now>=meteorAt-seconds&&remaining>0)
                {
                    actor.Cast(new EnemyAction(27543)
                    {
                        Cast=new(){FaceTarget=false,CastSecondsOverride=remaining},
                        Area=new(){AdjustTargets=(_,_)=>[actor]},Effects=[new DsrVisualHitEffect(()=>[actor])]
                    },actor);meteorScheduled=true;bars.Add(27543);
                }
            }
        }
        foreach(var h in encounter.Hazards.Where(Scope))Bind(h);
    }

    private void SpawnCarrier(SimWorld world,int action,int slot,uint name,Vector3 point)
    {
        var actor=world.SpawnEnemy(new EnemySpawnConfig(0x233C,NameId:name,Level:90,Targetable:false,
            Visibility:SpawnVisibility.InvisibleHelper,EnemyList:EnemyListMode.Never,Engaged:false,
            Placement:new Placement(point,0),MaxHealth:1,InitialHealth:1));
        if(actor==null)world.Fail("DSR P5 final carrier allocation failed",true);else carriers.Add((action,slot),actor);
    }

    private void StartBar(SimEnemy actor,int action,float resolve,float now)
    {
        var seconds=Natives.Data.Action((uint)action)?.CastSeconds??0;
        if(bars.Contains(action)||seconds<=0||now<resolve-seconds||resolve-now<=CastSpec.ActionEffectOffset)return;
        actor.Casting.NativeCast((uint)action,ActionType.Action,0,resolve-now-CastSpec.ActionEffectOffset,false,position:actor.Position,targetId:actor.GameObjectId);bars.Add(action);
    }

    private bool Scope(Hazard h)=>h.ActionId switch
    {
        25308=>knockbackAt!=null&&Math.Abs(h.Resolve-knockbackAt.Value)<.001f,
        25311=>fireAt!=null&&Math.Abs(h.Resolve-fireAt.Value)<.001f,
        25553 or 25554=>gazeAt!=null&&Math.Abs(h.Resolve-gazeAt.Value)<.001f,
        _=>false
    };

    private void Bind(Hazard h)
    {
        if(sources.ContainsKey(h))return;
        var actor=h.ActionId==25308?bodies.GetValueOrDefault(0x313Au):carriers.GetValueOrDefault((h.ActionId,h.ActionId==25311?h.TargetSlot:-1));
        sources.Add(h,actor);actor?.SetPosition(new Placement(Position(h.Origin),h.Facing));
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
        if(cue.ActionId==25311||cue.Kind!="Resolve"||cue.AssociatedHazard is not{} h||!sources.ContainsKey(h))return false;
        position=Position(cue.Position);return true;
    }

    private static Vector3 Position(Vec2 p)=>new(p.X,0,p.Y);
    internal bool PresentHolyChain(Cue cue,SimWorld world,EnemyAction action)
    {
        if(cue.Kind!="HolyChainFailure"||cue.ActionId!=25312)return false;
        if(!chainAttempts.Add(cue))return true;
        var source=chainCarriers.GetValueOrDefault(cue.TargetSlot);var target=world.Party.Get(cue.TargetSlot);
        var ready=!retired&&fireAt!=null&&retireAt!=null&&cue.At>=fireAt&&cue.At<retireAt&&cue.SourceActorOID==0x233C&&
            action.ActionId==25312&&Natives.Data.Action(25312)is{CastSeconds:0}&&
            cue.ResolvedHitSlots is{Length:1} hits&&hits[0]==cue.TargetSlot&&
            source is{BNpcBaseId:0x233C,IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true}}&&target is{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true}};
        var submitted=false;
        try
        {
            if(!ready)return true;
            source!.SetPosition(new Placement(Position(cue.Position),0));
            source.Cast(action with{Cast=new(){FaceTarget=false},Area=new(){AdjustTargets=(_,_)=>[target!]},
                Effects=[new DsrVisualHitEffect(()=>[target!])]},source);
            submitted=true;return true;
        }
        finally
        {
            chainDeliveries.Add(new{cue.Sequence,cue.At,cue.TargetSlot,SourceEntityAtAttempt=source?.EntityId??0,
                TargetEntityAtAttempt=target?.EntityId??0,Submitted=submitted,UnreadyAtOriginalFailure=!ready});
        }
    }
    private static void CancelNative(SimEnemy? actor,int action)
    {if(actor?.Proxy is{Exists:true,IsCasting:true} proxy&&proxy.CastActionId==action)actor.Casting.Cancel(CastCancelReason.Silent);}
    private void Retire()
    {
        if(retired)return;
        CancelNative(bodies.GetValueOrDefault(0x313Bu),25310);CancelNative(bodies.GetValueOrDefault(0x313Au),25308);CancelNative(bodies.GetValueOrDefault(0x315Fu),27543);
        bodies.GetValueOrDefault(0x315Fu)?.CancelCast(CastCancelReason.Silent);
        foreach(var actor in bodies.Values.Concat(carriers.Values).Concat(chainCarriers.Values))actor.Despawn();retired=true;
    }
    internal void Clear()
    {
        Retire();bodies.Clear();carriers.Clear();chainCarriers.Clear();chainAttempts.Clear();chainDeliveries.Clear();sources.Clear();appeared.Clear();bars.Clear();unready.Clear();attempted=meteorScheduled=retired=false;
        spawnAt=appearAt=gazeCastAt=gazeAt=knockbackAt=fireAt=meteorAt=retireAt=null;
    }
}
