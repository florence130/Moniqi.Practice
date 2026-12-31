using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;
using static AnoMech.Scenarios.Dsr.DsrArena;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrSanctityCometScene
{
    private sealed class Drop(Hazard hazard,SimEnemy actor,DamageEventContext epoch)
    {
        internal readonly Hazard Hazard=hazard;
        internal readonly SimEnemy Actor=actor;
        internal readonly IBattleCharaProxy? Owner=actor.Proxy;
        internal readonly DamageEventContext Epoch=epoch;
        internal EnemyAction? Prepared;
        internal (SimCharacter Actor,uint EntityId)[] Hits=[];
        internal float? PreparedAt,SubmittedAt;
        internal uint OriginalSourceEntityId;
        internal bool OriginalSourceBound,ExternalResponsePrepared;
        internal string State="awaiting-original-resolve";
    }
    private readonly Dictionary<Hazard,Drop> drops=new();
    private readonly HashSet<Hazard> attempted=new();
    private float? cleanupAt;

    internal object Capture()=>new
    {
        CleanupAt=cleanupAt,
        Actors=drops.Values.Select(d=>new{d.Hazard.ActionId,d.Hazard.Resolve,EntityId=d.Actor.EntityId,
            Active=d.Actor.IsActive,d.Actor.PacketSpawnPending,d.Actor.PacketSpawnFailed,
            ModelReady=d.Actor.Proxy?.IsModelReady??false,d.State,d.PreparedAt,d.SubmittedAt,
            d.OriginalSourceEntityId,d.OriginalSourceBound,d.ExternalResponsePrepared,
            NativePresentationDelay=d.SubmittedAt is{} sent?sent-d.Hazard.Resolve:(float?)null,
            HitEntityIds=d.Hits.Select(h=>h.EntityId).ToArray()}).ToArray()
    };

    internal void Update(DsrEncounter encounter,SimWorld world)
    {
        if(encounter.Phase!=Rules.Phase.P2Thordan){Clear();return;}
        var second=encounter.Timeline.FirstOrDefault(e=>e.Component=="P2SanctityOfTheWard2Towers2");
        if(second==null)return;
        cleanupAt=second.At+5.3f;
        if(encounter.Time>=cleanupAt)
        {
            foreach(var d in drops.Values){Discard(d,"retired-at-original-cleanup");d.Actor.Despawn();}
            return;
        }
        foreach(var h in encounter.Hazards.Where(h=>h.ActionId==25577))
            EnsureDrop(h,world);
        foreach(var d in drops.Values)
        {
            if(d.Prepared==null)continue;
            if(d.Epoch!=world.DamageContext||!d.Actor.IsActive||d.Actor.PacketSpawnFailed||!ReferenceEquals(d.Owner,d.Actor.Proxy))
            {Discard(d,"source-or-generation-changed");continue;}
            if(d.Actor.PacketSpawnPending)continue;
            if(d.Actor.Dead||d.Actor.Health==0){Discard(d,"source-dead");continue;}
            if(d.Hits.Any(h=>!h.Actor.IsActive||h.Actor.Dead||h.Actor.EntityId!=h.EntityId))
            {Discard(d,"original-recipient-unavailable");continue;}
            if(d.Actor.Proxy is not{Exists:true,IsModelReady:true})continue;
            var action=d.Prepared;d.Prepared=null;d.SubmittedAt=encounter.Time;d.State="submission-attempted";
            try{d.Actor.Cast(action,d.Actor);d.State="submitted";}
            catch(Exception error){d.State="send-outcome-unknown";DiagnosticLog.Warn("[DSR] Comet response was attempted once; no replay: "+error);}
        }
    }

    private Drop? EnsureDrop(Hazard hazard,SimWorld world)
    {
        if(drops.TryGetValue(hazard,out var existing))return existing;
        if(!attempted.Add(hazard))return null;
        var actor=world.SpawnEnemy(new EnemySpawnConfig(0x312F,NameId:DsrActorSources.NameId(0x312F),Level:90,
            Targetable:false,EnemyList:EnemyListMode.Never,Engaged:false,Placement:new Placement(Position(hazard.Origin),hazard.Facing)));
        if(actor==null){world.Fail("DSR Sanctity comet allocation failed",true);return null;}
        var drop=new Drop(hazard,actor,world.DamageContext);drops.Add(hazard,drop);return drop;
    }

    internal static bool Applies(Cue cue, DsrEncounter encounter) =>
        encounter.Phase == Rules.Phase.P2Thordan && cue.Kind == "Resolve" && cue.ActionId == 25577 &&
        cue.AssociatedHazard is { ActionId: 25577 };

    internal bool TryPrepare(Cue cue,DsrEncounter encounter,SimWorld world,EnemyAction action,SimCharacter[] hits)
    {
        if (!Applies(cue, encounter)) return false;
        var hazard = cue.AssociatedHazard!;
        if(cleanupAt==null||encounter.Time>=cleanupAt||EnsureDrop(hazard,world)is not{} d)return true;
        if(d.PreparedAt!=null||d.State!="awaiting-original-resolve")return true;
        d.PreparedAt=encounter.Time;
        d.OriginalSourceEntityId=d.Actor.EntityId;d.OriginalSourceBound=d.Actor.Proxy?.Exists??false;
        d.Hits=hits.Select(h=>(h,h.EntityId)).ToArray();
        if(d.Epoch!=world.DamageContext||!d.Actor.IsActive||!ReferenceEquals(d.Owner,d.Actor.Proxy))
        {Discard(d,"source-or-generation-changed-before-prepare");return true;}
        var frozen=action with
        {
            Cast=action.Cast with{CastSecondsOverride=null,FaceTarget=false},
            Area=action.Area with{AdjustTargets=(_,_)=>hits},
            Effects=[new DsrVisualHitEffect(()=>hits)],
            PrepareExternalResponse=null
        };
        var context=new EnemyActionContext(frozen,d.Actor,d.Actor,new Placement(Position(hazard.Origin),hazard.Facing),world.Party,0)
            {Hits=hits};
        foreach(var effect in frozen.Effects)effect.Apply(context,hits);
        action.PrepareExternalResponse?.Invoke(context);
        d.ExternalResponsePrepared=context.ExternalResponse!=null;
        if(context.ExternalResponse!=null&&context.Outcomes.Any(o=>!o.VisualHit||o.Killed||o.Damage!=null||o.Push!=null||o.Dodged||o.StatusGains.Count>0))
            throw new InvalidOperationException("A frozen comet response must retain its original pure visual hit effects.");
        d.Prepared=frozen with{PrepareExternalResponse=context.ExternalResponse is{} response?later=>later.RegisterExternalResponse(response):null};
        d.State="waiting-for-original-model";
        return true;
    }

    private static void Discard(Drop d,string reason)
    {
        if(d.Prepared!=null||d.State=="awaiting-original-resolve")d.State=reason;
        d.Prepared=null;
    }
    internal void Clear()
    {
        foreach(var d in drops.Values){Discard(d,"scene-cleared");d.Actor.Despawn();}
        drops.Clear();attempted.Clear();cleanupAt=null;
    }
}
