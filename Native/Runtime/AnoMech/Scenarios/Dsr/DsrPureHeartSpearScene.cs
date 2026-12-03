using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrPureHeartSpearScene
{
    private SimEnemy? source;
    private uint identity;
    private bool birthAttempted,geometryAvailable;
    private PureHeartSpearPlan? schedule;
    private float? radius;
    private float lastTime;
    private readonly HashSet<Cue> attempted=[];
    private readonly List<object> deliveries=[];
    internal void Observe(DsrEncounter encounter)
    {
        if(encounter.PureHeartSpear is not{} plan)return;
        var row=Natives.Data.Action(25315);
        geometryAvailable=row is{CastType:CastType.Circle,CanTargetSelf:true,TargetArea:false,CastSeconds:0,EffectRange:>0};
        radius=geometryAvailable?row!.EffectRange:null;
        var at=source is{IsActive:true}?new Vec2(source.Position.X,source.Position.Z):plan.Position;
        encounter.ObservePureHeartSpear(at,geometryAvailable?row!.EffectRange:null);
        if(!geometryAvailable)
        {
            const string gap="P1七次冲击波未取得受支持的原生self圆形范围，精确命中与原动作请求暂停；不以全场必中替代。";
            if(!encounter.CoverageGaps.Contains(gap))encounter.CoverageGaps.Add(gap);
        }
    }
    internal void Update(DsrEncounter encounter,SimWorld world)
    {
        if(encounter.PureHeartSpear==null||encounter.Time<lastTime)
        {Clear();if(encounter.PureHeartSpear==null)return;}
        lastTime=encounter.Time;var plan=encounter.PureHeartSpear;schedule=plan;
        if(encounter.Time>=plan.RetireAt){source?.Despawn();return;}
        if(!birthAttempted&&encounter.Time>=plan.BornAt)
        {
            birthAttempted=true;
            source=world.SpawnEnemy(new EnemySpawnConfig(0x2E22,NameId:DsrActorSources.NameId(0x2E22),Level:90,
                Targetable:false,EnemyList:EnemyListMode.Never,Engaged:false,Placement:new Placement(new Vector3(plan.Position.X,0,plan.Position.Y),-MathF.PI/2)));
            if(source==null)world.Fail("DSR PureHeart original spear allocation failed",true);
        }
        if(source is{IsActive:true,Proxy:{Exists:true}})identity=source.EntityId;
    }
    internal bool Present(Cue cue,DsrEncounter encounter,SimWorld world,EnemyAction action)
    {
        if(!encounter.IsPureHeartSpearCue(cue))return false;
        if(!attempted.Add(cue))return true;
        var hits=(cue.ResolvedHitSlots??[]).Select(world.Party.Get).OfType<SimCharacter>().ToArray();
        var ready=source is{IsActive:true,Dead:false,Health:>0,BNpcBaseId:0x2E22,Proxy:{Exists:true}};
        var submitted=ready&&geometryAvailable&&source!.TryResolveAndReleaseNow(action with{Cast=new(){FaceTarget=false},
            Area=new(){AdjustTargets=(_,_)=>hits},Effects=[new DsrVisualHitEffect(()=>hits)]},source);
        deliveries.Add(new{cue.Sequence,cue.At,OriginalRelativeClock=cue.ReleaseAt,SourceEntityAtAttempt=source?.EntityId??0,
            HitEntityIds=hits.Select(h=>h.EntityId).ToArray(),Submitted=submitted,UnreadyAtOriginalCue=!ready,
            GeometryUnavailable=!geometryAvailable,HandlerRejected=ready&&geometryAvailable&&!submitted});
        return true;
    }
    internal object Capture()=>new
    {
        EntityId=identity,Active=source?.IsActive??false,Bound=source?.Proxy?.Exists??false,Oid=source?.BNpcBaseId??0,
        BirthAttempted=birthAttempted,GeometryAvailable=geometryAvailable,Radius=radius,
        BornAt=schedule?.BornAt,FirstPulse=schedule?.FirstPulse,Interval=schedule?.Interval,Count=schedule?.Count,RetireAt=schedule?.RetireAt,
        Deliveries=deliveries.ToArray(),
        Scope="Development-only P1 seven original2E22/self25315 source requests. Clocks are source-relative practice rebases, not per-shot video/server timestamps. Damage base, native consumption and audiovisual timing remain unverified."
    };
    internal void Clear()
    {
        if(source is{IsActive:true}){source.Casting.Despawn();source.Despawn();}
        source=null;identity=0;schedule=null;radius=null;birthAttempted=false;geometryAvailable=false;lastTime=0;attempted.Clear();deliveries.Clear();
    }
}
