using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrSanctityIntroScene
{
    private static readonly uint[] lineup=[0x315C,0x313A,0x315F,0x3158,0x3139,0x313B,0x3130,0x315E];
    private readonly List<SimEnemy> knights=new();
    private readonly HashSet<SimEnemy> appeared=new(),warped=new(),observedWarp=new();
    private SimEnemy? bossOwner;
    private bool attempted,bossWarped,bossReturned;
    private float? showAt,warpAt,returnAt;

    internal object Capture()=>new
    {
        ShowAt=showAt,WarpAt=warpAt,BossReturnAt=returnAt,
        Boss=new{EntityId=bossOwner?.EntityId??0,WarpSubmitted=bossWarped,ReturnSubmitted=bossReturned},
        Actors=knights.Select(a=>new{a.EntityId,a.BNpcBaseId,Active=a.IsActive,a.Targetable,
            Position=new{a.Position.X,a.Position.Y,a.Position.Z},AppearanceSubmitted=appeared.Contains(a),
            WarpSubmitted=warped.Contains(a),ObservedWarpStart=observedWarp.Contains(a)}).ToArray()
    };

    internal void Update(DsrEncounter encounter,SimWorld world,IReadOnlyDictionary<string,SimEnemy> actors)
    {
        if(encounter.Phase!=Rules.Phase.P2Thordan){Clear();return;}
        var cast=encounter.Timeline.FirstOrDefault(e=>e.Kind=="CastStart"&&e.ActionId==25569);
        var disappear=encounter.Timeline.FirstOrDefault(e=>e.Kind=="Untargetable"&&e.Group=="P2SanctityOfTheWard");
        var gaze=encounter.Timeline.FirstOrDefault(e=>e.Kind=="CastStart"&&e.ActionId==25552&&e.Group=="P2SanctityOfTheWard");
        if(cast==null||disappear==null||gaze==null)return;
        showAt=cast.At-1.16f;warpAt=disappear.At+.04f;returnAt=gaze.At-2.05f;
        var now=encounter.Time;
        var boss=actors.GetValueOrDefault("BossP2");bossOwner??=boss;
        if(ReferenceEquals(boss,bossOwner)&&boss is{IsActive:true,Dead:false,Health:>0,BNpcBaseId:0x313C,Proxy:{Exists:true,IsModelReady:true}})
        {
            if(now>=warpAt&&now<returnAt&&!bossWarped){boss.PlayActionTimeline(7737);bossWarped=true;}
            if(now>=returnAt&&now<gaze.At&&bossWarped&&!bossReturned){boss.PlayActionTimeline(7747);bossReturned=true;}
        }
        if(now<showAt)return;
        if(!attempted)
        {
            attempted=true;
            if(now>=warpAt||boss is not{IsActive:true,Dead:false,Health:>0,BNpcBaseId:0x313C})return;
            for(var i=0;i<lineup.Length;i++)
            {
                var angle=i*MathF.PI/4;var p=new Vector3(8*MathF.Sin(angle),0,-8*MathF.Cos(angle));
                var actor=world.SpawnEnemy(new EnemySpawnConfig(lineup[i],NameId:DsrActorSources.NameId(lineup[i]),Level:90,
                    Targetable:false,EnemyList:EnemyListMode.Never,Placement:new(p,MathF.Atan2(-p.X,-p.Z)),MaxHealth:1,InitialHealth:1));
                if(actor==null)world.Fail($"DSR Sanctity knight allocation failed: {lineup[i]:X}",true);
                else knights.Add(actor);
            }
        }
        foreach(var actor in knights)
        {
            if(actor is not{IsActive:true,Dead:false,Health:>0})continue;
            if(now<warpAt)
            {
                if(actor.Proxy is{Exists:true,IsModelReady:true}&&appeared.Add(actor))actor.PlayActionTimeline(4562);
                continue;
            }
            if(!appeared.Contains(actor)){actor.Despawn();continue;}
            if(warped.Add(actor))actor.PlayActionTimeline(7737);
            if(actor.Proxy is not IActionTimelineReadback readback||!readback.TryReadActionTimeline(7737,out var playback)||!float.IsFinite(playback.Timestamp))continue;
            if(playback.Present)observedWarp.Add(actor);

        }
    }

    internal SimEnemy? IntroductionActor(uint oid)=>knights.FirstOrDefault(a=>a.BNpcBaseId==oid&&appeared.Contains(a));

    internal void Clear()
    {
        foreach(var knight in knights)knight.Despawn();
        knights.Clear();appeared.Clear();warped.Clear();observedWarp.Clear();
        bossOwner=null;attempted=bossWarped=bossReturned=false;showAt=warpAt=returnAt=null;
    }
}
