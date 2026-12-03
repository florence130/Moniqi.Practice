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

internal sealed class DsrHeavyImpactScene
{
    private readonly HashSet<Hazard> rings=new();
    private SimEnemy? helper,guerrique;
    private uint helperEntityId,guerriqueEntityId;
    private bool attempted,castSubmitted,windupSubmitted,fadeSubmitted;
    private float? helperAt,castAt,firstHitAt,windupReleaseAt,fadeAt;

    internal object Capture()=>new
    {
        HelperAt=helperAt,CastAt=castAt,FirstHitAt=firstHitAt,WindupReleaseAt=windupReleaseAt,FadeAt=fadeAt,
        Helper=new{EntityId=helperEntityId,Active=helper?.IsActive??false,CastSubmitted=castSubmitted},
        Guerrique=new{EntityId=guerriqueEntityId,Active=guerrique?.IsActive??false,WindupSubmitted=windupSubmitted,FadeSubmitted=fadeSubmitted},
        RingCount=rings.Count
    };

    internal void Update(DsrEncounter encounter,SimWorld world,DsrWardScene ward)
    {
        if(encounter.Phase!=Rules.Phase.P2Thordan){Clear();return;}
        var first=encounter.Timeline.FirstOrDefault(e=>e.Component=="P2StrengthOfTheWard1HeavyImpact"&&e.Name.Contains("Ring 1"));
        var cast=first==null?null:encounter.Timeline.LastOrDefault(e=>e.Group==first.Group&&e.Kind=="CastStart"&&e.At<first.At);
        if(first==null||cast==null)return;
        helperAt=cast.At-.36f;castAt=cast.At;firstHitAt=first.At;windupReleaseAt=cast.At+4.28f;fadeAt=first.At+1.42f;
        var known=encounter.Timeline.Where(e=>e.Component==first.Component&&e.Group==first.Group).OrderBy(e=>e.At).ToArray();
        for(var i=0;i<known.Length;i++)
            foreach(var h in encounter.Hazards.Where(h=>h.ActionId==25558+i&&Math.Abs(h.Resolve-known[i].At)<.001f&&
                Vec2.Distance(h.Origin,new Vec2(0,16))<.01f))rings.Add(h);
        guerrique??=ward.ReturnedActor(0x315D);
        if(guerrique is {IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true,IsModelReady:true}} body)
        {
            guerriqueEntityId=body.EntityId;
            if(!windupSubmitted&&encounter.Time>=castAt&&windupReleaseAt-encounter.Time>CastSpec.ActionEffectOffset)
            {
                body.Cast(new EnemyAction(25557)
                {
                    Cast=new(){FaceTarget=false,CastSecondsOverride=windupReleaseAt.Value-encounter.Time-CastSpec.ActionEffectOffset},
                    Area=new(){AdjustTargets=(_,_)=>[body]},Effects=[new DsrVisualHitEffect(()=>[body])]
                },body);
                windupSubmitted=true;
            }
            if(!fadeSubmitted&&encounter.Time>=fadeAt){body.FadeOut();fadeSubmitted=true;}
        }
        if(!attempted&&encounter.Time>=helperAt)
        {
            attempted=true;
            if(encounter.Time>=first.At)return;
            helper=world.SpawnEnemy(new EnemySpawnConfig(0x233C,NameId:3641,Level:90,Targetable:false,
                Visibility:SpawnVisibility.InvisibleHelper,EnemyList:EnemyListMode.Never,Engaged:false,
                Placement:new Placement(new Vector3(0,0,16),0),MaxHealth:1,InitialHealth:1));
            if(helper==null)world.Fail("DSR original Heavy Impact helper allocation failed",true);
        }
        if(helper is not {IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true}} source)
        {
            if(helper?.Proxy is {Exists:true,IsCasting:true,CastActionId:25558})helper.Casting.Cancel(CastCancelReason.Interrupted);
            return;
        }
        helperEntityId=source.EntityId;
        if(!castSubmitted&&encounter.Time>=cast.At&&first.At-encounter.Time>CastSpec.ActionEffectOffset)
        {
            source.Casting.NativeCast(25558,ActionType.Action,0,first.At-encounter.Time-CastSpec.ActionEffectOffset,false,
                position:source.Position,targetId:source.GameObjectId);
            castSubmitted=true;
        }
    }

    internal bool TrySource(Cue cue,out SimEnemy? actor)
    {
        actor=null;
        if(cue.Kind!="Resolve"||cue.ActionId is <25558 or >25562||cue.AssociatedHazard is not {} h||h.ActionId!=cue.ActionId||!rings.Contains(h))return false;
        if(helper is {IsActive:true,Dead:false,Health:>0})actor=helper;
        return true;
    }

    internal void Clear()
    {
        helper?.Despawn();helper=guerrique=null;helperEntityId=guerriqueEntityId=0;
        rings.Clear();attempted=castSubmitted=windupSubmitted=fadeSubmitted=false;
        helperAt=castAt=firstHitAt=windupReleaseAt=fadeAt=null;
    }
}
