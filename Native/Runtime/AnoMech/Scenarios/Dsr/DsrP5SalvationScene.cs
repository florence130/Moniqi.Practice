using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrP5SalvationScene
{
    private SimEnemy? vidofnir,darkscale;
    private bool attempted,appeared,deathstormAttempted,deathstormSubmitted,wingsScheduled,wingsMissed,retired;
    private float? spawnAt,appearAt,deathstormAt,wingsAt,wingsCastAt,retireAt;

    internal object Capture()=>new
    {
        SpawnAt=spawnAt,AppearAt=appearAt,DeathstormAt=deathstormAt,WingsCastAt=wingsCastAt,WingsAt=wingsAt,RetireAt=retireAt,
        DeathstormAttempted=deathstormAttempted,DeathstormSubmitted=deathstormSubmitted,WingsScheduled=wingsScheduled,
        WingsMissedAtOriginalAnchor=wingsMissed,Retired=retired,
        Vidofnir=new{EntityId=vidofnir?.EntityId??0,Active=vidofnir?.IsActive??false,AppearanceSubmitted=appeared},
        Darkscale=new{EntityId=darkscale?.EntityId??0,Active=darkscale?.IsActive??false}
    };

    internal void Update(DsrEncounter encounter,SimWorld world,DsrP5DeathScene deathScene)
    {
        if(encounter.Phase!=Rules.Phase.P5Thordan){Clear();return;}
        var death=encounter.Timeline.FirstOrDefault(e=>e.ActionId==27538&&e.Kind=="CastStart");
        if(death==null)return;
        spawnAt=death.At+8.6f;appearAt=death.At+9.1f;deathstormAt=death.At+10.91f;wingsAt=death.At+20.26f;retireAt=death.At+46;
        var seconds=Natives.Data.Action(27541)?.CastSeconds??0;
        wingsCastAt=seconds>0?wingsAt-seconds:null;
        var now=encounter.Time;
        if(now>=retireAt){Retire();return;}
        if(!attempted&&now>=spawnAt)
        {
            attempted=true;
            vidofnir=world.SpawnEnemy(new EnemySpawnConfig(0x3157,NameId:DsrActorSources.NameId(0x3157),Level:90,
                Targetable:false,EnemyList:EnemyListMode.Never,Placement:new Placement(new Vector3(23,0,0),-MathF.PI/2)));
            if(vidofnir==null)world.Fail("DSR P5 salvation original body allocation failed",true);
        }
        darkscale??=deathScene.OriginalBody(0x3156);
        if(Ready(vidofnir)&&now>=appearAt&&!appeared){vidofnir!.PlayActionTimeline(7748);appeared=true;}
        if(!deathstormAttempted&&now>=deathstormAt)
        {
            deathstormAttempted=true;
            if(Ready(darkscale)){darkscale!.Cast(SelfVisual(darkscale!,27540),darkscale);deathstormSubmitted=true;}
        }
        if(wingsScheduled&&!Ready(vidofnir))vidofnir?.CancelCast(CastCancelReason.Interrupted);
        if(!wingsScheduled&&!wingsMissed&&now>=wingsAt-CastSpec.ActionEffectOffset)wingsMissed=true;
        if(!wingsScheduled&&!wingsMissed&&appeared&&Ready(vidofnir)&&wingsCastAt!=null&&now>=wingsCastAt)
        {
            vidofnir!.Cast(SelfVisual(vidofnir!,27541) with{Cast=new(){FaceTarget=false,CastSecondsOverride=wingsAt.Value-now-CastSpec.ActionEffectOffset}},vidofnir);
            wingsScheduled=true;
        }
    }

    private static bool Ready(SimEnemy? actor)=>actor is{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true,IsModelReady:true}};
    private static EnemyAction SelfVisual(SimEnemy actor,uint action)=>new(action)
    {
        Cast=new(){FaceTarget=false},Area=new(){AdjustTargets=(ctx,_)=>[ctx.Caster]},
        Effects=[new DsrVisualHitEffect(()=>[actor]) ]
    };
    private void Retire()
    {
        if(retired)return;
        vidofnir?.CancelCast(CastCancelReason.Silent);vidofnir?.Despawn();retired=true;
    }
    internal void Clear()
    {
        Retire();vidofnir=darkscale=null;attempted=appeared=deathstormAttempted=deathstormSubmitted=wingsScheduled=wingsMissed=retired=false;
        spawnAt=appearAt=deathstormAt=wingsAt=wingsCastAt=retireAt=null;
    }
}
