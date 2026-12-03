using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrMornAfahTowerScene
{
    private sealed class Tower(Hazard first)
    {
        internal readonly Hazard First=first;
        internal SimEnemy? Source;
        internal uint Identity;
    }
    private float? firstAt;
    private float[] followupResolves=[];
    private readonly List<Tower> towers=[];
    private readonly HashSet<Hazard> discovered=[];
    private readonly Dictionary<Hazard,Tower> owners=[];
    private readonly HashSet<Hazard> attempted=[];
    private readonly List<object> deliveries=[];
    public void Update(DsrEncounter encounter,DsrHazardActors actors)
    {
        if(encounter.Phase!=Rules.Phase.P7DragonKing){Clear();return;}
        if(firstAt==null)
        {
            var clock=encounter.Timeline.FirstOrDefault(e=>e.Component=="P7MornAfahsEdge"&&e.Name=="Enrage 1");
            var rest=encounter.Timeline.Where(e=>e.Component=="P7MornAfahsEdge"&&e.Name is "Enrage 2" or "Enrage 3").OrderBy(e=>e.At).ToArray();
            if(clock==null||rest.Length!=2)return;
            firstAt=clock.At;followupResolves=rest.Select(e=>e.At).ToArray();
        }
        foreach(var first in encounter.Hazards.Where(h=>h.Shape==Shape.Tower&&h.ActionId is >=29455 and <=29457&&Math.Abs(h.Resolve-firstAt.Value)<.001f))
            if(discovered.Add(first))towers.Add(new(first));
        foreach(var tower in towers)
        {
            tower.Source??=actors.RetainSource(tower.First,followupResolves[^1]+1.5f);
            if(tower.Source is{IsActive:true,Proxy:{Exists:true}} source)tower.Identity=source.EntityId;
            foreach(var h in encounter.Hazards.Where(h=>h.Shape==Shape.Tower&&h.ActionId==28208&&
                followupResolves.Any(at=>Math.Abs(h.Resolve-at)<.001f)&&Vec2.Distance(h.Origin,tower.First.Origin)<.001f))owners.TryAdd(h,tower);
        }
    }
    public bool Present(Cue cue,SimWorld world,EnemyAction action)
    {
        if(cue.Kind!="Resolve"||cue.AssociatedHazard is not{} hazard||!owners.TryGetValue(hazard,out var tower))return false;
        if(!attempted.Add(hazard))return true;
        var source=tower.Source;var hits=(cue.ResolvedHitSlots??[]).Select(world.Party.Get).OfType<SimCharacter>().ToArray();
        cue.SourceActorOID=0x233C;
        var ready=source is{IsActive:true,Dead:false,Health:>0,BNpcBaseId:0x233C,Proxy:{Exists:true}};
        var submitted=ready&&source!.TryResolveAndReleaseNow(action with{Cast=new(){FaceTarget=false},
            Area=new(){AdjustTargets=(_,_)=>hits},Effects=[new DsrVisualHitEffect(()=>hits)]},source);
        deliveries.Add(new{cue.Sequence,cue.At,cue.ActionId,Resolve=hazard.Resolve,FirstResolve=tower.First.Resolve,FirstAction=tower.First.ActionId,
            SourceEntityAtAttempt=source?.EntityId??0,HitEntityIds=hits.Select(h=>h.EntityId).ToArray(),Submitted=submitted,
            UnreadyAtOriginalCue=!ready,HandlerRejected=ready&&!submitted});
        return true;
    }
    public object Capture()=>new
    {
        FirstResolve=firstAt,FollowupResolves=followupResolves,Towers=towers.Select(t=>new{FirstResolve=t.First.Resolve,FirstAction=t.First.ActionId,
            Position=new{t.First.Origin.X,Z=t.First.Origin.Y},EntityId=t.Identity,Active=t.Source?.IsActive??false,Bound=t.Source?.Proxy?.Exists??false,
            NativeModelReady=t.Source?.Proxy?.IsModelReady,Oid=t.Source?.BNpcBaseId??0}).ToArray(),
        Deliveries=deliveries.ToArray(),Scope="Existing final three MornAfah tower windows and original first-helper owners; only source binding/once delivery fixed. Request acceptance is not native TMB/pixels/audio or retail damage acceptance."
    };
    public void Clear()
    {
        foreach(var source in towers.Select(t=>t.Source).OfType<SimEnemy>().Where(s=>s.IsActive).Distinct())
        {source.Casting.Despawn();source.Despawn();}
        firstAt=null;followupResolves=[];towers.Clear();discovered.Clear();owners.Clear();attempted.Clear();deliveries.Clear();
    }
}
