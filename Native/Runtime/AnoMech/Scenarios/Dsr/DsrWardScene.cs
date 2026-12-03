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

internal sealed class DsrWardScene
{
    internal static readonly (uint Oid, float Bearing)[] Lineup =
    [(0x315A,0),(0x315B,45),(0x3158,90),(0x315D,135),(0x313A,180),(0x315C,225),(0x3139,270),(0x3159,315)];
    private static bool IsGuide(uint oid)=>oid is 0x3139 or 0x3158 or 0x313A or 0x315C;
    private static readonly uint[] dashOids = [0x315B,0x315A,0x3159];
    private readonly List<SimEnemy> knights = new();
    private readonly HashSet<SimEnemy> appeared = new(), warped = new(), observedWarp = new();
    private readonly HashSet<SimEnemy> returned = new(), castSubmitted = new(), landed = new();
    private SimEnemy? bossOwner;
    private bool bossWarpSubmitted, bossReturnSubmitted;
    private uint bossEntityId;
    private bool attempted;
    private float? showAt, warpAt, handoffAt;
    private float? returnAt, chargeAt, retireAt;

    public object Capture() => new
    {
        ShowAt=showAt, WarpAt=warpAt, HandoffAt=handoffAt,
        ReturnAt=returnAt,ChargeAt=chargeAt,RetireAt=retireAt,
        Boss=new{EntityId=bossEntityId,WarpSubmitted=bossWarpSubmitted,ReturnSubmitted=bossReturnSubmitted},
        Actors=knights.Select(actor=>new
        {
            actor.EntityId,actor.BNpcBaseId,Active=actor.IsActive,actor.Targetable,
            Position=new{actor.Position.X,actor.Position.Y,actor.Position.Z},
            AppearanceSubmitted=appeared.Contains(actor),WarpSubmitted=warped.Contains(actor),ObservedWarpStart=observedWarp.Contains(actor),
            ReturnSubmitted=returned.Contains(actor),CastSubmitted=castSubmitted.Contains(actor),Landed=landed.Contains(actor)
        }).ToArray()
    };

    public void Update(DsrEncounter encounter,SimWorld world,IReadOnlyDictionary<string,SimEnemy> actors)
    {
        if(encounter.Phase!=Rules.Phase.P2Thordan){Clear();return;}
        var cast=encounter.Timeline.FirstOrDefault(e=>e.Kind=="CastStart"&&e.ActionId==25555);
        if(cast==null)return;
        var disappear=encounter.Timeline.FirstOrDefault(e=>e.Kind=="Untargetable"&&e.Group==cast.Group&&e.At>cast.At);
        var next=disappear==null?null:encounter.Timeline.FirstOrDefault(e=>e.Kind=="CastStart"&&e.Group==cast.Group&&e.At>disappear.At);
        var impact=next==null?null:encounter.Timeline.FirstOrDefault(e=>e.Group==cast.Group&&e.Name.Contains("Ring 1")&&e.At>next.At);
        if(disappear==null||next==null||impact==null)return;
        var appear=cast.At-1.11f;var warp=disappear.At+.06f;
        showAt=appear;warpAt=warp;handoffAt=next.At;
        var back=next.At-2.32f;var retire=impact.At+3.47f;
        returnAt=back;chargeAt=impact.At;retireAt=retire;
        var boss=actors.GetValueOrDefault("BossP2");bossOwner??=boss;
        if(ReferenceEquals(boss,bossOwner)&&boss is {IsActive:true,Dead:false,Health:>0,BNpcBaseId:0x313C,Proxy:{Exists:true,IsModelReady:true}})
        {
            bossEntityId=boss.EntityId;
            if(!bossWarpSubmitted&&encounter.Time>=warp&&encounter.Time<back)
            {boss.PlayActionTimeline(0x1E39);bossWarpSubmitted=true;}
            if(bossWarpSubmitted&&!bossReturnSubmitted&&encounter.Time>=back&&encounter.Time<impact.At)
            {boss.PlayActionTimeline(0x1E43);bossReturnSubmitted=true;}
        }
        if(encounter.Time<appear)return;
        if(encounter.Time>=retire){foreach(var actor in knights.Where(a=>!IsGuide(a.BNpcBaseId)))actor.Despawn();return;}
        if(!attempted)
        {
            attempted=true;
            if(encounter.Time>=warp||actors.GetValueOrDefault("BossP2") is not {IsActive:true,Dead:false,Health:>0,BNpcBaseId:0x313C})return;
            foreach(var (oid,bearing) in Lineup)
            {
                var angle=bearing*MathF.PI/180;var p=new Vector3(8*MathF.Sin(angle),0,-8*MathF.Cos(angle));
                var actor=world.SpawnEnemy(new EnemySpawnConfig(oid,NameId:DsrActorSources.NameId(oid),Level:90,
                    Targetable:false,EnemyList:EnemyListMode.Never,Placement:new(p,MathF.Atan2(-p.X,-p.Z)),MaxHealth:1,InitialHealth:1));
                if(actor==null){world.Fail($"DSR Strength knight allocation failed: {oid:X}",true);continue;}
                knights.Add(actor);
            }
        }
        foreach(var actor in knights)
        {
            if(actor is not {IsActive:true,Dead:false,Health:>0})
            {
                if(castSubmitted.Contains(actor)&&actor.Proxy is {Exists:true,IsCasting:true,CastActionId:25556})actor.Casting.Cancel(CastCancelReason.Interrupted);
                continue;
            }
            var dash=Array.IndexOf(dashOids,actor.BNpcBaseId);
            var heavy=actor.BNpcBaseId==0x315D;
            if(IsGuide(actor.BNpcBaseId)&&encounter.Time>=next.At)continue;
            if(encounter.Time<warp)
            {
                if(actor.Proxy is {Exists:true,IsModelReady:true}&&appeared.Add(actor))actor.PlayActionTimeline(0x11D2);
                continue;
            }
            if(!appeared.Contains(actor)){actor.Despawn();continue;}
            if(warped.Add(actor))actor.PlayActionTimeline(0x1E39);
            if(heavy&&encounter.Time>=back)
            {
                if(encounter.Time<impact.At&&actor.Proxy is {Exists:true,IsModelReady:true}&&returned.Add(actor))
                {actor.SetPosition(new Placement(new Vector3(0,0,16),0));actor.PlayActionTimeline(0x1E43);}
                continue;
            }
            if(dash>=0&&encounter.Time>=back)
            {
                if(encounter.Time<impact.At&&actor.Proxy is {Exists:true,IsModelReady:true}&&returned.Add(actor))
                {var origin=ChargeOrigin(dash);actor.SetPosition(new Placement(origin,dash*2.0944f+MathF.PI));actor.PlayActionTimeline(0x1E43);}
                if(returned.Contains(actor)&&!castSubmitted.Contains(actor)&&encounter.Time>=next.At&&
                    impact.At-encounter.Time>CastSpec.ActionEffectOffset&&actor.Proxy is {Exists:true,IsModelReady:true})
                {
                    actor.Casting.NativeCast(25556,ActionType.Action,0,impact.At-encounter.Time-CastSpec.ActionEffectOffset,false,
                        rotation:actor.Rotation,targetId:actor.GameObjectId);
                    castSubmitted.Add(actor);
                }
                if(returned.Contains(actor)&&encounter.Time>=impact.At+.5f&&landed.Add(actor))
                {var origin=ChargeOrigin(dash);actor.SetPosition(new Placement(-origin,actor.Rotation));}
                continue;
            }
            if(actor.Proxy is not IActionTimelineReadback readback||!readback.TryReadActionTimeline(0x1E39,out var playback)||!float.IsFinite(playback.Timestamp))continue;
            if(playback.Present)observedWarp.Add(actor);
            else if(observedWarp.Contains(actor)&&dash<0&&!heavy&&!IsGuide(actor.BNpcBaseId))actor.Despawn();
        }
    }

    private static Vector3 ChargeOrigin(int index)
    {var p=Vec2.Direction(index*2.0944f)*24;return new(p.X,0,p.Y);}

    internal bool TrySource(Cue cue,out SimEnemy? actor)
    {
        actor=null;
        if(cue.ActionId!=25556||cue.Kind!="Resolve"||chargeAt is not {} at||
            cue.AssociatedHazard is not{ActionId:25556} hazard||Math.Abs(hazard.Resolve-at)>.001f)return false;
        for(var i=0;i<dashOids.Length;i++)
        {
            var origin=ChargeOrigin(i);
            if(Vec2.Distance(cue.Position,new Vec2(origin.X,origin.Z))>.01f)continue;
            var owner=knights.FirstOrDefault(k=>k.BNpcBaseId==dashOids[i]);
            if(owner is {IsActive:true,Dead:false,Health:>0}&&returned.Contains(owner))actor=owner;
            return true;
        }
        return false;
    }


    internal SimEnemy? IntroductionActor(uint oid)=>knights.FirstOrDefault(k=>k.BNpcBaseId==oid&&appeared.Contains(k));

    internal SimEnemy? ReturnedActor(uint oid)=>knights.FirstOrDefault(k=>k.BNpcBaseId==oid&&returned.Contains(k));

    public void Clear()
    {
        foreach(var actor in knights)actor.Despawn();
        knights.Clear();appeared.Clear();warped.Clear();observedWarp.Clear();
        returned.Clear();castSubmitted.Clear();landed.Clear();
        bossOwner=null;bossEntityId=0;bossWarpSubmitted=bossReturnSubmitted=false;
        attempted=false;showAt=warpAt=handoffAt=null;
        returnAt=chargeAt=retireAt=null;
    }
}


