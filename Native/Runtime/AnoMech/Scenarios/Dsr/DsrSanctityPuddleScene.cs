using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrSanctityPuddleScene
{
    private sealed class Puddle(Hazard source,Vec2 position,uint oid,float show,float enable,float disable,float retire)
    {
        internal readonly Hazard Source=source;
        internal readonly Vec2 Position=position;
        internal readonly uint Oid=oid;
        internal readonly float ShowAt=show,EnableAt=enable,DisableAt=disable,RetireAt=retire;
        internal SimEventObject? Actor;
        internal bool Attempted,Enabled,Disabled;
        internal ushort InitialState;
    }
    private readonly Dictionary<Hazard,Puddle> puddles=new();
    private float? stormAt,secondTowerAt;

    internal object Capture()=>new
    {
        StormAt=stormAt,SecondTowerAt=secondTowerAt,
        PeriodicDamageCalibrated=false,StatusApplicationCalibrated=false,
        Actors=puddles.Values.Select(p=>new{EObjId=p.Oid,SourceAction=p.Source.ActionId,Resolve=p.Source.Resolve,
            Position=new{p.Position.X,p.Position.Y},EntityId=p.Actor?.EntityId??0,Active=p.Actor?.IsActive??false,
            p.Attempted,p.InitialState,p.Enabled,p.Disabled,p.ShowAt,p.EnableAt,p.DisableAt,p.RetireAt}).ToArray()
    };

    internal void Update(DsrEncounter encounter,SimWorld world)
    {
        if(encounter.Phase!=Rules.Phase.P2Thordan){Clear();return;}
        stormAt=encounter.Timeline.FirstOrDefault(e=>e.Component=="P2SanctityOfTheWard2HiemalStorm")?.At;
        secondTowerAt=encounter.Timeline.FirstOrDefault(e=>e.Component=="P2SanctityOfTheWard2Towers2")?.At;
        foreach(var p in puddles.Values)Present(p,encounter.Time,world);
    }

    internal void Observe(Cue cue,DsrEncounter encounter,SimWorld world)
    {
        if(encounter.Phase!=Rules.Phase.P2Thordan||stormAt==null||secondTowerAt==null||cue.Kind!="Resolve"||
            cue.AssociatedHazard is not{} source||source.ActionId!=cue.ActionId||source.ActionId is not(28591 or 25575)||
            Math.Abs(source.Resolve-stormAt.Value)>.001f)return;
        if(!puddles.TryGetValue(source,out var p))
        {
            var fire=source.ActionId==28591;
            p=new(source,cue.Position,fire?0x1EB686u:0x1EB682u,source.Resolve+(fire?.04f:.36f),
                source.Resolve+(fire?2.66f:2.91f),secondTowerAt.Value-(fire?1.1f:1),secondTowerAt.Value-.4f);
            puddles.Add(source,p);
        }
        Present(p,encounter.Time,world);
    }

    private static void Present(Puddle p,float now,SimWorld world)
    {
        if(now>=p.RetireAt){Disable(p);p.Actor?.Despawn();return;}
        if(!p.Attempted&&now>=p.ShowAt)
        {
            p.Attempted=true;
            p.InitialState=(ushort)(now>=p.EnableAt&&now<p.DisableAt?1:0);
            p.Actor=world.SpawnEventObject(new EventObjectSpawnConfig
            {
                EObjId=p.Oid,TimelineState=p.InitialState,Placement=new Placement(new Vector3(p.Position.X,0,p.Position.Y),0)
            });
            if(p.Actor==null){world.Fail("DSR Sanctity puddle event-object allocation failed",true);return;}
            p.Enabled=p.InitialState==1;
        }
        if(p.Actor is not{IsActive:true})return;
        if(now>=p.DisableAt){Disable(p);return;}
        if(!p.Enabled&&now>=p.EnableAt){p.Actor.EObjSetState(1,0);p.Enabled=true;}
    }

    private static void Disable(Puddle p)
    {
        if(p.Disabled||p.Actor is not{IsActive:true})return;
        if(p.Enabled)p.Actor.EObjSetState(0,0);
        p.Disabled=true;
    }
    internal void Clear()
    {
        foreach(var p in puddles.Values){Disable(p);p.Actor?.Despawn();}
        puddles.Clear();stormAt=secondTowerAt=null;
    }
}
