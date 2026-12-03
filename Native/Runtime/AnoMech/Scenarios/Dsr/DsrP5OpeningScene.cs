using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrP5OpeningScene
{
    private static readonly (uint Oid,Vector3 Position,float Facing)[] originals=
    [
        (0x3167,new(-15,0,0),MathF.PI/2),
        (0x3168,new(11,0,0),-MathF.PI/2),
        (0x3166,new(0,0,14),MathF.PI)
    ];
    private readonly Dictionary<uint,SimEnemy> actors=new();
    private readonly Dictionary<uint,SimTether> tethers=new();
    private readonly HashSet<uint> attempted=new(),faded=new(),tethered=new();
    private float? spawnAt,tetherAt,tetherEndsAt,fadeAt;

    internal object Capture()=>new
    {
        SpawnAt=spawnAt,TetherAt=tetherAt,TetherEndsAt=tetherEndsAt,FadeAt=fadeAt,
        Actors=actors.Select(p=>new{Oid=p.Key,p.Value.EntityId,Active=p.Value.IsActive,
            Position=new{p.Value.Position.X,p.Value.Position.Z},p.Value.Targetable,
            ModelReady=p.Value.Proxy?.IsModelReady??false,TetherSubmitted=tethered.Contains(p.Key),
            TetherActive=tethers.GetValueOrDefault(p.Key)?.IsActive??false,
            NativeTetherId=p.Value.Proxy?.GetTetherId(0)??0,Faded=faded.Contains(p.Key)}).ToArray()
    };

    internal void Update(DsrEncounter encounter,SimWorld world,IReadOnlyDictionary<string,SimEnemy> ruleActors)
    {
        if(encounter.Phase!=Rules.Phase.P5Thordan){Clear();return;}
        var incarnation=encounter.Timeline.FirstOrDefault(e=>e.Kind=="CastStart"&&e.ActionId==27526&&e.ActorKey=="BossP5");
        var eyeEnd=encounter.Timeline.FirstOrDefault(e=>e.Kind=="CastEnd"&&e.ActionId==27527&&e.ActorKey=="BossP5");
        if(incarnation==null||eyeEnd==null)return;
        spawnAt=incarnation.At-4.27f;tetherAt=incarnation.At+.09f;tetherEndsAt=tetherAt+9.8f;fadeAt=eyeEnd.At-.21f;
        var now=encounter.Time;
        if(now>=tetherEndsAt)foreach(var tether in tethers.Values)tether.Despawn();
        foreach(var spec in originals)
        {
            if(now>=fadeAt)
            {
                if(actors.GetValueOrDefault(spec.Oid)is{IsActive:true} old&&faded.Add(spec.Oid))old.FadeOut();
                continue;
            }
            if(now<spawnAt)continue;
            if(attempted.Add(spec.Oid))
            {
                var created=world.SpawnEnemy(new EnemySpawnConfig(spec.Oid,NameId:DsrActorSources.NameId(spec.Oid),Level:90,
                    Targetable:false,EnemyList:EnemyListMode.Never,Placement:new Placement(spec.Position,spec.Facing)));
                if(created==null)world.Fail("DSR P5 original opening dragon allocation failed",true);
                else actors.Add(spec.Oid,created);
            }
            if(!actors.TryGetValue(spec.Oid,out var actor))continue;
            if(actor.PacketSpawnPending)continue;
            if(actor is not{IsActive:true,Dead:false,Health:>0})
            {tethers.GetValueOrDefault(spec.Oid)?.Despawn();continue;}
            if(ruleActors.GetValueOrDefault("BossP5")is not{IsActive:true,Dead:false,Health:>0,BNpcBaseId:0x3143,Proxy:{Exists:true}} boss)
            {tethers.GetValueOrDefault(spec.Oid)?.Despawn();continue;}
            if(now<tetherAt||now>=tetherEndsAt||actor.Proxy is not{Exists:true,IsModelReady:true}||!tethered.Add(spec.Oid))continue;
            tethers.Add(spec.Oid,world.Tether(actor,boss,0xA5,duration:tetherEndsAt.Value-now));
        }
    }

    internal void Clear()
    {
        foreach(var tether in tethers.Values)tether.Despawn();
        foreach(var actor in actors.Values)actor.Despawn();
        actors.Clear();tethers.Clear();attempted.Clear();faded.Clear();tethered.Clear();spawnAt=tetherAt=tetherEndsAt=fadeAt=null;
    }
}
