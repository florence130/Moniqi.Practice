using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrPlanarPrisonScene
{
    private readonly Dictionary<string,SimEnemy> actors=[];
    private readonly Dictionary<string,uint> identities=[];
    private readonly HashSet<string> attempts=[];
    private readonly HashSet<Cue> presented=[];
    private readonly List<(SimStatus Token,uint Source)> statuses=[];
    private readonly List<SimTether> tethers=[];
    private readonly List<object> deliveries=[];
    private SimEnemy? charibert;
    private SimEventObject? circle;
    private uint circleId;
    private float lastTime;
    private bool enabled,circleEnabled,circleDisabled,imprisoned,empowered,released;
    private float? spearBarSubmittedAt;
    private static bool Ready(SimEnemy? actor)=>actor is{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true}};
    internal void Update(DsrEncounter e,SimWorld world,IReadOnlyDictionary<string,SimEnemy> combat)
    {
        if(e.PlanarPrison is not{} plan||e.Time<lastTime){Clear();if(e.PlanarPrison==null)return;}
        plan=e.PlanarPrison!;lastTime=e.Time;enabled=true;charibert=combat.GetValueOrDefault("SerCharibert");
        Spawn("Grinnaux",0x313A,plan.Centre,MathF.PI/2,PlanarPrisonPlan.ReturnAt);
        Spawn("Zephirin",0x3130,plan.Zephirin,-MathF.PI/2,PlanarPrisonPlan.ReturnAt);
        Spawn("HaurchefantP1",0x333D,plan.Haurchefant,MathF.PI/2,PlanarPrisonPlan.HaurchefantAt);
        if(e.Time>=PlanarPrisonPlan.HaurchefantRetireAt)actors.GetValueOrDefault("HaurchefantP1")?.Despawn();
        if(e.Time>=PlanarPrisonPlan.CircleAt&&attempts.Add("Circle")&&e.Time<PlanarPrisonPlan.RetireCircleAt)
            circle=world.SpawnEventObject(new EventObjectSpawnConfig{EObjId=0x1EB681,Placement=new Placement(new Vector3(-11,0,0),MathF.PI/2)});
        if(circle is{IsActive:true})
        {
            circleId=circle.EntityId;
            if(e.Time>=PlanarPrisonPlan.EnableCircleAt&&!circleEnabled){circle.EObjSetState(1,0);circleEnabled=true;}
            if(e.Time>=PlanarPrisonPlan.DisableCircleAt&&!circleDisabled){circle.EObjSetState(0,0);circleDisabled=true;}
            if(e.Time>=PlanarPrisonPlan.RetireCircleAt)circle.Despawn();
        }
        foreach(var (key,actor) in actors)if(actor.IsActive&&actor.Proxy is{Exists:true})identities[key]=actor.EntityId;

        void Spawn(string key,uint oid,Vec2 pos,float facing,float at)
        {
            if(e.Time<at||!attempts.Add(key)||key=="HaurchefantP1"&&e.Time>=PlanarPrisonPlan.HaurchefantRetireAt)return;
            var actor=world.SpawnEnemy(new EnemySpawnConfig(oid,NameId:DsrActorSources.NameId(oid),Level:90,
                Targetable:false,IsHostile:key!="HaurchefantP1",EnemyList:EnemyListMode.Never,Engaged:false,
                Placement:new Placement(new Vector3(pos.X,0,pos.Y),facing)));
            if(actor!=null)actors.Add(key,actor);else world.Fail("DSR original prison actor allocation failed: "+key,true);
        }
    }
    private void AddStatus(SimCharacter target,ushort id,float duration,SimEnemy source,bool onlyPositive=false)
    {
        if(onlyPositive&&duration<=0)return;
        if(target.AddStatus(id,duration,sourceObject:source.GameObjectId)is{} token)statuses.Add((token,source.EntityId));
    }
    private void RemoveOwnedStatuses(ushort? id=null)
    {
        foreach(var (token,source) in statuses)
            if(token.IsActive&&token.SourceObject.ObjectId==source&&(id==null||token.StatusId==id))token.Despawn();
    }
    internal bool Present(Cue cue,DsrEncounter e,SimWorld world,EnemyAction action)
    {
        if(!e.IsPrisonCue(cue))return false;
        if(!presented.Add(cue))return true;
        if(cue.Kind=="PrisonImprison")
        {
            imprisoned=true;var captor=actors.GetValueOrDefault("Grinnaux");
            if(Ready(captor)&&e.Time<PlanarPrisonPlan.ReleaseAt)
                foreach(var target in (cue.ResolvedHitSlots??[]).Select(world.Party.Get).OfType<SimCharacter>().Where(p=>p.IsActive&&!p.Dead&&p.Health>0&&p.Proxy is{Exists:true}))
                {
                    var duration=PlanarPrisonPlan.ImprisonAt+2-e.Time;
                    if(duration>0)tethers.Add(world.Tether(captor!,target,53,duration:duration));
                    AddStatus(target,149,Math.Max(0,PlanarPrisonPlan.ImprisonAt+1-e.Time),captor!,onlyPositive:true);
                    AddStatus(target,2662,0,captor!);
                    if(Vec2.Distance(new(target.Position.X,target.Position.Z),e.PlanarPrison!.Centre)>PlanarPrisonPlan.UnverifiedRadius-2)
                        target.CarryTo(new Vector3(-11,0,1));
                }
            deliveries.Add(new{cue.Sequence,cue.Kind,cue.At,SourceEntityAtAttempt=captor?.EntityId??0,SourceReady=Ready(captor)});return true;
        }
        if(cue.Kind=="PrisonEmpower")
        {
            empowered=true;
            if(Ready(charibert))
            {AddStatus(charibert!,2660,Math.Max(0,PlanarPrisonPlan.EmpowerAt+33-e.Time),charibert!,true);AddStatus(charibert!,2664,Math.Max(0,PlanarPrisonPlan.EmpowerAt+33-e.Time),charibert!,true);}
            return true;
        }
        if(cue.Kind=="PrisonRelease")
        {
            released=true;RemoveOwnedStatuses(2662);foreach(var tether in tethers)tether.Despawn();return true;
        }
        var source=actors.GetValueOrDefault(cue.Kind=="PrisonCapture"?"Grinnaux":"Zephirin");
        var hero=actors.GetValueOrDefault("HaurchefantP1");var ready=Ready(source);var entered=false;
        if(cue.Kind=="PrisonSpearCast")
        {
            if(ready&&e.Time<PlanarPrisonPlan.CaptureAt+9.7f)
            {source!.Casting.NativeCast(25314,ActionType.Action,0,9.7f,false,rotation:-MathF.PI/2);spearBarSubmittedAt=e.Time;entered=true;}
            deliveries.Add(new{cue.Sequence,cue.Kind,cue.At,PlannedAt=cue.ReleaseAt,SourceEntityAtAttempt=source?.EntityId??0,BarRequested=entered});return true;
        }
        var targets=(cue.ResolvedHitSlots??[]).Select(world.Party.Get).OfType<SimCharacter>().ToList();
        var targetReady=cue.Kind!="PrisonSpearRelease"||Ready(hero);
        if(cue.Kind=="PrisonSpearRelease"&&targetReady)targets.Add(hero!);
        var frozen=targets.ToArray();
        if(ready&&targetReady)
            entered=source!.TryResolveAndReleaseNow(action with{Cast=new(){FaceTarget=false},Area=new(){AdjustTargets=(_,_)=>frozen},
                Effects=[new DsrVisualHitEffect(()=>frozen)]},cue.Kind=="PrisonSpearRelease"?hero:source);
        deliveries.Add(new{cue.Sequence,cue.Kind,cue.At,PlannedAt=cue.ReleaseAt,SourceEntityAtAttempt=source?.EntityId??0,
            TargetEntityAtAttempt=cue.Kind=="PrisonSpearRelease"?hero?.EntityId??0:source?.EntityId??0,
            HitEntityIds=frozen.Select(t=>t.EntityId).ToArray(),HandlerEntered=entered,UnreadyAtOriginalCue=!ready||!targetReady});
        return true;
    }
    internal object Capture()=>new
    {
        Enabled=enabled,
        Actors=actors.Select(p=>new{Key=p.Key,Oid=p.Value.BNpcBaseId,EntityId=identities.GetValueOrDefault(p.Key),Active=p.Value.IsActive,
            Bound=p.Value.Proxy is{Exists:true},p.Value.Targetable,IsFriendly=!p.Value.SpawnConfig.IsHostile}).ToArray(),
        Circle=new{EntityId=circleId,Active=circle?.IsActive??false,State1Requested=circleEnabled,State0Requested=circleDisabled},
        Boundary=new{Centre=new{X=-11,Z=0},Radius=PlanarPrisonPlan.UnverifiedRadius,Calibrated=false,
            ActiveAt=PlanarPrisonPlan.ActiveAt,ReleaseAt=PlanarPrisonPlan.ReleaseAt},
        Statuses=statuses.Select(s=>new{s.Token.StatusId,SourceEntityId=s.Source,s.Token.IsActive,s.Token.Revision,LossReason=s.Token.LastLossReason?.ToString()}).ToArray(),
        ImprisonAttempted=imprisoned,Released=released,SpearBarPlannedAt=PlanarPrisonPlan.CaptureAt,SpearBarSubmittedAt=spearBarSubmittedAt,
        SpearBarDelay=spearBarSubmittedAt-PlanarPrisonPlan.CaptureAt,Deliveries=deliveries.ToArray(),
        Scope="PinnedDevelopment original prison flow, authored9m unverified boundary. P1 Haurchefant is presentation-only scripted sacrifice, excluded from rescue. No invented HP/death animation/base damage; original25366 source null remains unresolved. Requests do not prove native consumption/pixels/audio."
    };
    internal void Clear()
    {
        RemoveOwnedStatuses();foreach(var tether in tethers)tether.Despawn();
        foreach(var actor in actors.Values){actor.Casting.Despawn();actor.Despawn();}
        if(circle is{IsActive:true}){circle.EObjSetState(0,0);circle.Despawn();}
        actors.Clear();identities.Clear();attempts.Clear();presented.Clear();statuses.Clear();tethers.Clear();deliveries.Clear();
        charibert=null;circle=null;circleId=0;lastTime=0;enabled=circleEnabled=circleDisabled=imprisoned=empowered=released=false;spearBarSubmittedAt=null;
    }
}
